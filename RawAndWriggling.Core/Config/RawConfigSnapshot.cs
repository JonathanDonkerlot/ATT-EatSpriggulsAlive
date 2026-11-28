namespace RawAndWriggling.Core.Config
{
    /// <summary>
    /// Immutable, validated snapshot of Raw &amp; Wriggling runtime configuration.
    /// </summary>
    public sealed class RawConfigSnapshot
    {
        public float GrabRadius { get; }
        public float MouthTriggerRadius { get; }
        public float HungerRestoreAmount { get; }
        public bool EnableFlailAudioAndHaptics { get; }
        public bool RawPenaltyEnabled { get; }
        public float AiRecoveryDelaySeconds { get; }
        public float ThrowVelocityMultiplier { get; }
        public float HoldOffsetX { get; }
        public float HoldOffsetY { get; }
        public float HoldOffsetZ { get; }
        public float MouthForwardOffset { get; }
        public float MouthVerticalOffset { get; }
        public float RawPenaltyPoisonStrength { get; }
        public float RawPenaltyDamage { get; }
        public bool EnableDebugLogging { get; }

        // v1.1.0: Two-handed grabbing, slow multi-bite eating, and server-side vanilla client effects
        public bool RequireTwoHandsToGrab { get; }
        public bool RequireTwoHandsToEat { get; }
        public float MaxHandSeparation { get; }
        public int BitesToEat { get; }
        public float BiteIntervalSeconds { get; }
        public float EatProgressResetGraceSeconds { get; }
        public bool IncrementalHungerRestore { get; }
        public bool EnableVanillaClientEffectsProxy { get; }

        public RawConfigSnapshot(
            float grabRadius = 0.45f,
            float mouthTriggerRadius = 0.26f,
            float hungerRestoreAmount = 1.0f,
            bool enableFlailAudioAndHaptics = true,
            bool rawPenaltyEnabled = false,
            float aiRecoveryDelaySeconds = 0.5f,
            float throwVelocityMultiplier = 1.15f,
            float holdOffsetX = 0.0f,
            float holdOffsetY = -0.08f,
            float holdOffsetZ = 0.08f,
            float mouthForwardOffset = 0.14f,
            float mouthVerticalOffset = -0.08f,
            float rawPenaltyPoisonStrength = 0.40f,
            float rawPenaltyDamage = 0.10f,
            bool enableDebugLogging = false,
            bool requireTwoHandsToGrab = false,
            bool requireTwoHandsToEat = false,
            float maxHandSeparation = 1.10f,
            int bitesToEat = 4,
            float biteIntervalSeconds = 0.65f,
            float eatProgressResetGraceSeconds = 1.5f,
            bool incrementalHungerRestore = true,
            bool enableVanillaClientEffectsProxy = true)
        {
            GrabRadius = Clamp(grabRadius, 0.15f, 1.50f, 0.45f);
            MouthTriggerRadius = Clamp(mouthTriggerRadius, 0.10f, 0.60f, 0.26f);
            HungerRestoreAmount = Clamp(hungerRestoreAmount, 0.0f, 1.0f, 1.0f);
            EnableFlailAudioAndHaptics = enableFlailAudioAndHaptics;
            RawPenaltyEnabled = rawPenaltyEnabled;
            AiRecoveryDelaySeconds = Clamp(aiRecoveryDelaySeconds, 0.1f, 3.0f, 0.5f);
            ThrowVelocityMultiplier = Clamp(throwVelocityMultiplier, 0.1f, 3.0f, 1.15f);
            HoldOffsetX = Clamp(holdOffsetX, -0.35f, 0.35f, 0.0f);
            HoldOffsetY = Clamp(holdOffsetY, -0.35f, 0.35f, -0.08f);
            HoldOffsetZ = Clamp(holdOffsetZ, -0.35f, 0.35f, 0.08f);
            MouthForwardOffset = Clamp(mouthForwardOffset, 0.02f, 0.40f, 0.14f);
            MouthVerticalOffset = Clamp(mouthVerticalOffset, -0.30f, 0.20f, -0.08f);
            RawPenaltyPoisonStrength = Clamp(rawPenaltyPoisonStrength, 0.0f, 5.0f, 0.40f);
            RawPenaltyDamage = Clamp(rawPenaltyDamage, 0.0f, 2.0f, 0.10f);
            EnableDebugLogging = enableDebugLogging;

            RequireTwoHandsToGrab = requireTwoHandsToGrab;
            RequireTwoHandsToEat = requireTwoHandsToEat;
            MaxHandSeparation = Clamp(maxHandSeparation, 0.35f, 2.00f, 1.10f);
            BitesToEat = ClampInt(bitesToEat, 1, 10, 4);
            BiteIntervalSeconds = Clamp(biteIntervalSeconds, 0.25f, 2.00f, 0.65f);
            EatProgressResetGraceSeconds = Clamp(eatProgressResetGraceSeconds, 0.20f, 5.00f, 1.50f);
            IncrementalHungerRestore = incrementalHungerRestore;
            EnableVanillaClientEffectsProxy = enableVanillaClientEffectsProxy;
        }

        private static float Clamp(float value, float min, float max, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                return fallback;
            if (value < min)
                return min;
            if (value > max)
                return max;
            return value;
        }

        private static int ClampInt(int value, int min, int max, int fallback)
        {
            if (value < min)
                return min;
            if (value > max)
                return max;
            return value;
        }
    }
}
