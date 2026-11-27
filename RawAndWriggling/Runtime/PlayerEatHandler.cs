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
    /// Per-player VR handler supporting independent left/right hand live Spriggull grabbing,
    /// carrying, throwing, and live mouth-zone consumption.
    /// </summary>
    internal sealed class PlayerEatHandler
    {
        private const int MaxOverlapColliders = 64;
        private const float PostReleaseCooldownSeconds = 0.30f;

        private sealed class HandSlot
        {
            public readonly bool IsLeftHand;
            public readonly HandMotionBuffer MotionBuffer = new HandMotionBuffer();
            public readonly HandHoldStateMachine StateMachine = new HandHoldStateMachine();
            public HeldSpriggullSession Session;
            public bool WasGripDown;
            public double NextGrabAllowedTime;

            public HandSlot(bool isLeftHand)
            {
                IsLeftHand = isLeftHand;
            }
        }

        private readonly PlayerController _player;
        private readonly RawAndWrigglingManager _manager;
        private readonly MelonLogger.Instance _log;
        private readonly HandSlot _leftSlot = new HandSlot(isLeftHand: true);
        private readonly HandSlot _rightSlot = new HandSlot(isLeftHand: false);
        private readonly Collider[] _overlapBuffer = new Collider[MaxOverlapColliders];
        private readonly HashSet<int> _seenCandidateRoots = new HashSet<int>();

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
            if (interactor == null || _player == null)
                return false;

            if (_leftSlot.Session != null &&
                _player.LeftController != null &&
                _player.LeftController.Interactor == interactor)
            {
                return true;
            }

            if (_rightSlot.Session != null &&
                _player.RightController != null &&
                _player.RightController.Interactor == interactor)
            {
                return true;
            }

            return false;
        }

        public void Tick(RawConfigSnapshot cfg)
        {
            if (_player == null)
                return;

            if (!_player.IsAlive || _player.IsDowned || _player.IsSpirit)
            {
                AbortAllHolds();
                _leftSlot.MotionBuffer.Clear();
                _rightSlot.MotionBuffer.Clear();
                _leftSlot.WasGripDown = false;
                _rightSlot.WasGripDown = false;
                return;
            }

            double now = Time.unscaledTime;
            TickHand(_leftSlot, _player.LeftController, cfg, now);
            TickHand(_rightSlot, _player.RightController, cfg, now);
        }

        public void FixedTick()
        {
            _leftSlot.Session?.SyncPhysicsPose();
            _rightSlot.Session?.SyncPhysicsPose();
        }

        public void LateTick()
        {
            _leftSlot.Session?.SyncPhysicsPose();
            _rightSlot.Session?.SyncPhysicsPose();
        }

        public void AbortAllHolds()
        {
            AbortSlotHold(_leftSlot, Time.unscaledTime);
            AbortSlotHold(_rightSlot, Time.unscaledTime);
        }

        public void AbortIfHoldingEntity(int rootInstanceId)
        {
            if (_leftSlot.Session != null && _leftSlot.Session.RootInstanceId == rootInstanceId)
                AbortSlotHold(_leftSlot, Time.unscaledTime);

            if (_rightSlot.Session != null && _rightSlot.Session.RootInstanceId == rootInstanceId)
                AbortSlotHold(_rightSlot, Time.unscaledTime);
        }

        private void TickHand(HandSlot slot, Controller controller, RawConfigSnapshot cfg, double now)
        {
            Transform anchor = VrHandInputReader.GetHandAnchor(controller);
            if (anchor == null)
            {
                if (slot.Session != null)
                    AbortSlotHold(slot, now);
                slot.WasGripDown = false;
                return;
            }

            Vector3 pos = anchor.position;
            Quaternion rot = anchor.rotation;
            slot.MotionBuffer.Record(now, new Vec3(pos.x, pos.y, pos.z), new Quat(rot.x, rot.y, rot.z, rot.w));

            bool gripPressed = VrHandInputReader.IsGripPressed(_player, controller, slot.IsLeftHand);
            bool justPressed = gripPressed && !slot.WasGripDown;
            slot.WasGripDown = gripPressed;

            if (slot.StateMachine.State == SpriggullHoldState.Held)
            {
                UpdateHeldSlot(slot, anchor, gripPressed, cfg, now);
                return;
            }

            if (justPressed &&
                now >= slot.NextGrabAllowedTime &&
                VrHandInputReader.IsHandEmpty(controller))
            {
                TryAcquireForSlot(slot, controller, anchor, cfg);
            }
        }

        private void TryAcquireForSlot(HandSlot slot, Controller controller, Transform anchor, RawConfigSnapshot cfg)
        {
            GameObject spriggullRoot = FindNearestLiveSpriggull(
                anchor.position,
                cfg.GrabRadius,
                out Spriggull agent,
                out HealthObject health,
                out NetworkEntity netEntity);

            if (spriggullRoot == null)
                return;

            int rootId = spriggullRoot.GetInstanceID();
            int ownerId = _player.GetInstanceID();

            if (!_manager.TryAcquireOwnership(rootId, ownerId))
                return;

            if (!slot.StateMachine.TryBeginHold(rootId))
            {
                _manager.ReleaseOwnership(rootId, ownerId);
                return;
            }

            // Cancel any pending post-throw AI recovery tracker on this Spriggull.
            _manager.CancelRecoveryTracker(rootId);

            var session = new HeldSpriggullSession(
                spriggullRoot,
                _player,
                controller,
                slot.IsLeftHand,
                agent,
                health,
                netEntity);

            slot.Session = session;
            session.BeginHold(cfg);

            if (cfg.EnableDebugLogging)
            {
                _log?.Msg($"[RawAndWriggling] '{_player.name}' grabbed live '{spriggullRoot.name}' (Left={slot.IsLeftHand}).");
            }
        }

        private void UpdateHeldSlot(
            HandSlot slot,
            Transform anchor,
            bool gripPressed,
            RawConfigSnapshot cfg,
            double now)
        {
            HeldSpriggullSession session = slot.Session;
            if (session == null || !session.IsValid)
            {
                AbortSlotHold(slot, now);
                return;
            }

            if (IsInMouthEatingZone(session.CurrentWorldPosition, cfg, out Vector3 mouthWorldPos, out Vector3 headForward))
            {
                ConsumeHeldSpriggull(slot, session, mouthWorldPos, headForward, cfg, now);
                return;
            }

            if (!gripPressed)
            {
                ReleaseHeldSpriggull(slot, session, cfg, now);
                return;
            }

            session.UpdateCarriedPose(anchor, cfg);
        }

        private void ReleaseHeldSpriggull(
            HandSlot slot,
            HeldSpriggullSession session,
            RawConfigSnapshot cfg,
            double now)
        {
            slot.Session = null;
            slot.NextGrabAllowedTime = now + PostReleaseCooldownSeconds;
            slot.StateMachine.TryReleaseToRecover();

            int rootId = session.RootInstanceId;
            _manager.ReleaseOwnership(rootId, _player.GetInstanceID());

            slot.MotionBuffer.ComputeReleaseVelocities(
                now,
                cfg.ThrowVelocityMultiplier,
                out Vec3 linVel,
                out Vec3 angVel);

            Collider[] playerColliders = _player.GetComponentsInChildren<Collider>(true);
            SavedSpriggullAiState aiState = session.ReleaseForThrow(
                new Vector3(linVel.X, linVel.Y, linVel.Z),
                new Vector3(angVel.X, angVel.Y, angVel.Z),
                playerColliders);

            if (aiState != null)
            {
                _manager.RegisterRecoveryTracker(aiState, cfg.AiRecoveryDelaySeconds);
            }

            if (cfg.EnableDebugLogging)
            {
                _log?.Msg($"[RawAndWriggling] '{_player.name}' released '{session.SpriggullRoot?.name}' (throwSpeed={linVel.Magnitude:F2}m/s).");
            }
        }

        private void ConsumeHeldSpriggull(
            HandSlot slot,
            HeldSpriggullSession session,
            Vector3 mouthPos,
            Vector3 headForward,
            RawConfigSnapshot cfg,
            double now)
        {
            slot.Session = null;
            slot.NextGrabAllowedTime = now + PostReleaseCooldownSeconds;
            slot.StateMachine.TryConsume();

            int rootId = session.RootInstanceId;
            _manager.ReleaseOwnership(rootId, _player.GetInstanceID());
            _manager.CancelRecoveryTracker(rootId);

            GameObject spriggullRoot = session.SpriggullRoot;
            NetworkEntity netEntity = session.NetworkEntity;
            AudioControl activeSquawk = session.ActiveSquawk;
            session.PrepareForConsumption();

            // 1. Eating crunch + cut-off squawk + feather/eating particles + strong controller haptic pulse.
            EatingAndSquawkFeedback.PlayEatCrunchAndCutoffSquawk(
                spriggullRoot,
                mouthPos,
                _player.gameObject,
                activeSquawk,
                _manager.ScheduleAudioStop);

            EatingAndSquawkFeedback.SpawnEatingParticles(spriggullRoot, mouthPos, headForward);
            VrHandInputReader.TryPulseHaptic(_player, session.HoldingController, 0.90f, 0.16f, 160f);

            // 2. Authoritative hunger restoration (+ optional raw food penalty) on server.
            if (NetworkSceneManager.IsServer)
            {
                ApplyNutritionAndRawEffects(cfg);
            }

            // 3. Clean entity despawn without corpse or loot drops.
            DespawnConsumedSpriggull(spriggullRoot, netEntity);

            if (cfg.EnableDebugLogging)
            {
                _log?.Msg($"[RawAndWriggling] '{_player.name}' ate live '{spriggullRoot?.name}'! HungerRestore={cfg.HungerRestoreAmount:P0}, RawPenalty={cfg.RawPenaltyEnabled}");
            }
        }

        private void ApplyNutritionAndRawEffects(RawConfigSnapshot cfg)
        {
            HealthObject health = _player.Health;
            if (health == null)
                return;

            try
            {
                StatManager statManager = health.StatManager;
                if (statManager != null && statManager.GetStat("Hunger", out Stat hungerStat) && hungerStat != null)
                {
                    float nextBase = HungerCalculator.ComputeNewBase(
                        hungerStat.Base,
                        hungerStat.Minimum,
                        hungerStat.Maximum,
                        cfg.HungerRestoreAmount);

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
                    // On a non-server client, suppress locally while server authority handles world state.
                    spriggullRoot.SetActive(false);
                }
            }
            catch (Exception ex)
            {
                _log?.Warning($"[RawAndWriggling] Error despawning consumed Spriggull: {ex.Message}");
            }
        }

        private void AbortSlotHold(HandSlot slot, double now)
        {
            if (slot.Session != null)
            {
                int releasedId = slot.Session.RootInstanceId;
                slot.Session.RestoreAllImmediately(resetMotion: true);
                slot.Session = null;
                if (_player != null)
                    _manager.ReleaseOwnership(releasedId, _player.GetInstanceID());
                else
                    _manager.ForceReleaseOwnership(releasedId);
            }

            slot.NextGrabAllowedTime = now + PostReleaseCooldownSeconds;
            slot.StateMachine.AbortHold();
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
            Vector3 handPos,
            float grabRadius,
            out Spriggull bestAgent,
            out HealthObject bestHealth,
            out NetworkEntity bestNetEntity)
        {
            bestAgent = null;
            bestHealth = null;
            bestNetEntity = null;

            int hitCount = Physics.OverlapSphereNonAlloc(
                handPos,
                grabRadius + 0.50f,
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
                float dist = MeasureDistance(col, targetCenter, handPos);
                if (dist > grabRadius)
                    continue;

                if (dist < bestDist)
                {
                    bestDist = dist;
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

            // Exclude cooked/dropped items such as Spriggull drumsticks.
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
