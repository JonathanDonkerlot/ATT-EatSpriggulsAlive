namespace RawAndWriggling.Core.Nutrition
{
    /// <summary>
    /// Computes restored hunger stat base values matching ATT's Stat clamping semantics.
    /// </summary>
    public static class HungerCalculator
    {
        public static float ComputeNewBase(float currentBase, float minimum, float maximum, float restoreFraction)
        {
            if (maximum <= minimum)
                return minimum;

            float fraction = restoreFraction;
            if (float.IsNaN(fraction) || float.IsInfinity(fraction))
                fraction = 1.0f;
            if (fraction < 0.0f)
                fraction = 0.0f;
            else if (fraction > 1.0f)
                fraction = 1.0f;

            float delta = (maximum - minimum) * fraction;
            float next = currentBase + delta;
            if (next < minimum)
                return minimum;
            if (next > maximum)
                return maximum;
            return next;
        }
    }
}
