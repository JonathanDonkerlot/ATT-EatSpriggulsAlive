using RawAndWriggling.Core.Nutrition;
using RawAndWriggling.Core.State;
using Xunit;

namespace RawAndWriggling.Tests
{
    public sealed class SlowEatTrackerTests
    {
        [Fact]
        public void Tick_ProgressesThroughFourBites_ThenCompletesOnFinalBite()
        {
            var tracker = new SlowEatTracker();

            // First frame inside mouth zone: starts initial quick delay (0.18s)
            SlowEatTickResult r0 = tracker.Tick(true, 0.05f, 4, 0.65f, 1.5f);
            Assert.Equal(SlowEatEventKind.None, r0.Kind);
            Assert.True(tracker.IsEating);
            Assert.Equal(0, tracker.BitesCompleted);

            // Cross initial bite delay -> Bite 1/4
            SlowEatTickResult r1 = tracker.Tick(true, 0.14f, 4, 0.65f, 1.5f);
            Assert.Equal(SlowEatEventKind.IntermediateBite, r1.Kind);
            Assert.Equal(1, r1.BiteIndex);
            Assert.Equal(0.25f, tracker.BiteProgress01, precision: 3);
            Assert.True(tracker.ChompRecoil01 > 0.9f);

            // Subsequent bites at 0.65s intervals
            SlowEatTickResult r2 = tracker.Tick(true, 0.65f, 4, 0.65f, 1.5f);
            Assert.Equal(SlowEatEventKind.IntermediateBite, r2.Kind);
            Assert.Equal(2, r2.BiteIndex);

            SlowEatTickResult r3 = tracker.Tick(true, 0.65f, 4, 0.65f, 1.5f);
            Assert.Equal(SlowEatEventKind.IntermediateBite, r3.Kind);
            Assert.Equal(3, r3.BiteIndex);

            SlowEatTickResult r4 = tracker.Tick(true, 0.65f, 4, 0.65f, 1.5f);
            Assert.Equal(SlowEatEventKind.FinalBite, r4.Kind);
            Assert.Equal(4, r4.BiteIndex);
            Assert.False(tracker.IsEating);
        }

        [Fact]
        public void Tick_PreservesProgressDuringGraceWindow_AndResetsAfterGraceExpires()
        {
            var tracker = new SlowEatTracker();

            tracker.Tick(true, 0.20f, 4, 0.65f, 1.5f); // Bite 1
            Assert.Equal(1, tracker.BitesCompleted);

            // Pull away briefly (< 1.5s grace): pauses without resetting
            tracker.Tick(false, 0.80f, 4, 0.65f, 1.5f);
            Assert.False(tracker.IsEating);
            Assert.Equal(1, tracker.BitesCompleted);

            // Return to mouth and finish remaining bites
            tracker.Tick(true, 0.35f, 4, 0.65f, 1.5f); // Bite 2
            Assert.Equal(2, tracker.BitesCompleted);

            // Pull away past grace window (>= 1.5s): resets to 0
            tracker.Tick(false, 1.60f, 4, 0.65f, 1.5f);
            Assert.Equal(0, tracker.BitesCompleted);
        }

        [Fact]
        public void IntermediateHungerBite_StaysStrictlyBelowMaxUntilFinalBite()
        {
            float baseVal = 5.0f;
            const float min = 0f;
            const float max = 10f;

            // Bite 1..3 with totalRestore=1.0 and 4 bites (each ~2.5), capped below 9.95
            baseVal = HungerCalculator.ComputeIntermediateBiteBase(baseVal, min, max, 1.0f, 4);
            Assert.Equal(7.5f, baseVal, precision: 3);

            baseVal = HungerCalculator.ComputeIntermediateBiteBase(baseVal, min, max, 1.0f, 4);
            Assert.Equal(9.95f, baseVal, precision: 3);
            Assert.True(baseVal < max);

            baseVal = HungerCalculator.ComputeIntermediateBiteBase(baseVal, min, max, 1.0f, 4);
            Assert.Equal(9.95f, baseVal, precision: 3);
            Assert.True(baseVal < max);

            // Final bite reaches full max
            float finalVal = HungerCalculator.ComputeNewBase(baseVal, min, max, 1.0f);
            Assert.Equal(max, finalVal, precision: 3);
        }
    }
}
