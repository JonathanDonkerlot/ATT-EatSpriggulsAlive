namespace RawAndWriggling.Core.State
{
    public enum SlowEatEventKind
    {
        None = 0,
        IntermediateBite = 1,
        FinalBite = 2
    }

    public readonly struct SlowEatTickResult
    {
        public SlowEatEventKind Kind { get; }
        public int BiteIndex { get; }
        public int TotalBites { get; }

        public SlowEatTickResult(SlowEatEventKind kind, int biteIndex, int totalBites)
        {
            Kind = kind;
            BiteIndex = biteIndex;
            TotalBites = totalBites;
        }
    }

    /// <summary>
    /// Tracks progressive multi-bite consumption of a held live Spriggull while inside the mouth zone,
    /// supporting pause/grace reset when pulled away and a crisp initial bite followed by rhythmic chomps.
    /// </summary>
    public sealed class SlowEatTracker
    {
        public const float InitialBiteDelaySeconds = 0.18f;
        public const float ChompRecoilDurationSeconds = 0.20f;

        private float _biteTimer;
        private float _awayTimer;
        private int _totalBitesTarget = 4;

        public int BitesCompleted { get; private set; }
        public bool IsEating { get; private set; }
        public float ChompRecoilRemaining { get; private set; }

        public float BiteProgress01 =>
            _totalBitesTarget > 0
                ? Clamp01((float)BitesCompleted / _totalBitesTarget)
                : 0f;

        public float ChompRecoil01 =>
            ChompRecoilDurationSeconds > 0f
                ? Clamp01(ChompRecoilRemaining / ChompRecoilDurationSeconds)
                : 0f;

        public void Reset()
        {
            BitesCompleted = 0;
            IsEating = false;
            ChompRecoilRemaining = 0f;
            _biteTimer = 0f;
            _awayTimer = 0f;
        }

        public SlowEatTickResult Tick(
            bool isInMouthZone,
            float dt,
            int bitesToEat,
            float biteIntervalSeconds,
            float resetGraceSeconds)
        {
            if (dt < 0f || float.IsNaN(dt) || float.IsInfinity(dt))
                dt = 0f;

            _totalBitesTarget = bitesToEat < 1 ? 1 : bitesToEat;
            float interval = biteIntervalSeconds < 0.1f ? 0.1f : biteIntervalSeconds;
            float grace = resetGraceSeconds < 0.05f ? 0.05f : resetGraceSeconds;

            if (ChompRecoilRemaining > 0f)
            {
                ChompRecoilRemaining -= dt;
                if (ChompRecoilRemaining < 0f)
                    ChompRecoilRemaining = 0f;
            }

            if (!isInMouthZone)
            {
                IsEating = false;
                if (BitesCompleted > 0)
                {
                    _awayTimer += dt;
                    if (_awayTimer >= grace)
                    {
                        Reset();
                    }
                }
                else
                {
                    _biteTimer = 0f;
                }

                return new SlowEatTickResult(SlowEatEventKind.None, BitesCompleted, _totalBitesTarget);
            }

            _awayTimer = 0f;

            if (!IsEating)
            {
                IsEating = true;
                // First bite triggers quickly upon bringing bird to mouth; resuming mid-eat waits a short beat.
                float initialDelay = BitesCompleted == 0
                    ? System.Math.Min(InitialBiteDelaySeconds, interval)
                    : System.Math.Min(interval * 0.5f, interval);
                _biteTimer = initialDelay;
            }

            _biteTimer -= dt;
            if (_biteTimer > 0f)
            {
                return new SlowEatTickResult(SlowEatEventKind.None, BitesCompleted, _totalBitesTarget);
            }

            BitesCompleted++;
            ChompRecoilRemaining = ChompRecoilDurationSeconds;

            if (BitesCompleted >= _totalBitesTarget)
            {
                int finalCount = BitesCompleted;
                IsEating = false;
                return new SlowEatTickResult(SlowEatEventKind.FinalBite, finalCount, _totalBitesTarget);
            }

            _biteTimer = interval;
            return new SlowEatTickResult(SlowEatEventKind.IntermediateBite, BitesCompleted, _totalBitesTarget);
        }

        private static float Clamp01(float value)
        {
            if (value < 0f)
                return 0f;
            if (value > 1f)
                return 1f;
            return value;
        }
    }
}
