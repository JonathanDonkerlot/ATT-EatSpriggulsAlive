using System;

namespace RawAndWriggling.Core.Math
{
    /// <summary>
    /// Engine-agnostic 3D vector for pure physics, geometry, and unit-testable calculations.
    /// </summary>
    public readonly struct Vec3
    {
        public static readonly Vec3 Zero = new Vec3(0f, 0f, 0f);
        public static readonly Vec3 Forward = new Vec3(0f, 0f, 1f);
        public static readonly Vec3 Up = new Vec3(0f, 1f, 0f);

        public float X { get; }
        public float Y { get; }
        public float Z { get; }

        public Vec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public float SqrMagnitude => (X * X) + (Y * Y) + (Z * Z);
        public float Magnitude => (float)System.Math.Sqrt(SqrMagnitude);

        public Vec3 Normalized
        {
            get
            {
                float mag = Magnitude;
                return mag > 1e-6f ? new Vec3(X / mag, Y / mag, Z / mag) : Zero;
            }
        }

        public static float Dot(Vec3 a, Vec3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

        public static Vec3 Cross(Vec3 a, Vec3 b) => new Vec3(
            (a.Y * b.Z) - (a.Z * b.Y),
            (a.Z * b.X) - (a.X * b.Z),
            (a.X * b.Y) - (a.Y * b.X));

        public static float Distance(Vec3 a, Vec3 b) => (a - b).Magnitude;

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator -(Vec3 v) => new Vec3(-v.X, -v.Y, -v.Z);
        public static Vec3 operator *(Vec3 v, float s) => new Vec3(v.X * s, v.Y * s, v.Z * s);
        public static Vec3 operator *(float s, Vec3 v) => new Vec3(v.X * s, v.Y * s, v.Z * s);
        public static Vec3 operator /(Vec3 v, float s) => new Vec3(v.X / s, v.Y / s, v.Z / s);
    }
}
