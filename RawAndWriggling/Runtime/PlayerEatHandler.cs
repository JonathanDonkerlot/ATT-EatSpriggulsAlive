using System;
using System.Collections.Generic;
using Alta.Alchemy;
using Alta.Character;
using Alta.Impact;
using Alta.Intelligence;
using Alta.Networking;
using Alta.StatSystem;
using MelonLoader;
using RawAndWriggling.Core.Config;
using RawAndWriggling.Core.Detection;
using RawAndWriggling.Core.Math;
using RawAndWriggling.Core.Nutrition;
using RawAndWriggling.Core.Physics;
using RawAndWriggling.Core.State;
using RawAndWriggling.Feedback;
using RawAndWriggling.Input;
using UnityEngine;

namespace RawAndWriggling.Runtime
{
    /// <summary>
    /// Server-authoritative per-player VR handler supporting 1-hand and 2-hand live Spriggull grabbing,
    /// seamless 1-to-2-hand upgrades, velocity-preserving throws, and slow multi-bite live eating.
    /// </summary>
    internal sealed class PlayerEatHandler
    {
        private const int MaxOverlapColliders = 64;
        private const float PostReleaseCooldownSeconds = 0.30f;

        private readonly PlayerController _player;
        private readonly RawAndWrigglingManager _manager;
        private readonly MelonLogger.Instance _log;

        private readonly HandMotionBuffer _leftVelBuffer = new HandMotionBuffer();
        private readonly HandMotionBuffer _rightVelBuffer = new HandMotionBuffer();
        private readonly HandHoldStateMachine _stateMachine = new HandHoldStateMachine();
        private readonly SlowEatTracker _eatTracker = new SlowEatTracker();
        private readonly Collider[] _overlapBuffer = new Collider[MaxOverlapColliders];
        private readonly HashSet<int> _seenCandidateRoots = new HashSet<int>();

        private HeldSpriggullSession _heldSession;
        private bool _holdingLeft;
        private bool _holdingRight;
        private bool _wasLeftGripDown;
        private bool _wasRightGripDown;
        private double _nextGrabAllowedTime;

        private Eater _cachedEater;
        private bool _eaterLookupDone;

        public PlayerController Player => _player;

        public PlayerEatHandler(PlayerController player, RawAndWrigglingManager manager, MelonLogger.Instance log)
        {
            _player = player;
            _manager = manager;
            _log = log;
        }

        public bool IsInteractorHoldingSpriggull(Interactor interactor)
        {
            if (interactor == null || _player == null || _heldSession == null)
                return false;

            if (_holdingLeft && _player.LeftController != null && _player.LeftController.Interactor == interactor)
                return true;

            if (_holdingRight && _player.RightController != null && _player.RightController.Interactor == interactor)
                return true;

            return false;
        }

        public void Tick(RawConfigSnapshot cfg)
        {
            if (_player == null)
                return;

            if (!_player.IsAlive || _player.IsDowned || _player.IsSpirit)
            {
                AbortAllHolds();
                _leftVelBuffer.Clear();
                _rightVelBuffer.Clear();
                _wasLeftGripDown = false;
                _wasRightGripDown = false;
                return;
            }

            Controller leftCtrl = _player.LeftController;
            Controller rightCtrl = _player.RightController;
            Transform leftAnchor = VrHandInputReader.GetHandAnchor(leftCtrl);
            Transform rightAnchor = VrHandInputReader.GetHandAnchor(rightCtrl);

            double now = Time.unscaledTime;

            if (leftAnchor != null)
            {
                Vector3 lp = leftAnchor.position;
                Quaternion lr = leftAnchor.rotation;
                _leftVelBuffer.Record(now, new Vec3(lp.x, lp.y, lp.z), new Quat(lr.x, lr.y, lr.z, lr.w));
            }
            if (rightAnchor != null)
            {
                Vector3 rp = rightAnchor.position;
                Quaternion rr = rightAnchor.rotation;
                _rightVelBuffer.Record(now, new Vec3(rp.x, rp.y, rp.z), new Quat(rr.x, rr.y, rr.z, rr.w));
            }

            bool leftEmpty = leftAnchor != null && (_holdingLeft || VrHandInputReader.IsHandEmpty(leftCtrl));
            bool rightEmpty = rightAnchor != null && (_holdingRight || VrHandInputReader.IsHandEmpty(rightCtrl));

            bool leftGripDown = leftEmpty && VrHandInputReader.IsGripPressed(_player, leftCtrl, isLeftHand: true);
            bool rightGripDown = rightEmpty && VrHandInputReader.IsGripPressed(_player, rightCtrl, isLeftHand: false);

            bool leftJustPressed = leftGripDown && !_wasLeftGripDown;
            bool rightJustPressed = rightGripDown && !_wasRightGripDown;

            _wasLeftGripDown = leftGripDown;
            _wasRightGripDown = rightGripDown;

            if (_stateMachine.State == SpriggullHoldState.Held)
            {
                UpdateHeldState(cfg, leftAnchor, rightAnchor, leftCtrl, rightCtrl, leftGripDown, rightGripDown, now);
            }
            else if (now >= _nextGrabAllowedTime)
            {
                TryAcquireHold(cfg, leftAnchor, rightAnchor, leftGripDown, rightGripDown, leftJustPressed, rightJustPressed, now);
            }
        }

        public void FixedTick()
        {
            if (_stateMachine.State == SpriggullHoldState.Held && _heldSession != null)
                _heldSession.SyncPhysicsPose();
        }

        public void LateTick()
        {
            if (_stateMachine.State == SpriggullHoldState.Held && _heldSession != null)
                _heldSession.SyncPhysicsPose();
        }

        public void AbortAllHolds()
        {
            if (_heldSession != null)
            {
                int releasedId = _heldSession.RootInstanceId;
                _heldSession.RestoreAllImmediately(resetMotion: true);
                _heldSession = null;

                if (_player != null)
                    _manager.ReleaseOwnership(releasedId, _player.GetInstanceID());
                else
                    _manager.ForceReleaseOwnership(releasedId);
            }

            _holdingLeft = false;
            _holdingRight = false;
            _eatTracker.Reset();
            _nextGrabAllowedTime = Time.unscaledTime + PostReleaseCooldownSeconds;
            _stateMachine.AbortHold();
        }

        public void AbortIfHoldingEntity(int rootInstanceId)
        {
            if (_heldSession != null && _heldSession.RootInstanceId == rootInstanceId)
                AbortAllHolds();
        }

        private void TryAcquireHold(
            RawConfigSnapshot cfg,
            Transform leftAnchor,
            Transform rightAnchor,
            bool leftGripDown,
            bool rightGripDown,
            bool leftJustPressed,
            bool rightJustPressed,
            double now)
        {
            if (cfg.RequireTwoHandsToGrab)
            {
                if (!leftGripDown || !rightGripDown || (!leftJustPressed && !rightJustPressed))
                    return;

                if (Vector3.Distance(leftAnchor.position, rightAnchor.position) > cfg.MaxHandSeparation)
                    return;

                Vector3 midpoint = (leftAnchor.position + rightAnchor.position) * 0.5f;
                GameObject twoHandTarget = FindNearestLiveSpriggull(
                    midpoint,
                    cfg.GrabRadius,
                    leftAnchor.position,
                    rightAnchor.position,
                    requireBothHandsNear: true,
                    out Spriggull agent,
                    out HealthObject health,
                    out NetworkEntity netEntity);

                if (twoHandTarget != null)
                    StartHold(twoHandTarget, agent, health, netEntity, leftUsed: true, rightUsed: true, cfg);
                return;
            }

            if (!leftJustPressed && !rightJustPressed)
                return;

            // 1. Prefer an immediate two-handed grab if both empty hands are gripping within separation & reach.
            if (leftGripDown && rightGripDown &&
                Vector3.Distance(leftAnchor.position, rightAnchor.position) <= cfg.MaxHandSeparation)
            {
                Vector3 midpoint = (leftAnchor.position + rightAnchor.position) * 0.5f;
                GameObject bothTarget = FindNearestLiveSpriggull(
                    midpoint,
                    cfg.GrabRadius,
                    leftAnchor.position,
                    rightAnchor.position,
                    requireBothHandsNear: false,
                    out Spriggull bothAgent,
                    out HealthObject bothHealth,
                    out NetworkEntity bothNet);

                if (bothTarget != null)
                {
                    StartHold(bothTarget, bothAgent, bothHealth, bothNet, leftUsed: true, rightUsed: true, cfg);
                    return;
                }
            }

            // 2. Single right-hand grab.
            if (rightJustPressed && rightGripDown)
            {
                GameObject rightTarget = FindNearestLiveSpriggull(
                    rightAnchor.position,
                    cfg.GrabRadius,
                    rightAnchor.position,
                    rightAnchor.position,
                    requireBothHandsNear: false,
                    out Spriggull rightAgent,
                    out HealthObject rightHealth,
                    out NetworkEntity rightNet);

                if (rightTarget != null)
                {
                    StartHold(rightTarget, rightAgent, rightHealth, rightNet, leftUsed: false, rightUsed: true, cfg);
                    return;
                }
            }

            // 3. Single left-hand grab.
            if (leftJustPressed && leftGripDown)
            {
                GameObject leftTarget = FindNearestLiveSpriggull(
                    leftAnchor.position,
                    cfg.GrabRadius,
                    leftAnchor.position,
                    leftAnchor.position,
                    requireBothHandsNear: false,
                    out Spriggull leftAgent,
                    out HealthObject leftHealth,
                    out NetworkEntity leftNet);

                if (leftTarget != null)
                {
                    StartHold(leftTarget, leftAgent, leftHealth, leftNet, leftUsed: true, rightUsed: false, cfg);
                }
            }
        }

        private void StartHold(
            GameObject spriggullRoot,
            Spriggull agent,
            HealthObject health,
            NetworkEntity netEntity,
            bool leftUsed,
            bool rightUsed,
            RawConfigSnapshot cfg)
        {
            int rootId = spriggullRoot.GetInstanceID();
            int ownerId = _player.GetInstanceID();

            if (!_manager.TryAcquireOwnership(rootId, ownerId))
                return;

            if (!_stateMachine.TryBeginHold(rootId))
            {
                _manager.ReleaseOwnership(rootId, ownerId);
                return;
            }

            _manager.CancelRecoveryTracker(rootId);
            _eatTracker.Reset();

            _holdingLeft = leftUsed;
            _holdingRight = rightUsed;
            _heldSession = new HeldSpriggullSession(spriggullRoot, _player, agent, health, netEntity);
            _heldSession.BeginHold(leftUsed, rightUsed, cfg);

            if (cfg.EnableDebugLogging)
            {
                _log?.Msg($"[RawAndWriggling] '{_player.name}' grabbed live '{spriggullRoot.name}' (Left={leftUsed}, Right={rightUsed}).");
            }
        }

        private void UpdateHeldState(
            RawConfigSnapshot cfg,
            Transform leftAnchor,
            Transform rightAnchor,
            Controller leftCtrl,
            Controller rightCtrl,
            bool leftGripping,
            bool rightGripping,
            double now)
        {
            if (_heldSession == null || !_heldSession.IsValid)
            {
                AbortAllHolds();
                return;
            }

            Vector3 birdPos = _heldSession.CurrentWorldPosition;

            // Seamless 1-to-2-hand upgrade when the second empty hand grips near the held Spriggull.
            if (!_holdingLeft && leftGripping && leftAnchor != null &&
                VrHandInputReader.IsHandEmpty(leftCtrl) &&
                Vector3.Distance(leftAnchor.position, birdPos) <= (cfg.GrabRadius + 0.25f))
            {
                _holdingLeft = true;
                if (cfg.EnableDebugLogging)
                    _log?.Msg($"[RawAndWriggling] '{_player.name}' added Left hand onto '{_heldSession.SpriggullRoot.name}' (now 2-handed).");
            }

            if (!_holdingRight && rightGripping && rightAnchor != null &&
                VrHandInputReader.IsHandEmpty(rightCtrl) &&
                Vector3.Distance(rightAnchor.position, birdPos) <= (cfg.GrabRadius + 0.25f))
            {
                _holdingRight = true;
                if (cfg.EnableDebugLogging)
                    _log?.Msg($"[RawAndWriggling] '{_player.name}' added Right hand onto '{_heldSession.SpriggullRoot.name}' (now 2-handed).");
            }

            bool leftStillHolding = _holdingLeft && leftGripping;
            bool rightStillHolding = _holdingRight && rightGripping;

            if (cfg.RequireTwoHandsToGrab && (!leftStillHolding || !rightStillHolding))
            {
                ReleaseHeldSpriggull(cfg, _holdingLeft, _holdingRight, now);
                return;
            }

            if (!leftStillHolding && !rightStillHolding)
            {
                ReleaseHeldSpriggull(cfg, _holdingLeft, _holdingRight, now);
                return;
            }

            if (leftStillHolding && rightStillHolding && leftAnchor != null && rightAnchor != null)
            {
                float handSep = Vector3.Distance(leftAnchor.position, rightAnchor.position);
                if (handSep > cfg.MaxHandSeparation)
                {
                    if (cfg.EnableDebugLogging)
                        _log?.Msg($"[RawAndWriggling] Auto-dropped '{_heldSession.SpriggullRoot.name}': hand separation {handSep:F2}m > {cfg.MaxHandSeparation:F2}m.");
                    AbortAllHolds();
                    return;
                }
            }

            _holdingLeft = leftStillHolding;
            _holdingRight = rightStillHolding;

            bool allowEat = !cfg.RequireTwoHandsToEat || (leftStillHolding && rightStillHolding);
            bool inMouthZone = IsInMouthEatingZone(birdPos, cfg, out Vector3 mouthWorldPos, out Vector3 headForward);

            SlowEatTickResult eatTick = _eatTracker.Tick(
                allowEat && inMouthZone,
                Time.unscaledDeltaTime,
                cfg.BitesToEat,
                cfg.BiteIntervalSeconds,
                cfg.EatProgressResetGraceSeconds);

            if (eatTick.Kind == SlowEatEventKind.IntermediateBite)
            {
                HandleIntermediateBite(eatTick, mouthWorldPos, headForward, cfg);
            }
            else if (eatTick.Kind == SlowEatEventKind.FinalBite)
            {
                FinishConsumingSpriggull(mouthWorldPos, headForward, cfg, now);
                return;
            }

            _heldSession.UpdateCarriedPose(
                leftAnchor,
                rightAnchor,
                leftStillHolding,
                rightStillHolding,
                headForward,
                mouthWorldPos,
                _eatTracker.BiteProgress01,
                _eatTracker.ChompRecoil01,
                cfg);
        }

        private void HandleIntermediateBite(
            SlowEatTickResult eatTick,
            Vector3 mouthPos,
            Vector3 headForward,
            RawConfigSnapshot cfg)
        {
            if (_heldSession == null)
                return;

            ServerEffectsDispatcher.DispatchBiteEffects(
                _player,
                _heldSession.SpriggullRoot,
                _heldSession.Agent,
                mouthPos,
                headForward,
                _heldSession.ActiveSquawk,
                isFinalBite: false,
                enableVanillaProxy: cfg.EnableVanillaClientEffectsProxy,
                enableHapticsAndAudio: cfg.EnableFlailAudioAndHaptics,
                holdingLeft: _holdingLeft,
                holdingRight: _holdingRight,
                manager: _manager);

            if (cfg.IncrementalHungerRestore && NetworkSceneManager.IsServer)
            {
                ApplyIncrementalHungerBite(cfg.HungerRestoreAmount, eatTick.TotalBites);
            }

            if (cfg.EnableDebugLogging)
            {
                _log?.Msg($"[RawAndWriggling] '{_player.name}' bit '{_heldSession.SpriggullRoot?.name}' ({eatTick.BiteIndex}/{eatTick.TotalBites}).");
            }
        }

        private void FinishConsumingSpriggull(
            Vector3 mouthPos,
            Vector3 headForward,
            RawConfigSnapshot cfg,
            double now)
        {
            HeldSpriggullSession session = _heldSession;
            bool wasLeft = _holdingLeft;
            bool wasRight = _holdingRight;

            _heldSession = null;
            _holdingLeft = false;
            _holdingRight = false;
            _eatTracker.Reset();
            _nextGrabAllowedTime = now + PostReleaseCooldownSeconds;
            _stateMachine.TryConsume();

            if (session == null)
                return;

            int rootId = session.RootInstanceId;
            _manager.ReleaseOwnership(rootId, _player.GetInstanceID());
            _manager.CancelRecoveryTracker(rootId);

            GameObject spriggullRoot = session.SpriggullRoot;
            NetworkEntity netEntity = session.NetworkEntity;
            Spriggull agent = session.Agent;
            AudioControl activeSquawk = session.ActiveSquawk;
            session.PrepareForConsumption();

            ServerEffectsDispatcher.DispatchBiteEffects(
                _player,
                spriggullRoot,
                agent,
                mouthPos,
                headForward,
                activeSquawk,
                isFinalBite: true,
                enableVanillaProxy: cfg.EnableVanillaClientEffectsProxy,
                enableHapticsAndAudio: cfg.EnableFlailAudioAndHaptics,
                holdingLeft: wasLeft,
                holdingRight: wasRight,
                manager: _manager);

            if (NetworkSceneManager.IsServer)
            {
                ApplyFinalNutritionAndRawEffects(cfg);
            }

            DespawnConsumedSpriggull(spriggullRoot, netEntity);

            if (cfg.EnableDebugLogging)
            {
                _log?.Msg($"[RawAndWriggling] '{_player.name}' finished eating live '{spriggullRoot?.name}'! HungerRestore={cfg.HungerRestoreAmount:P0}, RawPenalty={cfg.RawPenaltyEnabled}");
            }
        }

        private void ReleaseHeldSpriggull(
            RawConfigSnapshot cfg,
            bool useLeft,
            bool useRight,
            double now)
        {
            HeldSpriggullSession session = _heldSession;
            _heldSession = null;
            _holdingLeft = false;
            _holdingRight = false;
            _eatTracker.Reset();
            _nextGrabAllowedTime = now + PostReleaseCooldownSeconds;

            if (session == null || session.SpriggullRoot == null)
            {
                _stateMachine.AbortHold();
                return;
            }

            _stateMachine.TryReleaseToRecover();
            _manager.ReleaseOwnership(session.RootInstanceId, _player.GetInstanceID());

            ComputeCombinedReleaseVelocities(
                now,
                useLeft,
                useRight,
                cfg.ThrowVelocityMultiplier,
                out Vec3 linVel,
                out Vec3 angVel);

            Collider[] playerColliders = _player.GetComponentsInChildren<Collider>(true);
            SavedSpriggullAiState aiState = session.ReleaseForThrow(
                new Vector3(linVel.X, linVel.Y, linVel.Z),
                new Vector3(angVel.X, angVel.Y, angVel.Z),
                playerColliders);

            if (aiState != null)
                _manager.RegisterRecoveryTracker(aiState, cfg.AiRecoveryDelaySeconds);

            if (cfg.EnableDebugLogging)
            {
                _log?.Msg($"[RawAndWriggling] '{_player.name}' released '{session.SpriggullRoot.name}' (throwSpeed={linVel.Magnitude:F2}m/s).");
            }
        }

        private void ComputeCombinedReleaseVelocities(
            double now,
            bool useLeft,
            bool useRight,
            float multiplier,
            out Vec3 linVel,
            out Vec3 angVel)
        {
            Vec3 leftLin = Vec3.Zero;
            Vec3 leftAng = Vec3.Zero;
            Vec3 rightLin = Vec3.Zero;
            Vec3 rightAng = Vec3.Zero;

            if (useLeft)
                _leftVelBuffer.ComputeReleaseVelocities(now, multiplier, out leftLin, out leftAng);
            if (useRight)
                _rightVelBuffer.ComputeReleaseVelocities(now, multiplier, out rightLin, out rightAng);

            if (useLeft && useRight)
            {
                linVel = (leftLin + rightLin) * 0.5f;
                angVel = (leftAng + rightAng) * 0.5f;
            }
            else if (useRight)
            {
                linVel = rightLin;
                angVel = rightAng;
            }
            else
            {
                linVel = leftLin;
                angVel = leftAng;
            }
        }

        private void ApplyIncrementalHungerBite(float totalRestoreAmount, int totalBites)
        {
            try
            {
                StatManager statManager = _player.Health != null ? _player.Health.StatManager : null;
                if (statManager != null && statManager.GetStat("Hunger", out Stat hungerStat) && hungerStat != null)
                {
                    float nextBase = HungerCalculator.ComputeIntermediateBiteBase(
                        hungerStat.Base,
                        hungerStat.Minimum,
                        hungerStat.Maximum,
                        totalRestoreAmount,
                        totalBites);

                    hungerStat.Base = nextBase;
                    hungerStat.ForceServerUpdate();
                }
            }
            catch (Exception ex)
            {
                _log?.Warning($"[RawAndWriggling] Failed incremental Hunger update: {ex.Message}");
            }
        }

        private void ApplyFinalNutritionAndRawEffects(RawConfigSnapshot cfg)
        {
            HealthObject health = _player.Health;
            if (health == null)
                return;

            try
            {
                StatManager statManager = health.StatManager;
                if (statManager != null && statManager.GetStat("Hunger", out Stat hungerStat) && hungerStat != null)
                {
                    float remainingFraction = cfg.IncrementalHungerRestore && cfg.BitesToEat > 1
                        ? cfg.HungerRestoreAmount / cfg.BitesToEat
                        : cfg.HungerRestoreAmount;

                    // When HungerRestoreAmount == 1.0f, always top off to full bar regardless of rounding.
                    float nextBase = cfg.HungerRestoreAmount >= 0.999f
                        ? hungerStat.Maximum
                        : HungerCalculator.ComputeNewBase(
                            hungerStat.Base,
                            hungerStat.Minimum,
                            hungerStat.Maximum,
                            remainingFraction);

                    hungerStat.Base = nextBase;
                    hungerStat.ForceServerUpdate();
                }
            }
            catch (Exception ex)
            {
                _log?.Warning($"[RawAndWriggling] Failed restoring Hunger stat: {ex.Message}");
            }

            if (!cfg.RawPenaltyEnabled)
                return;

            try
            {
                EffectHandler effects = health.EffectHandler;
                if (effects != null && cfg.RawPenaltyPoisonStrength > 0f)
                    effects.PoisonOverTime(cfg.RawPenaltyPoisonStrength);

                if (cfg.RawPenaltyDamage > 0f && health.Health > (cfg.RawPenaltyDamage + 0.05f))
                {
                    health.ReceiveDamage(cfg.RawPenaltyDamage, 0f, new DamageData(DamageSource.Poison));
                }
            }
            catch (Exception ex)
            {
                _log?.Warning($"[RawAndWriggling] Failed applying raw penalty: {ex.Message}");
            }
        }

        private void DespawnConsumedSpriggull(GameObject spriggullRoot, NetworkEntity netEntity)
        {
            try
            {
                if (NetworkSceneManager.IsServer)
                {
                    NetworkEntity entity = netEntity;
                    if (entity == null && spriggullRoot != null)
                        entity = spriggullRoot.GetComponentInParent<NetworkEntity>();

                    if (entity != null)
                    {
                        NetworkEntity target = entity.PrefabRoot != null ? entity.PrefabRoot : entity;
                        target.SceneDestroy();
                        return;
                    }
                }

                if (spriggullRoot != null && !NetworkSceneManager.IsServer)
                {
                    spriggullRoot.SetActive(false);
                }
            }
            catch (Exception ex)
            {
                _log?.Warning($"[RawAndWriggling] Error despawning consumed Spriggull: {ex.Message}");
            }
        }

        private bool IsInMouthEatingZone(
            Vector3 spriggullWorldPos,
            RawConfigSnapshot cfg,
            out Vector3 mouthWorldPos,
            out Vector3 headForward)
        {
            Transform head = _player.Head != null ? _player.Head : _player.transform;
            Vector3 headPos = head.position;
            headForward = head.forward;
            Vector3 headUp = head.up;

            if (!_eaterLookupDone)
            {
                _eaterLookupDone = true;
                _cachedEater = _player.GetComponentInChildren<Eater>(true);
            }

            Vec3? nativeEaterPos = null;
            if (_cachedEater != null)
            {
                Vector3 ep = _cachedEater.transform.position;
                nativeEaterPos = new Vec3(ep.x, ep.y, ep.z);
            }

            Vec3 mouthVec = MouthZoneEvaluator.ComputeMouthCenter(
                new Vec3(headPos.x, headPos.y, headPos.z),
                new Vec3(headForward.x, headForward.y, headForward.z),
                new Vec3(headUp.x, headUp.y, headUp.z),
                nativeEaterPos,
                cfg.MouthForwardOffset,
                cfg.MouthVerticalOffset);

            mouthWorldPos = new Vector3(mouthVec.X, mouthVec.Y, mouthVec.Z);

            return MouthZoneEvaluator.IsInsideMouthZone(
                new Vec3(headPos.x, headPos.y, headPos.z),
                new Vec3(headForward.x, headForward.y, headForward.z),
                new Vec3(headUp.x, headUp.y, headUp.z),
                nativeEaterPos,
                new Vec3(spriggullWorldPos.x, spriggullWorldPos.y, spriggullWorldPos.z),
                cfg.MouthTriggerRadius,
                cfg.MouthForwardOffset,
                cfg.MouthVerticalOffset);
        }

        private GameObject FindNearestLiveSpriggull(
            Vector3 searchOrigin,
            float grabRadius,
            Vector3 leftHandPos,
            Vector3 rightHandPos,
            bool requireBothHandsNear,
            out Spriggull bestAgent,
            out HealthObject bestHealth,
            out NetworkEntity bestNetEntity)
        {
            bestAgent = null;
            bestHealth = null;
            bestNetEntity = null;

            int hitCount = Physics.OverlapSphereNonAlloc(
                searchOrigin,
                grabRadius + 0.65f,
                _overlapBuffer,
                ~0,
                QueryTriggerInteraction.Collide);

            if (hitCount <= 0)
                return null;

            if (hitCount > _overlapBuffer.Length)
                hitCount = _overlapBuffer.Length;

            _seenCandidateRoots.Clear();
            GameObject bestRoot = null;
            float bestDist = float.MaxValue;

            for (int i = 0; i < hitCount; i++)
            {
                Collider col = _overlapBuffer[i];
                if (col == null)
                    continue;

                GameObject root = ResolveLiveSpriggullRoot(
                    col,
                    out Spriggull agent,
                    out HealthObject health,
                    out NetworkEntity netEntity);

                if (root == null)
                    continue;

                int rootId = root.GetInstanceID();
                if (!_seenCandidateRoots.Add(rootId))
                    continue;

                if (_manager.IsSpriggullHeld(rootId))
                    continue;

                Vector3 targetCenter = ResolveTargetCenter(root, agent, health);
                float originDist = MeasureDistance(col, targetCenter, searchOrigin);
                float leftDist = MeasureDistance(col, targetCenter, leftHandPos);
                float rightDist = MeasureDistance(col, targetCenter, rightHandPos);

                if (requireBothHandsNear)
                {
                    if ((leftDist > grabRadius && rightDist > grabRadius && originDist > grabRadius) ||
                        leftDist > (grabRadius * 1.35f) ||
                        rightDist > (grabRadius * 1.35f))
                    {
                        continue;
                    }
                }
                else
                {
                    if (originDist > grabRadius)
                        continue;
                }

                if (originDist < bestDist)
                {
                    bestDist = originDist;
                    bestRoot = root;
                    bestAgent = agent;
                    bestHealth = health;
                    bestNetEntity = netEntity;
                }
            }

            return bestRoot;
        }

        private static float MeasureDistance(Collider col, Vector3 targetCenter, Vector3 handPos)
        {
            float centerDist = Vector3.Distance(targetCenter, handPos);
            if (col == null || (col is MeshCollider meshCol && !meshCol.convex))
                return centerDist;

            try
            {
                Vector3 closest = col.ClosestPoint(handPos);
                float surfaceDist = Vector3.Distance(closest, handPos);
                return Mathf.Min(centerDist, surfaceDist);
            }
            catch
            {
                return centerDist;
            }
        }

        private static GameObject ResolveLiveSpriggullRoot(
            Collider col,
            out Spriggull agent,
            out HealthObject health,
            out NetworkEntity netEntity)
        {
            agent = null;
            health = null;
            netEntity = null;

            NetworkEntity net = col.GetComponentInParent<NetworkEntity>();
            GameObject root = null;
            if (net != null)
            {
                netEntity = net.PrefabRoot != null ? net.PrefabRoot : net;
                root = netEntity.gameObject;
            }

            if (root == null)
            {
                Spriggull directAgent = col.GetComponentInParent<Spriggull>();
                if (directAgent != null)
                {
                    root = directAgent.transform.parent != null
                        ? directAgent.transform.parent.gameObject
                        : directAgent.gameObject;
                }
            }

            if (root == null || !root.activeInHierarchy)
                return null;

            if (netEntity != null && netEntity.IsBeingDestroyed)
                return null;

            if (root.GetComponentInChildren<PlayerCharacter>(true) != null)
                return null;

            agent = root.GetComponentInChildren<Spriggull>(true);
            bool nameMatches = root.name.IndexOf("Spriggull", StringComparison.OrdinalIgnoreCase) >= 0;
            if (agent == null && !nameMatches)
                return null;

            if (agent == null && root.GetComponent<Pickup>() != null)
                return null;

            health = root.GetComponentInChildren<HealthObject>(true);
            if (health != null && health.Health <= 0f)
                return null;

            return root;
        }

        private static Vector3 ResolveTargetCenter(GameObject root, Spriggull agent, HealthObject health)
        {
            if (health != null && health.Core != null)
                return health.Core.position;

            if (agent != null && agent.Body != null)
                return agent.Body.position;

            return root.transform.position + (Vector3.up * 0.25f);
        }
    }
}
