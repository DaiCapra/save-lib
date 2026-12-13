using System.Threading.Tasks;

namespace Artmann.Saves
{
    // A named best-effort file made at save time, possibly finishing frames later (a screenshot from a GPU readback).
    // A late or failed extra never holds up or fails a save: the write waits SaveOptions.ExtraTimeout for it, then
    // goes on without it.
    public interface ISaveExtra
    {
        // The file name in the slot, e.g. "screenshot.png".
        string Name { get; }

        // Started on the main thread, before Capture. blocking: the caller will block the main thread on the save, so
        // return a finished task. Null, or a null result, = nothing.
        Task<byte[]> Capture(bool blocking);
    }
}
