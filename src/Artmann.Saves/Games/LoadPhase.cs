namespace Artmann.Saves
{
    // Passed to LoadFromPath's onPhase before each phase, so the game can show its own (localized) text.
    public enum LoadPhase
    {
        Reading,
        Restoring,
    }
}
