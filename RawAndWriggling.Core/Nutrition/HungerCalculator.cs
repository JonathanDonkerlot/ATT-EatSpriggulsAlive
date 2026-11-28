namespace RawAndWriggling.Core.Nutrition
{
    /// <summary>
    /// Computes restored hunger stat base values matching ATT's Stat clamping semantics,
    /// including incremental intermediate-bite restores that preserve vanilla bite proxy triggers.
    /// </summary>
    public static class HungerCalculator
    {
        public static float ComputeNewBase(float currentBase, float minimum, float maximum, float restoreFraction)
        {
            if (maximum <= minimum)
                return minimum;

            float fraction = Clamp01(restoreFraction);
            float delta = (maximum - minimum) * fraction;
            float next = currentBase + delta;
            if (next < minimum)
                return minimum;
            if (next > maximum)
                return maximum;
            return next;
        }

        /// <summary>
        /// Restores an incremental fraction for a single intermediate bite, capping just below
        /// <paramref name="maximum"/> (when already below that cap) so vanilla <c>ConsumptionManager</c>
        /// keeps allowing bite SFX/VFX on remaining bites until the final bite tops off hunger.
        /// </summary>
        public static float ComputeIntermediateBiteBase(
            float currentBase,
            float minimum,
            float maximum,
            float totalRestoreFraction,
            int bitesToEat,
            float reserveBelowMax = 0.05f)
        {
            if (maximum <= minimum)
                return minimum;

            int bites = bitesToEat < 1 ? 1 : bitesToEat;
            float perBiteFraction = Clamp01(totalRestoreFraction) / bites;
            float next = ComputeNewBase(currentBase, minimum, maximum, perBiteFraction);

            float cap = maximum - (reserveBelowMax > 0f ? reserveBelowMax : 0f);
            if (cap < minimum)
                cap = minimum;

            if (currentBase < cap && next > cap)
                return cap;

            if (currentBase >= cap && currentBase < maximum && next >= maximum)
                return currentBase;

            return next;
        }

        private static float Clamp01(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                return 1.0f;
            if (value < 0.0f)
                return 0.0f;
            if (value > 1.0f)
                return 1.0f;
            return value;
        }
    }
}
