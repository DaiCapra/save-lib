namespace Artmann.Saves
{
    // What a game implements: how its world becomes files and back. TState is whatever Decode produces and Restore
    // consumes.
    public interface ISaveSource<TState, TMeta> where TMeta : SlotMetadata
    {
        // Main thread, with the simulation held. The returned content must be immutable from here on: it is written
        // on a worker thread while the game runs on. May do its own work in parallel; it need not be cheap.
        SlotFiles Capture();

        // Main thread, right after Capture. The library fills SavedAt, Version and IsTest. Null writes no metadata.
        TMeta Describe();

        // Any thread. Throw, or return null, when the files are broken: the store then tries the previous generation.
        TState Decode(SlotFiles files);

        // The caller's context (the game's main thread), with the simulation held. False = refused, the world is
        // untouched. Throwing = the world is gone, and the load throws too.
        bool Restore(TState state);
    }
}
