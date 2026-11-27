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
                0.24f,
                "Mouth Trigger Radius (m)",
                "Radius around the forward mouth zone that triggers eating a held Spriggull.");

            _hungerRestoreAmount = _category.CreateEntry(
                "HungerRestoreAmount",
                1.0f,
                "Hunger Restore Amount (0-1)",
                "Fraction of the hunger bar restored on eating a live Spriggull (1.0 = 100% full).");

            _enableFlailAudioAndHaptics = _category.CreateEntry(
                "EnableFlailAudioAndHaptics",
                true,
                "Enable Flail Audio & Haptics",
                "Play squawks and subtle controller haptic struggles while holding a live Spriggull.");

            _rawPenaltyEnabled = _category.CreateEntry(
                "RawPenaltyEnabled",
                false,
                "Raw Penalty Enabled",
                "If true, eating a live Spriggull applies minor poison/nausea and small raw-food damage.");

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
                "Lateral local hand offset for the clutched Spriggull.");

            _holdOffsetY = _category.CreateEntry(
                "HoldOffsetY",
                -0.08f,
                "Hold Offset Y (m)",
                "Vertical local hand offset for the clutched Spriggull.");

            _holdOffsetZ = _category.CreateEntry(
                "HoldOffsetZ",
                0.08f,
                "Hold Offset Z (m)",
                "Forward local hand offset for the clutched Spriggull.");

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
                "Logs grab, release, mouth eat, and cleanup events to MelonLoader console.");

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
                enableDebugLogging: _enableDebugLogging.Value);
        }
    }
}
