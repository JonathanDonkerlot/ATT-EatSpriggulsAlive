using RawAndWriggling.Core.Detection;
using RawAndWriggling.Core.Math;
using Xunit;

namespace RawAndWriggling.Tests
{
    public sealed class MouthZoneEvaluatorTests
    {
        [Fact]
        public void IsInsideMouthZone_ReturnsTrue_WhenDirectlyInFrontOfMouth()
        {
            var headPos = new Vec3(0f, 1.6f, 0f);
            var birdPos = new Vec3(0f, 1.52f, 0.18f);

            bool inside = MouthZoneEvaluator.IsInsideMouthZone(
                headPos,
                Vec3.Forward,
                Vec3.Up,
                nativeEaterPos: null,
                birdPos,
                mouthTriggerRadius: 0.24f,
                forwardOffset: 0.14f,
                verticalOffset: -0.08f);

            Assert.True(inside);
        }

        [Fact]
        public void IsInsideMouthZone_ReturnsFalse_WhenBehindHeadNearBackpack()
        {
            var headPos = new Vec3(0f, 1.6f, 0f);
            // Very close to head radius, but behind the player (negative Z) near backpack/shoulder slot
            var behindHeadPos = new Vec3(0f, 1.55f, -0.05f);

            bool inside = MouthZoneEvaluator.IsInsideMouthZone(
                headPos,
                Vec3.Forward,
                Vec3.Up,
                nativeEaterPos: null,
                behindHeadPos,
                mouthTriggerRadius: 0.30f,
                forwardOffset: 0.14f,
                verticalOffset: -0.08f);

            Assert.False(inside);
        }

        [Fact]
        public void IsInsideMouthZone_UsesNativeEaterPosition_WhenProvided()
        {
            var headPos = new Vec3(0f, 1.6f, 0f);
            var nativeMouth = new Vec3(0f, 1.50f, 0.20f);
            var birdPos = new Vec3(0.05f, 1.50f, 0.22f);

            bool inside = MouthZoneEvaluator.IsInsideMouthZone(
                headPos,
                Vec3.Forward,
                Vec3.Up,
                nativeEaterPos: nativeMouth,
                birdPos,
                mouthTriggerRadius: 0.15f,
                forwardOffset: 0.14f,
                verticalOffset: -0.08f);

            Assert.True(inside);
        }

        [Fact]
        public void IsInsideMouthZone_ReturnsFalse_WhenBeyondMouthRadius()
        {
            var headPos = new Vec3(0f, 1.6f, 0f);
            var birdPos = new Vec3(0f, 1.52f, 0.65f);

            bool inside = MouthZoneEvaluator.IsInsideMouthZone(
                headPos,
                Vec3.Forward,
                Vec3.Up,
                nativeEaterPos: null,
                birdPos,
                mouthTriggerRadius: 0.24f,
                forwardOffset: 0.14f,
                verticalOffset: -0.08f);

            Assert.False(inside);
        }
    }
}
