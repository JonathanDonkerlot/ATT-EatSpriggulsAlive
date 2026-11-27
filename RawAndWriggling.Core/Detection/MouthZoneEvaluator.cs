using RawAndWriggling.Core.Math;

namespace RawAndWriggling.Core.Detection
{
    /// <summary>
    /// Evaluates whether a held Spriggull is inside the player's forward-facing mouth eating zone,
    /// rejecting behind-head positions to avoid false triggers near shoulder/backpack slots.
    /// </summary>
    public static class MouthZoneEvaluator
    {
        public const float DefaultMinForwardDot = 0.25f;

        public static Vec3 ComputeMouthCenter(
            Vec3 headPos,
            Vec3 headForward,
            Vec3 headUp,
            Vec3? nativeEaterPos,
            float forwardOffset,
            float verticalOffset)
        {
            if (nativeEaterPos.HasValue)
                return nativeEaterPos.Value;

            Vec3 fwd = headForward.Normalized;
            if (fwd.SqrMagnitude < 1e-6f)
                fwd = Vec3.Forward;

            Vec3 up = headUp.Normalized;
            if (up.SqrMagnitude < 1e-6f)
                up = Vec3.Up;

            return headPos + (fwd * forwardOffset) + (up * verticalOffset);
        }

        public static bool IsInsideMouthZone(
            Vec3 headPos,
            Vec3 headForward,
            Vec3 headUp,
            Vec3? nativeEaterPos,
            Vec3 spriggullPos,
            float mouthTriggerRadius,
            float forwardOffset,
            float verticalOffset,
            float minForwardDot = DefaultMinForwardDot)
        {
            Vec3 fwd = headForward.Normalized;
            if (fwd.SqrMagnitude < 1e-6f)
                fwd = Vec3.Forward;

            Vec3 fromHead = spriggullPos - headPos;
            float distFromHead = fromHead.Magnitude;
            if (distFromHead > 1e-4f)
            {
                float forwardDot = Vec3.Dot(fromHead / distFromHead, fwd);
                if (forwardDot < minForwardDot)
                    return false;
            }

            Vec3 mouthCenter = ComputeMouthCenter(
                headPos,
                headForward,
                headUp,
                nativeEaterPos,
                forwardOffset,
                verticalOffset);

            return Vec3.Distance(spriggullPos, mouthCenter) <= mouthTriggerRadius;
        }
    }
}
