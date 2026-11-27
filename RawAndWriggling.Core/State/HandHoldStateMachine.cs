using System.Collections.Generic;

namespace RawAndWriggling.Core.State
{
    /// <summary>
    /// Explicit state machine for a single VR hand slot holding, releasing, or eating a Spriggull.
    /// </summary>
    public sealed class HandHoldStateMachine
    {
        public SpriggullHoldState State { get; private set; } = SpriggullHoldState.Idle;
        public int HeldEntityId { get; private set; }

        public bool TryBeginHold(int entityId)
        {
            if (State != SpriggullHoldState.Idle || entityId == 0)
                return false;

            State = SpriggullHoldState.Held;
            HeldEntityId = entityId;
            return true;
        }

        public bool TryReleaseToRecover()
        {
            if (State != SpriggullHoldState.Held)
                return false;

            State = SpriggullHoldState.Recovering;
            HeldEntityId = 0;
            State = SpriggullHoldState.Idle;
            return true;
        }

        public bool TryConsume()
        {
            if (State != SpriggullHoldState.Held)
                return false;

            State = SpriggullHoldState.Consumed;
            HeldEntityId = 0;
            State = SpriggullHoldState.Idle;
            return true;
        }

        public void AbortHold()
        {
            HeldEntityId = 0;
            State = SpriggullHoldState.Idle;
        }
    }

    /// <summary>
    /// Ensures at most one player/hand can claim and hold a given Spriggull entity at any time.
    /// </summary>
    public sealed class SpriggullOwnershipRegistry
    {
        private readonly Dictionary<int, int> _entityToOwner = new Dictionary<int, int>();

        public int Count => _entityToOwner.Count;

        public bool IsHeld(int entityId) => entityId != 0 && _entityToOwner.ContainsKey(entityId);

        public bool TryGetOwner(int entityId, out int ownerId)
        {
            if (entityId != 0)
                return _entityToOwner.TryGetValue(entityId, out ownerId);

            ownerId = 0;
            return false;
        }

        public bool TryAcquire(int entityId, int ownerId)
        {
            if (entityId == 0 || ownerId == 0)
                return false;

            if (_entityToOwner.ContainsKey(entityId))
                return false;

            _entityToOwner[entityId] = ownerId;
            return true;
        }

        public bool Release(int entityId, int ownerId)
        {
            if (entityId == 0)
                return false;

            if (_entityToOwner.TryGetValue(entityId, out int currentOwner) && currentOwner == ownerId)
            {
                _entityToOwner.Remove(entityId);
                return true;
            }

            return false;
        }

        public void ForceRelease(int entityId)
        {
            if (entityId != 0)
                _entityToOwner.Remove(entityId);
        }

        public void Clear() => _entityToOwner.Clear();
    }
}
