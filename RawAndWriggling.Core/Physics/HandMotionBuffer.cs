using RawAndWriggling.Core.Math;

namespace RawAndWriggling.Core.Physics
{
    /// <summary>
    /// Rolling ring buffer sampling hand positions and orientations to estimate clean release linear and angular velocity.
    /// </summary>
    public sealed class HandMotionBuffer
    {
        public const int DefaultCapacity = 12;
        public const float DefaultWindowSeconds = 0.14f;
        public const float MaxLinearSpeed = 18.0f;
        public const float MaxAngularSpeed = 20.0f;

        private readonly struct Sample
        {
            public readonly double Time;
            public readonly Vec3 Position;
            public readonly Quat Rotation;

            public Sample(double time, Vec3 position, Quat rotation)
            {
                Time = time;
                Position = position;
                Rotation = rotation;
            }
        }

        private readonly Sample[] _samples;
        private readonly float _windowSeconds;
        private int _head;
        private int _count;

        public HandMotionBuffer(int capacity = DefaultCapacity, float windowSeconds = DefaultWindowSeconds)
        {
            int safeCap = capacity < 2 ? 2 : capacity;
            _samples = new Sample[safeCap];
            _windowSeconds = windowSeconds > 0.02f ? windowSeconds : DefaultWindowSeconds;
        }

        public int Count => _count;

        public void Clear()
        {
            _head = 0;
            _count = 0;
        }

        public void Record(double time, Vec3 position, Quat rotation)
        {
            _samples[_head] = new Sample(time, position, rotation);
            _head = (_head + 1) % _samples.Length;
            if (_count < _samples.Length)
                _count++;
        }

        public void ComputeReleaseVelocities(
            double now,
            float multiplier,
            out Vec3 linearVelocity,
            out Vec3 angularVelocity)
        {
            linearVelocity = Vec3.Zero;
            angularVelocity = Vec3.Zero;

            if (_count < 2)
                return;

            int newestIdx = (_head - 1 + _samples.Length) % _samples.Length;
            Sample newest = _samples[newestIdx];

            if ((now - newest.Time) > 0.25)
                return;

            double cutoff = newest.Time - _windowSeconds;
            Sample oldestInWindow = newest;
            bool found = false;

            for (int i = 0; i < _count; i++)
            {
                int idx = (_head - 1 - i + _samples.Length) % _samples.Length;
                Sample s = _samples[idx];
                if (s.Time >= cutoff)
                {
                    oldestInWindow = s;
                    found = true;
                }
                else
                {
                    break;
                }
            }

            if (!found)
                return;

            float dt = (float)(newest.Time - oldestInWindow.Time);
            if (dt < 0.008f)
                return;

            Vec3 rawLinear = ((newest.Position - oldestInWindow.Position) / dt) * multiplier;
            linearVelocity = ClampMagnitude(rawLinear, MaxLinearSpeed);

            Vec3 rawAngular = Quat.ComputeAngularVelocity(oldestInWindow.Rotation, newest.Rotation, dt);
            angularVelocity = ClampMagnitude(rawAngular, MaxAngularSpeed);
        }

        private static Vec3 ClampMagnitude(Vec3 v, float maxMag)
        {
            float mag = v.Magnitude;
            if (mag <= maxMag || mag <= 1e-6f)
                return v;
            return v * (maxMag / mag);
        }
    }
}
