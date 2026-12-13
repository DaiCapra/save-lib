using System.IO;

namespace Artmann.Saves
{
    // Every path of one slot, named by its layout.
    internal sealed class SlotPaths
    {
        public SlotPaths(string folder, SlotLayout layout)
        {
            Folder = folder;
            Marker = Path.Combine(folder, layout.Marker);
            StagedMarker = Path.Combine(folder, layout.StagedName(layout.Marker));
            Files = new FilePaths[layout.Files.Count];
            for (var i = 0; i < Files.Length; i++)
            {
                Files[i] = new FilePaths(folder, layout.Files[i], layout);
            }
        }

        public string Folder { get; }
        public string Marker { get; }
        public string StagedMarker { get; }

        // In commit order.
        public FilePaths[] Files { get; }

        public bool AnyFile()
        {
            foreach (var file in Files)
            {
                if (File.Exists(file.Path))
                {
                    return true;
                }
            }

            return false;
        }

        public bool AnyMissing()
        {
            return FirstMissing() >= 0;
        }

        public int FirstMissing()
        {
            for (var i = 0; i < Files.Length; i++)
            {
                if (!File.Exists(Files[i].Path))
                {
                    return i;
                }
            }

            return -1;
        }

        public bool AnyBackup()
        {
            foreach (var file in Files)
            {
                if (File.Exists(file.Backup))
                {
                    return true;
                }
            }

            return false;
        }

        public bool EveryBackup()
        {
            foreach (var file in Files)
            {
                if (!File.Exists(file.Backup))
                {
                    return false;
                }
            }

            return true;
        }

        public override string ToString()
        {
            return Folder;
        }
    }

    internal sealed class FilePaths
    {
        public FilePaths(string folder, string name, SlotLayout layout)
        {
            Name = name;
            Path = System.IO.Path.Combine(folder, name);
            Backup = System.IO.Path.Combine(folder, layout.BackupName(name));
            Staged = System.IO.Path.Combine(folder, layout.StagedName(name));
        }

        public string Name { get; }
        public string Path { get; }
        public string Backup { get; }
        public string Staged { get; }
    }
}
