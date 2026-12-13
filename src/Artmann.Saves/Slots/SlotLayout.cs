using System;
using System.Collections.Generic;
using System.IO;

namespace Artmann.Saves
{
    // The names of a slot's files. Files are written together as one transaction, in this order; every name a
    // store derives (backup, staged, marker) comes from here, so a layout fixes the format on disk.
    // Set it up fully before giving it to a store: the store reads it on every call.
    public sealed class SlotLayout
    {
        private readonly Dictionary<string, SlotTransform> _transforms =
            new Dictionary<string, SlotTransform>(StringComparer.Ordinal);

        public SlotLayout(params string[] files)
        {
            if (files == null || files.Length == 0)
            {
                throw new ArgumentException("A slot needs at least one file.", nameof(files));
            }

            Files = Array.AsReadOnly((string[])files.Clone());
        }

        // The transactional files, in commit order.
        public IReadOnlyList<string> Files { get; }

        // Exists while a write is not committed. Holds one '0' or '1' per file, in Files order: whether the file
        // existed before the write.
        public string Marker { get; set; } = "save-transaction";

        // "save.json" gives "save-backup.json": the previous generation, kept until the write commits.
        public string BackupName(string file)
        {
            return Path.GetFileNameWithoutExtension(file) + "-backup" + Path.GetExtension(file);
        }

        // "save.json" gives "save.json.tmp": the new content before it replaces the old.
        public string StagedName(string file)
        {
            return file + ".tmp";
        }

        // Runs encode on the file's bytes before they are written and decode after they are read, for compression
        // or encryption. Works for extras too.
        public SlotLayout Transform(string file, Func<byte[], byte[]> encode, Func<byte[], byte[]> decode)
        {
            _transforms[file] = new SlotTransform(
                encode ?? throw new ArgumentNullException(nameof(encode)),
                decode ?? throw new ArgumentNullException(nameof(decode)));
            return this;
        }

        public bool TryGetTransform(string file, out SlotTransform transform)
        {
            return _transforms.TryGetValue(file, out transform);
        }
    }

    public readonly struct SlotTransform
    {
        public readonly Func<byte[], byte[]> Encode;
        public readonly Func<byte[], byte[]> Decode;

        public SlotTransform(Func<byte[], byte[]> encode, Func<byte[], byte[]> decode)
        {
            Encode = encode;
            Decode = decode;
        }
    }
}
