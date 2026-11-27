using System;

namespace RawAndWriggling.Core.Math
{
    /// <summary>
    /// Engine-agnostic quaternion helper for angular velocity estimation.
    /// </summary>
    public readonly struct Quat
    {
        public static readonly Quat Identity = new Quat(0f, 0f, 0f, 1f);

        public float X { get; }
        public float Y { get; }
        public float Z { get; }
        public float W { get; }

        public Quat(float x, float y, float z, float w)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        public Quat Normalized
        {
            get
            {
                float len = (float)System.Math.Sqrt((X * X) + (Y * Y) + (Z * Z) + (W * W));
                if (len <= 1e-6f)
                    return Identity;
                return new Quat(X / len, Y / len, Z / len, W / len);
            }
        }

        public Quat Conjugate => new Quat(-X, -Y, -Z, W);

        public static Quat operator *(Quat a, Quat b)
        {
            return new Quat(
                (a.W * b.X) + (a.X * b.W) + (a.Y * b.Z) - (a.Z * b.Y),
                (a.W * b.Y) - (a.X * b.Z) + (a.Y * b.W) + (a.Z * b.X),
                (a.W * b.Z) + (a.X * b.Y) - (a.Y * b.X) + (a.Z * b.W),
                (a.W * b.W) - (a.X * b.X) - (a.Y * b.Y) - (a.Z * b.Z));
        }

        /// <summary>
        /// Computes angular velocity vector (radians/second) rotating from <paramref name="from"/> to <paramref name="to"/> over <paramref name="dt"/>.
        /// </summary>
        public static Vec3 ComputeAngularVelocity(Quat from, Quat to, float dt)
        {
            if (dt <= 1e-4f)
                return Vec3.Zero;

            Quat delta = (to.Normalized * from.Normalized.Conjugate).Normalized;
            if (delta.W < 0f)
                delta = new Quat(-delta.X, -delta.Y, -delta.Z, -delta.W);

            float sinHalf = (float)System.Math.Sqrt((delta.X * delta.X) + (delta.Y * delta.Y) + (delta.Z * delta.Z));
            if (sinHalf < 1e-5f)
                return Vec3.Zero;

            float wClamped = delta.W > 1f ? 1f : (delta.W < -1f ? -1f : delta.W);
            float angle = 2f * (float)System.Math.Atan2(sinHalf, wClamped);
            float scale = angle / (sinHalf * dt);
            return new Vec3(delta.X * scale, delta.Y * scale, delta.Z * scale);
        }
    }
}
