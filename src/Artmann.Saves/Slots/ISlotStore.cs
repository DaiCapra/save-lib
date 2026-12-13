using System;
using System.Collections.Generic;

namespace Artmann.Saves
{
    // Where slots live. A slot is named by a path-like string; SlotStore keeps each one as a folder.
    // Write and Delete are called from worker threads, so an implementation must be safe to call from any thread.
    // No member throws for a failed read or write: it reports through its result. A null argument, or files that
    // don't match the store's layout, is the caller's bug and does throw.
    public interface ISlotStore
    {
        // Replaces the slot's files as one unit: after a crash or an error part way, the slot holds either all the
        // old files or all the new ones. Extras (may be null) are written after the commit, best effort: a failed
        // extra is not a failed write. False when the write failed; the slot then still holds what it held before.
        bool Write(string slot, SlotFiles files, SlotFiles extras);

        // Reads the slot's files and gives them to decode. A decode that throws or returns null means the files
        // are broken: the store goes back to the previous generation where it still has one, and decodes once more.
        // Null when there is no save in the slot, or none that decodes. Finishes an interrupted write first.
        T Read<T>(string slot, Func<SlotFiles, T> decode) where T : class;

        // One extra file. Null when it is missing or can't be read.
        byte[] ReadExtra(string slot, string name);

        // True when the slot holds a save, a finished one or one that an interrupted write left recoverable.
        bool Exists(string slot);

        // Removes the slot and everything in it. True when it is gone, also when it never existed.
        bool Delete(string slot);

        // The slots directly under parent that hold a save. Empty when parent doesn't exist.
        IEnumerable<string> Slots(string parent);

        // Everything directly under parent that could hold slots, whether it does or not. Empty when parent
        // doesn't exist.
        IEnumerable<string> Groups(string parent);
    }
}
