namespace Artmann.Saves
{
    // One listed save.
    public sealed class SlotInfo<TMeta>
    {
        // The slot's folder name.
        public string Name;

        // The slot as the store names it: pass it to Load, Delete, ReadExtra.
        public string Slot;

        // Null when the metadata file is missing or unreadable.
        public TMeta Metadata;
    }
}
