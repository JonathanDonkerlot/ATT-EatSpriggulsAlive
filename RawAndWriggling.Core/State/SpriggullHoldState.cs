namespace RawAndWriggling.Core.State
{
    /// <summary>
    /// Lifecycle states for a single VR hand's Spriggull grab/eat interaction.
    /// </summary>
    public enum SpriggullHoldState
    {
        Idle = 0,
        Held = 1,
        Recovering = 2,
        Consumed = 3
    }
}
