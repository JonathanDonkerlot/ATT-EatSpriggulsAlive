using Alta.Networking.Animation;
using UnityEngine;

namespace RawAndWriggling.Runtime
{
    /// <summary>
    /// Tracks a recently released/thrown Spriggull during its brief recovery window,
    /// then cleanly re-enables player collisions and Spriggull AI without NREs.
    /// </summary>
    internal sealed class RecoveringSpriggullTracker
    {
        private readonly SavedSpriggullAiState _state;
        private float _remainingSeconds;
        private bool _completed;

        public int RootInstanceId { get; }
        public bool IsFinished => _completed;

        public RecoveringSpriggullTracker(SavedSpriggullAiState state, float recoveryDelaySeconds)
        {
            _state = state;
            RootInstanceId = state != null && state.SpriggullRoot != null
                ? state.SpriggullRoot.GetInstanceID()
                : 0;
            _remainingSeconds = recoveryDelaySeconds;
        }

        public bool Tick(float deltaTime)
        {
            if (_completed)
                return true;

            if (_state == null ||
                _state.SpriggullRoot == null ||
                !_state.SpriggullRoot.activeInHierarchy ||
                (_state.Health != null && _state.Health.Health <= 0f))
            {
                RestoreColliderPairsOnly();
                _completed = true;
                return true;
            }

            _remainingSeconds -= deltaTime;
            if (_remainingSeconds > 0f)
                return false;

            CompleteRecovery();
            return true;
        }

        public void CancelAndRestoreColliders()
        {
            if (_completed)
                return;

            RestoreColliderPairsOnly();
            _completed = true;
        }

        private void CompleteRecovery()
        {
            _completed = true;
            RestoreColliderPairsOnly();

            try
            {
                if (_state.Animator != null && _state.SavedAnimatorSpeedCaptured)
                    _state.Animator.speed = _state.SavedAnimatorSpeed;

                if (_state.Agent != null && NetworkSceneManager.IsServer && _state.Agent.NetworkAnimator != null)
                {
                    AnimatedBool flailBool = _state.Agent.NetworkAnimator.GetBool("IsFlailing");
                    if (flailBool != null)
                        flailBool.Value = _state.HasSavedIsFlailing && _state.SavedIsFlailing;
                }
                else if (_state.Animator != null)
                {
                    _state.Animator.SetBool("IsFlailing", false);
                }

                HeldSpriggullSession.RestoreAiComponents(
                    _state.Agent,
                    _state.Walker,
                    _state.Navigator,
                    _state.Director,
                    _state.Flail,
                    _state.BeakImpactor,
                    _state.SavedAgentEnabled,
                    _state.SavedWalkerEnabled,
                    _state.SavedWalkerGoActive,
                    _state.SavedNavigatorEnabled,
                    _state.SavedDirectorEnabled,
                    _state.SavedFlailEnabled,
                    _state.SavedBeakEnabled);
            }
            catch
            {
                // Ignore if entity was destroyed concurrently.
            }
        }

        private void RestoreColliderPairsOnly()
        {
            if (_state == null || _state.BirdColliders == null || _state.IgnoredPlayerColliders == null)
                return;

            try
            {
                for (int i = 0; i < _state.BirdColliders.Length; i++)
                {
                    Collider birdCol = _state.BirdColliders[i];
                    if (birdCol == null)
                        continue;

                    for (int j = 0; j < _state.IgnoredPlayerColliders.Length; j++)
                    {
                        Collider playerCol = _state.IgnoredPlayerColliders[j];
                        if (playerCol != null)
                            Physics.IgnoreCollision(birdCol, playerCol, false);
                    }
                }
            }
            catch
            {
                // Ignore collider cleanup exceptions during scene teardown.
            }
        }
    }
}
