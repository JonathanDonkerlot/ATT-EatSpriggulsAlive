using MelonLoader;
using RawAndWriggling.Core.Config;

namespace RawAndWriggling.Config
{
    /// <summary>
    /// MelonPreferences-backed configuration for Raw &amp; Wriggling.
    /// Persists automatically to UserData/MelonPreferences.cfg.
    /// </summary>
    internal sealed class ModConfig
    {
        private MelonPreferences_Category _category;
        private MelonPreferences_Entry<float> _grabRadius;
        private MelonPreferences_Entry<float> _mouthTriggerRadius;
        private MelonPreferences_Entry<float> _hungerRestoreAmount;
        private MelonPreferences_Entry<bool> _enableFlailAudioAndHaptics;
        private MelonPreferences_Entry<bool> _rawPenaltyEnabled;
        private MelonPreferences_Entry<float> _aiRecoveryDelaySeconds;
        private MelonPreferences_Entry<float> _throwVelocityMultiplier;
        private MelonPreferences_Entry<float> _holdOffsetX;
        private MelonPreferences_Entry<float> _holdOffsetY;
        private MelonPreferences_Entry<float> _holdOffsetZ;
        private MelonPreferences_Entry<float> _mouthForwardOffset;
        private MelonPreferences_Entry<float> _mouthVerticalOffset;
        private MelonPreferences_Entry<float> _rawPenaltyPoisonStrength;
        private MelonPreferences_Entry<float> _rawPenaltyDamage;
        private MelonPreferences_Entry<bool> _enableDebugLogging;

        // v1.1.0 preferences
        private MelonPreferences_Entry<bool> _requireTwoHandsToGrab;
        private MelonPreferences_Entry<bool> _requireTwoHandsToEat;
        private MelonPreferences_Entry<float> _maxHandSeparation;
        private MelonPreferences_Entry<int> _bitesToEat;
        private MelonPreferences_Entry<float> _biteIntervalSeconds;
        private MelonPreferences_Entry<float> _eatProgressResetGraceSeconds;
        private MelonPreferences_Entry<bool> _incrementalHungerRestore;
        private MelonPreferences_Entry<bool> _enableVanillaClientEffectsProxy;

        public RawConfigSnapshot Snapshot { get; private set; } = new RawConfigSnapshot();

        public void Initialize()
        {
            _category = MelonPreferences.CreateCategory("RawAndWriggling", "Raw & Wriggling");

            _grabRadius = _category.CreateEntry(
                "GrabRadius",
                0.45f,
                "Grab Radius (m)",
                "Maximum distance from an empty VR hand grip point to grab a live Spriggull.");

            _mouthTriggerRadius = _category.CreateEntry(
                "MouthTriggerRadius",
                0.26f,
                "Mouth Trigger Radius (m)",
                "Radius around the forward mouth zone that triggers eating a held Spriggull.");

            _hungerRestoreAmount = _category.CreateEntry(
                "HungerRestoreAmount",
                1.0f,
                "Hunger Restore Amount (0-1)",
                "Total fraction of the hunger bar restored upon finishing a live Spriggull (1.0 = 100% full).");

            _enableFlailAudioAndHaptics = _category.CreateEntry(
                "EnableFlailAudioAndHaptics",
                true,
                "Enable Flail Audio & Haptics",
                "Play squawks and subtle controller haptic struggles while holding a live Spriggull.");

            _rawPenaltyEnabled = _category.CreateEntry(
                "RawPenaltyEnabled",
                false,
                "Raw Penalty Enabled",
                "If true, finishing a live Spriggull applies minor poison/nausea and small non-lethal damage.");

            _requireTwoHandsToGrab = _category.CreateEntry(
                "RequireTwoHandsToGrab",
                false,
                "Require Two Hands To Grab",
                "If true, grabbing a live Spriggull requires both hands gripping; if false, supports both 1-hand and 2-hand grabs.");

            _requireTwoHandsToEat = _category.CreateEntry(
                "RequireTwoHandsToEat",
                false,
                "Require Two Hands To Eat",
                "If true, you must be holding the Spriggull with both hands to take bites.");

            _maxHandSeparation = _category.CreateEntry(
                "MaxHandSeparation",
                1.10f,
                "Max Two-Hand Separation (m)",
                "Maximum distance between left and right hands for a two-handed Spriggull hold.");

            _bitesToEat = _category.CreateEntry(
                "BitesToEat",
                4,
                "Bites To Eat",
                "Number of rhythmic bites required to slowly finish eating a live Spriggull.");

            _biteIntervalSeconds = _category.CreateEntry(
                "BiteIntervalSeconds",
                0.65f,
                "Bite Interval (s)",
                "Seconds between consecutive bites while holding a live Spriggull in the mouth zone.");

            _eatProgressResetGraceSeconds = _category.CreateEntry(
                "EatProgressResetGraceSeconds",
                1.50f,
                "Eat Progress Reset Grace (s)",
                "Seconds after pulling the Spriggull away from the mouth before bite progress resets.");

            _incrementalHungerRestore = _category.CreateEntry(
                "IncrementalHungerRestore",
                true,
                "Incremental Hunger Restore",
                "Restores hunger gradually on each bite before topping off on the final bite.");

            _enableVanillaClientEffectsProxy = _category.CreateEntry(
                "EnableVanillaClientEffectsProxy",
                true,
                "Enable Vanilla-Client SFX/VFX Proxy",
                "Spawns a brief micro-edible proxy and networked impact VFX so unmodded clients hear crunching and see particles.");

            _aiRecoveryDelaySeconds = _category.CreateEntry(
                "AiRecoveryDelaySeconds",
                0.5f,
                "AI Recovery Delay (s)",
                "Seconds after releasing/throwing a Spriggull before its AI resumes.");

            _throwVelocityMultiplier = _category.CreateEntry(
                "ThrowVelocityMultiplier",
                1.15f,
                "Throw Velocity Multiplier",
                "Multiplier applied to hand velocity when tossing a released Spriggull.");

            _holdOffsetX = _category.CreateEntry(
                "HoldOffsetX",
                0.0f,
                "Hold Offset X (m)",
                "Lateral local hand offset for a single-handed clutched Spriggull.");

            _holdOffsetY = _category.CreateEntry(
                "HoldOffsetY",
                -0.08f,
                "Hold Offset Y (m)",
                "Vertical local hand offset for a single-handed clutched Spriggull.");

            _holdOffsetZ = _category.CreateEntry(
                "HoldOffsetZ",
                0.08f,
                "Hold Offset Z (m)",
                "Forward local hand offset for a single-handed clutched Spriggull.");

            _mouthForwardOffset = _category.CreateEntry(
                "MouthForwardOffset",
                0.14f,
                "Mouth Forward Offset (m)",
                "Forward offset from HMD/Head transform to the mouth eating zone.");

            _mouthVerticalOffset = _category.CreateEntry(
                "MouthVerticalOffset",
                -0.08f,
                "Mouth Vertical Offset (m)",
                "Vertical offset from HMD/Head transform to the mouth eating zone.");

            _rawPenaltyPoisonStrength = _category.CreateEntry(
                "RawPenaltyPoisonStrength",
                0.40f,
                "Raw Penalty Poison Strength",
                "PoisonOverTime strength applied when RawPenaltyEnabled is true.");

            _rawPenaltyDamage = _category.CreateEntry(
                "RawPenaltyDamage",
                0.10f,
                "Raw Penalty Health Damage",
                "Minor non-lethal health damage applied when RawPenaltyEnabled is true.");

            _enableDebugLogging = _category.CreateEntry(
                "EnableDebugLogging",
                false,
                "Enable Debug Logging",
                "Logs grab, 2-hand upgrade, bite progression, release, and cleanup events to MelonLoader console.");

            Refresh();
        }

        public void Refresh()
        {
            if (_category == null)
                return;

            Snapshot = new RawConfigSnapshot(
                grabRadius: _grabRadius.Value,
                mouthTriggerRadius: _mouthTriggerRadius.Value,
                hungerRestoreAmount: _hungerRestoreAmount.Value,
                enableFlailAudioAndHaptics: _enableFlailAudioAndHaptics.Value,
                rawPenaltyEnabled: _rawPenaltyEnabled.Value,
                aiRecoveryDelaySeconds: _aiRecoveryDelaySeconds.Value,
                throwVelocityMultiplier: _throwVelocityMultiplier.Value,
                holdOffsetX: _holdOffsetX.Value,
                holdOffsetY: _holdOffsetY.Value,
                holdOffsetZ: _holdOffsetZ.Value,
                mouthForwardOffset: _mouthForwardOffset.Value,
                mouthVerticalOffset: _mouthVerticalOffset.Value,
                rawPenaltyPoisonStrength: _rawPenaltyPoisonStrength.Value,
                rawPenaltyDamage: _rawPenaltyDamage.Value,
                enableDebugLogging: _enableDebugLogging.Value,
                requireTwoHandsToGrab: _requireTwoHandsToGrab.Value,
                requireTwoHandsToEat: _requireTwoHandsToEat.Value,
                maxHandSeparation: _maxHandSeparation.Value,
                bitesToEat: _bitesToEat.Value,
                biteIntervalSeconds: _biteIntervalSeconds.Value,
                eatProgressResetGraceSeconds: _eatProgressResetGraceSeconds.Value,
                incrementalHungerRestore: _incrementalHungerRestore.Value,
                enableVanillaClientEffectsProxy: _enableVanillaClientEffectsProxy.Value);
        }
    }
}
