using RawAndWriggling.Core.Config;
using RawAndWriggling.Core.Nutrition;
using RawAndWriggling.Core.State;
using Xunit;

namespace RawAndWriggling.Tests
{
    public sealed class StateAndOwnershipTests
    {
        [Fact]
        public void OwnershipRegistry_LocksToFirstGrabberAndPreventsSecondPlayerSteal()
        {
            var registry = new SpriggullOwnershipRegistry();

            Assert.True(registry.TryAcquire(entityId: 101, ownerId: 1));
            Assert.False(registry.TryAcquire(entityId: 101, ownerId: 2));
            Assert.True(registry.IsHeld(101));
            Assert.True(registry.TryGetOwner(101, out int owner));
            Assert.Equal(1, owner);

            // Wrong owner cannot release
            Assert.False(registry.Release(101, ownerId: 2));
            Assert.True(registry.IsHeld(101));

            // Original owner releases cleanly, allowing another player to grab
            Assert.True(registry.Release(101, ownerId: 1));
            Assert.False(registry.IsHeld(101));
            Assert.True(registry.TryAcquire(101, ownerId: 2));
        }

        [Fact]
        public void HandHoldStateMachine_SupportsGrabReleaseEatAndAbortTransitions()
        {
            var fsm = new HandHoldStateMachine();
            Assert.Equal(SpriggullHoldState.Idle, fsm.State);

            Assert.True(fsm.TryBeginHold(42));
            Assert.Equal(SpriggullHoldState.Held, fsm.State);
            Assert.Equal(42, fsm.HeldEntityId);

            Assert.False(fsm.TryBeginHold(99));

            Assert.True(fsm.TryReleaseToRecover());
            Assert.Equal(SpriggullHoldState.Idle, fsm.State);
            Assert.Equal(0, fsm.HeldEntityId);

            Assert.True(fsm.TryBeginHold(77));
            Assert.True(fsm.TryConsume());
            Assert.Equal(SpriggullHoldState.Idle, fsm.State);
            Assert.Equal(0, fsm.HeldEntityId);

            Assert.True(fsm.TryBeginHold(88));
            fsm.AbortHold();
            Assert.Equal(SpriggullHoldState.Idle, fsm.State);
            Assert.Equal(0, fsm.HeldEntityId);
        }

        [Fact]
        public void HungerCalculator_RestoresFullBarAndClampsAtMaximum()
        {
            Assert.Equal(10f, HungerCalculator.ComputeNewBase(2.5f, 0f, 10f, 1.0f));
            Assert.Equal(7.5f, HungerCalculator.ComputeNewBase(2.5f, 0f, 10f, 0.5f));
            Assert.Equal(10f, HungerCalculator.ComputeNewBase(8.0f, 0f, 10f, 0.5f));
            Assert.Equal(2.5f, HungerCalculator.ComputeNewBase(2.5f, 0f, 10f, -1.0f));
        }

        [Fact]
        public void ConfigSnapshot_ClampsInvalidAndOutOfRangeValues()
        {
            var cfg = new RawConfigSnapshot(
                grabRadius: -5f,
                mouthTriggerRadius: 99f,
                hungerRestoreAmount: float.NaN,
                aiRecoveryDelaySeconds: 0.01f);

            Assert.Equal(0.15f, cfg.GrabRadius);
            Assert.Equal(0.60f, cfg.MouthTriggerRadius);
            Assert.Equal(1.0f, cfg.HungerRestoreAmount);
            Assert.Equal(0.1f, cfg.AiRecoveryDelaySeconds);
        }
    }
}
