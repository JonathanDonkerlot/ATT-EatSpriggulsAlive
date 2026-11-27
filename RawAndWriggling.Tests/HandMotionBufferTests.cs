using RawAndWriggling.Core.Math;
using RawAndWriggling.Core.Physics;
using Xunit;

namespace RawAndWriggling.Tests
{
    public sealed class HandMotionBufferTests
    {
        [Fact]
        public void ComputeReleaseVelocities_EstimatesLinearVelocityWithinWindow()
        {
            var buffer = new HandMotionBuffer();
            buffer.Record(1.00, new Vec3(0f, 1f, 0f), Quat.Identity);
            buffer.Record(1.05, new Vec3(0f, 1f, 0.25f), Quat.Identity);
            buffer.Record(1.10, new Vec3(0f, 1f, 0.50f), Quat.Identity);

            buffer.ComputeReleaseVelocities(1.10, 1.0f, out Vec3 lin, out Vec3 ang);

            Assert.InRange(lin.Z, 4.9f, 5.1f);
            Assert.True(ang.Magnitude < 0.01f);
        }

        [Fact]
        public void ComputeReleaseVelocities_ClampsExtremeLinearSpeed()
        {
            var buffer = new HandMotionBuffer();
            buffer.Record(1.00, new Vec3(0f, 0f, 0f), Quat.Identity);
            buffer.Record(1.05, new Vec3(10f, 0f, 0f), Quat.Identity);

            buffer.ComputeReleaseVelocities(1.05, 2.0f, out Vec3 lin, out _);

            Assert.InRange(lin.Magnitude, HandMotionBuffer.MaxLinearSpeed - 0.01f, HandMotionBuffer.MaxLinearSpeed + 0.01f);
        }

        [Fact]
        public void ComputeReleaseVelocities_ReturnsZero_WhenSamplesAreStale()
        {
            var buffer = new HandMotionBuffer();
            buffer.Record(1.00, new Vec3(0f, 0f, 0f), Quat.Identity);
            buffer.Record(1.05, new Vec3(1f, 0f, 0f), Quat.Identity);

            buffer.ComputeReleaseVelocities(2.00, 1.0f, out Vec3 lin, out Vec3 ang);

            Assert.Equal(0f, lin.Magnitude);
            Assert.Equal(0f, ang.Magnitude);
        }
    }
}
