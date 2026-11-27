using System.Collections.Generic;
using Alta.Impact;
using Alta.Intelligence;
using Alta.Networking;
using Alta.Networking.Animation;
using Alta.Pathfinding;
using HarmonyLib;
using RawAndWriggling.Core.Config;
using RawAndWriggling.Feedback;
using RawAndWriggling.Input;
using UnityEngine;

namespace RawAndWriggling.Runtime
{
    /// <summary>
    /// Snapshot of pre-hold AI and animation flags handed off to <see cref="RecoveringSpriggullTracker"/> on release.
    /// </summary>
    internal sealed class SavedSpriggullAiState
    {
        public GameObject SpriggullRoot;
        public Spriggull Agent;
        public HealthObject Health;
        public Walker Walker;
        public Navigator Navigator;
        public Director Director;
        public SpriggullFlail Flail;
        public FixedImpactor BeakImpactor;
        public Animator Animator;

        public bool SavedAgentEnabled;
        public bool SavedWalkerEnabled;
        public bool SavedWalkerGoActive;
        public bool SavedNavigatorEnabled;
        public bool SavedDirectorEnabled;
        public bool SavedFlailEnabled;
        public bool SavedBeakEnabled;
        public bool SavedAnimatorSpeedCaptured;
        public float SavedAnimatorSpeed = 1f;
        public bool SavedIsFlailing;
        public bool HasSavedIsFlailing;

        public Collider[] BirdColliders;
        public Collider[] IgnoredPlayerColliders;
    }

    /// <summary>
    /// Manages a single live Spriggull while clutched in a player's VR hand:
    /// disables AI/pathfinding/attack components, suppresses collisions with the holder,
    /// keeps wing-flap animation and squawk audio active, and cleanly handles release or consumption.
    /// </summary>
    internal sealed class HeldSpriggullSession
    {
        private const float SquawkIntervalSeconds = 1.05f;
        private const float HapticIntervalSeconds = 0.09f;

        private static readonly AccessTools.FieldRef<Spriggull, FixedImpactor> BeakFieldRef = CreateBeakFieldRef();

        private static AccessTools.FieldRef<Spriggull, FixedImpactor> CreateBeakFieldRef()
        {
            try
            {
                return AccessTools.FieldRefAccess<Spriggull, FixedImpactor>("beak");
            }
            catch
            {
                return null;
            }
        }

        public GameObject SpriggullRoot { get; }
        public int RootInstanceId { get; }
        public PlayerController Holder { get; }
        public Controller HoldingController { get; }
        public bool IsLeftHand { get; }
        public Spriggull Agent { get; }
        public HealthObject Health { get; }
        public NetworkEntity NetworkEntity { get; }
        public AudioControl ActiveSquawk => _activeSquawk;

        private readonly Walker _walker;
        private readonly Navigator _navigator;
        private readonly Director _director;
        private readonly SpriggullFlail _flail;
        private readonly Rigidbody _rootRb;
        private readonly NetworkRigidbody _netRb;
        private readonly FixedImpactor _beakImpactor;
        private readonly Animator _animator;
        private readonly Collider[] _allColliders;
        private readonly bool[] _savedColliderEnabled;

        private bool _savedAgentEnabled;
        private bool _savedWalkerEnabled;
        private bool _savedWalkerGoActive;
        private bool _savedNavigatorEnabled;
        private bool _savedDirectorEnabled;
        private bool _savedFlailEnabled;
        private bool _savedBeakEnabled;
        private bool _savedRootRbKinematic;
        private bool _savedRootRbDetectCollisions;
        private bool _savedRootRbUseGravity;
        private bool _savedNetRbSuspended;
        private bool _savedAnimatorSpeedCaptured;
        private float _savedAnimatorSpeed = 1f;
        private bool _savedIsFlailing;
        private bool _hasSavedIsFlailing;
        private bool _suspended;

        private Vector3 _lastDesiredPos;
        private Quaternion _lastDesiredRot;
        private float _holdStartTime;
        private float _nextSquawkTime;
        private float _nextHapticTime;
        private AudioControl _activeSquawk;

        public HeldSpriggullSession(
            GameObject spriggullRoot,
            PlayerController holder,
            Controller holdingController,
            bool isLeftHand,
            Spriggull agent,
            HealthObject health,
            NetworkEntity netEntity)
        {
            SpriggullRoot = spriggullRoot;
            RootInstanceId = spriggullRoot.GetInstanceID();
            Holder = holder;
            HoldingController = holdingController;
            IsLeftHand = isLeftHand;
            Agent = agent;
            Health = health;
            NetworkEntity = netEntity;

            _walker = spriggullRoot.GetComponentInChildren<Walker>(true);
            _navigator = spriggullRoot.GetComponentInChildren<Navigator>(true);
            _director = spriggullRoot.GetComponentInChildren<Director>(true);
            _flail = spriggullRoot.GetComponentInChildren<SpriggullFlail>(true);
            _rootRb = spriggullRoot.GetComponent<Rigidbody>();
            _netRb = spriggullRoot.GetComponent<NetworkRigidbody>();
            _animator = spriggullRoot.GetComponentInChildren<Animator>(true);

            _allColliders = spriggullRoot.GetComponentsInChildren<Collider>(true);
            _savedColliderEnabled = new bool[_allColliders.Length];

            if (agent != null && BeakFieldRef != null)
            {
                try
                {
                    _beakImpactor = BeakFieldRef(agent);
                }
                catch
                {
                    _beakImpactor = null;
                }
            }

            if (_beakImpactor == null)
                _beakImpactor = spriggullRoot.GetComponentInChildren<FixedImpactor>(true);
        }

        public bool IsValid =>
            SpriggullRoot != null &&
            SpriggullRoot.activeInHierarchy &&
            Holder != null &&
            (Health == null || Health.Health > 0f);

        public Vector3 CurrentWorldPosition
        {
            get
            {
                if (Health != null && Health.Core != null)
                    return Health.Core.position;
                if (Agent != null && Agent.Body != null)
                    return Agent.Body.position;
                return SpriggullRoot != null ? SpriggullRoot.transform.position : Vector3.zero;
            }
        }

        public void BeginHold(RawConfigSnapshot cfg)
        {
            _holdStartTime = Time.unscaledTime;
            _nextSquawkTime = _holdStartTime + 0.15f;
            _nextHapticTime = _holdStartTime;

            _lastDesiredPos = SpriggullRoot.transform.position;
            _lastDesiredRot = SpriggullRoot.transform.rotation;

            SuspendForCarry();

            if (cfg.EnableFlailAudioAndHaptics)
            {
                _activeSquawk = EatingAndSquawkFeedback.PlayHeldSquawk(SpriggullRoot);
                VrHandInputReader.TryPulseHaptic(Holder, HoldingController, 0.35f, 0.08f, 110f);
            }
        }

        public void UpdateCarriedPose(Transform handAnchor, RawConfigSnapshot cfg)
        {
            if (!IsValid || handAnchor == null)
                return;

            float now = Time.unscaledTime;
            float elapsed = now - _holdStartTime;

            float squirmY = Mathf.Sin(elapsed * 15f) * 0.020f;
            float squirmYaw = Mathf.Sin(elapsed * 12f) * 14f;
            float squirmRoll = Mathf.Cos(elapsed * 17f) * 11f;

            float signedX = IsLeftHand ? -cfg.HoldOffsetX : cfg.HoldOffsetX;
            Vector3 localOffset = new Vector3(signedX, cfg.HoldOffsetY + squirmY, cfg.HoldOffsetZ);
            Vector3 desiredPos = handAnchor.TransformPoint(localOffset);

            Quaternion localTilt = Quaternion.Euler(10f, squirmYaw, squirmRoll);
            Quaternion desiredRot = handAnchor.rotation * localTilt;

            float t = Mathf.Clamp01(Time.deltaTime * 30f);
            _lastDesiredPos = Vector3.Lerp(SpriggullRoot.transform.position, desiredPos, t);
            _lastDesiredRot = Quaternion.Slerp(SpriggullRoot.transform.rotation, desiredRot, t);

            ApplyPinnedPose();

            if (cfg.EnableFlailAudioAndHaptics)
            {
                if (now >= _nextHapticTime)
                {
                    _nextHapticTime = now + HapticIntervalSeconds;
                    VrHandInputReader.TryPulseHaptic(Holder, HoldingController, 0.16f, 0.05f, 95f);
                }

                if (now >= _nextSquawkTime)
                {
                    _nextSquawkTime = now + SquawkIntervalSeconds;
                    _activeSquawk = EatingAndSquawkFeedback.PlayHeldSquawk(SpriggullRoot);
                }
            }
        }

        public void SyncPhysicsPose()
        {
            if (!_suspended || !IsValid)
                return;

            if (Agent != null && NetworkSceneManager.IsServer && Agent.IsEnabled)
            {
                Agent.CancelCurrentAction();
                Agent.IsEnabled = false;
            }

            if (_walker != null && _walker.gameObject.activeSelf)
                _walker.gameObject.SetActive(false);

            ApplyPinnedPose();
        }

        /// <summary>
        /// Restores physics, gravity, colliders (with temporary player ignore), and imparts release velocities
        /// while leaving AI disabled until <see cref="RecoveringSpriggullTracker"/> finishes its recovery delay.
        /// </summary>
        public SavedSpriggullAiState ReleaseForThrow(
            Vector3 linearVelocity,
            Vector3 angularVelocity,
            Collider[] playerColliders)
        {
            if (!_suspended)
                return null;

            _suspended = false;
            EatingAndSquawkFeedback.StopAudioControl(_activeSquawk);
            _activeSquawk = null;

            if (SpriggullRoot == null)
                return null;

            var ignoredList = new List<Collider>();
            try
            {
                for (int i = 0; i < _allColliders.Length; i++)
                {
                    Collider col = _allColliders[i];
                    if (col == null)
                        continue;

                    col.enabled = _savedColliderEnabled[i];
                    if (!col.enabled || playerColliders == null)
                        continue;

                    for (int p = 0; p < playerColliders.Length; p++)
                    {
                        Collider pCol = playerColliders[p];
                        if (pCol != null && pCol.enabled)
                        {
                            Physics.IgnoreCollision(col, pCol, true);
                            if (!ignoredList.Contains(pCol))
                                ignoredList.Add(pCol);
                        }
                    }
                }

                if (_rootRb != null)
                {
                    _rootRb.useGravity = _savedRootRbUseGravity;
                    _rootRb.isKinematic = _savedRootRbKinematic;
                    _rootRb.detectCollisions = _savedRootRbDetectCollisions;

                    if (!_rootRb.isKinematic)
                    {
                        _rootRb.velocity = linearVelocity;
                        _rootRb.angularVelocity = angularVelocity;
                    }
                }

                if (_netRb != null)
                    _netRb.isSuspended = _savedNetRbSuspended;
            }
            catch
            {
                // Ignore errors if object is mid-destroy.
            }

            return new SavedSpriggullAiState
            {
                SpriggullRoot = SpriggullRoot,
                Agent = Agent,
                Health = Health,
                Walker = _walker,
                Navigator = _navigator,
                Director = _director,
                Flail = _flail,
                BeakImpactor = _beakImpactor,
                Animator = _animator,
                SavedAgentEnabled = _savedAgentEnabled,
                SavedWalkerEnabled = _savedWalkerEnabled,
                SavedWalkerGoActive = _savedWalkerGoActive,
                SavedNavigatorEnabled = _savedNavigatorEnabled,
                SavedDirectorEnabled = _savedDirectorEnabled,
                SavedFlailEnabled = _savedFlailEnabled,
                SavedBeakEnabled = _savedBeakEnabled,
                SavedAnimatorSpeedCaptured = _savedAnimatorSpeedCaptured,
                SavedAnimatorSpeed = _savedAnimatorSpeed,
                SavedIsFlailing = _savedIsFlailing,
                HasSavedIsFlailing = _hasSavedIsFlailing,
                BirdColliders = _allColliders,
                IgnoredPlayerColliders = ignoredList.ToArray()
            };
        }

        /// <summary>
        /// Immediately restores all saved components and physics state (used on external kill, disconnect, or abort).
        /// </summary>
        public void RestoreAllImmediately(bool resetMotion)
        {
            if (!_suspended)
                return;

            _suspended = false;
            EatingAndSquawkFeedback.StopAudioControl(_activeSquawk);
            _activeSquawk = null;

            if (SpriggullRoot == null)
                return;

            try
            {
                RestoreAnimationState();

                for (int i = 0; i < _allColliders.Length; i++)
                {
                    Collider col = _allColliders[i];
                    if (col != null)
                        col.enabled = _savedColliderEnabled[i];
                }

                if (_rootRb != null)
                {
                    _rootRb.useGravity = _savedRootRbUseGravity;
                    _rootRb.isKinematic = _savedRootRbKinematic;
                    _rootRb.detectCollisions = _savedRootRbDetectCollisions;
                    if (resetMotion && !_rootRb.isKinematic)
                    {
                        _rootRb.velocity = Vector3.zero;
                        _rootRb.angularVelocity = Vector3.zero;
                    }
                }

                if (_netRb != null)
                    _netRb.isSuspended = _savedNetRbSuspended;

                RestoreAiComponents(
                    Agent,
                    _walker,
                    _navigator,
                    _director,
                    _flail,
                    _beakImpactor,
                    _savedAgentEnabled,
                    _savedWalkerEnabled,
                    _savedWalkerGoActive,
                    _savedNavigatorEnabled,
                    _savedDirectorEnabled,
                    _savedFlailEnabled,
                    _savedBeakEnabled);
            }
            catch
            {
                // Ignore restoration errors if entity is mid-destroy.
            }
        }

        public void PrepareForConsumption()
        {
            _suspended = false;
            EatingAndSquawkFeedback.StopAudioControl(_activeSquawk);
            _activeSquawk = null;
        }

        internal static void RestoreAiComponents(
            Spriggull agent,
            Walker walker,
            Navigator navigator,
            Director director,
            SpriggullFlail flail,
            FixedImpactor beakImpactor,
            bool savedAgentEnabled,
            bool savedWalkerEnabled,
            bool savedWalkerGoActive,
            bool savedNavigatorEnabled,
            bool savedDirectorEnabled,
            bool savedFlailEnabled,
            bool savedBeakEnabled)
        {
            if (flail != null)
                flail.enabled = savedFlailEnabled;

            if (beakImpactor != null)
                beakImpactor.enabled = savedBeakEnabled;

            if (walker != null)
            {
                if (savedWalkerGoActive && !walker.gameObject.activeSelf)
                    walker.gameObject.SetActive(true);
                walker.enabled = savedWalkerEnabled;
                if (NetworkSceneManager.IsServer)
                    walker.ClearBlocked();
            }

            if (navigator != null)
            {
                navigator.enabled = savedNavigatorEnabled;
                if (NetworkSceneManager.IsServer)
                    navigator.ResetPosition();
            }

            if (director != null)
                director.enabled = savedDirectorEnabled;

            if (agent != null && NetworkSceneManager.IsServer)
                agent.IsEnabled = savedAgentEnabled;
        }

        private void ApplyPinnedPose()
        {
            SpriggullRoot.transform.SetPositionAndRotation(_lastDesiredPos, _lastDesiredRot);

            if (_rootRb != null)
            {
                if (!_rootRb.isKinematic)
                {
                    _rootRb.velocity = Vector3.zero;
                    _rootRb.angularVelocity = Vector3.zero;
                    _rootRb.isKinematic = true;
                }

                _rootRb.position = _lastDesiredPos;
                _rootRb.rotation = _lastDesiredRot;
            }
        }

        private void SuspendForCarry()
        {
            if (_suspended)
                return;

            _suspended = true;

            if (Agent != null)
            {
                _savedAgentEnabled = Agent.IsEnabled;
                if (NetworkSceneManager.IsServer)
                {
                    Agent.CancelCurrentAction();
                    Agent.IsEnabled = false;
                }

                SetFlailingAnimation(true);
            }

            if (_walker != null)
            {
                _savedWalkerEnabled = _walker.enabled;
                _savedWalkerGoActive = _walker.gameObject.activeSelf;
                if (NetworkSceneManager.IsServer)
                    _walker.StopNormalizedMove();
                _walker.enabled = false;
                _walker.gameObject.SetActive(false);
            }

            if (_navigator != null)
            {
                _savedNavigatorEnabled = _navigator.enabled;
                if (NetworkSceneManager.IsServer)
                    _navigator.Stop();
                _navigator.enabled = false;
            }

            if (_director != null)
            {
                _savedDirectorEnabled = _director.enabled;
                if (NetworkSceneManager.IsServer)
                    _director.Stop();
                _director.enabled = false;
            }

            if (_flail != null)
            {
                _savedFlailEnabled = _flail.enabled;
                _flail.enabled = false;
            }

            if (_beakImpactor != null)
            {
                _savedBeakEnabled = _beakImpactor.enabled;
                _beakImpactor.enabled = false;
            }

            if (_netRb != null)
            {
                _savedNetRbSuspended = _netRb.isSuspended;
                if (!NetworkSceneManager.IsServer)
                    _netRb.isSuspended = true;
            }

            if (_rootRb != null)
            {
                _savedRootRbKinematic = _rootRb.isKinematic;
                _savedRootRbDetectCollisions = _rootRb.detectCollisions;
                _savedRootRbUseGravity = _rootRb.useGravity;
                if (!_rootRb.isKinematic)
                {
                    _rootRb.velocity = Vector3.zero;
                    _rootRb.angularVelocity = Vector3.zero;
                }
                _rootRb.useGravity = false;
                _rootRb.isKinematic = true;
                _rootRb.detectCollisions = false;
            }

            // Disable colliders while clutched so the bird never pushes or launches the player.
            for (int i = 0; i < _allColliders.Length; i++)
            {
                Collider col = _allColliders[i];
                if (col != null)
                {
                    _savedColliderEnabled[i] = col.enabled;
                    col.enabled = false;
                }
            }

            if (_animator != null)
            {
                _savedAnimatorSpeed = _animator.speed;
                _savedAnimatorSpeedCaptured = true;
                _animator.speed = 1.65f;
            }
        }

        private void SetFlailingAnimation(bool active)
        {
            try
            {
                if (Agent != null && NetworkSceneManager.IsServer && Agent.NetworkAnimator != null)
                {
                    AnimatedBool flailBool = Agent.NetworkAnimator.GetBool("IsFlailing");
                    if (flailBool != null)
                    {
                        if (active && !_hasSavedIsFlailing)
                        {
                            _savedIsFlailing = flailBool.Value;
                            _hasSavedIsFlailing = true;
                        }
                        flailBool.Value = active ? true : _savedIsFlailing;
                    }
                }
                else if (_animator != null)
                {
                    _animator.SetBool("IsFlailing", active);
                }
            }
            catch
            {
                // Ignore if prefab animator lacks IsFlailing parameter.
            }
        }

        private void RestoreAnimationState()
        {
            if (_animator != null && _savedAnimatorSpeedCaptured)
            {
                _animator.speed = _savedAnimatorSpeed;
                _savedAnimatorSpeedCaptured = false;
            }

            if (_hasSavedIsFlailing)
            {
                SetFlailingAnimation(false);
                _hasSavedIsFlailing = false;
            }
            else if (_animator != null)
            {
                try
                {
                    _animator.SetBool("IsFlailing", false);
                }
                catch
                {
                    // Ignore missing parameter.
                }
            }
        }
    }
}
