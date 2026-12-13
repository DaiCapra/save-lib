using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Artmann.Saves
{
    // A folder per slot. A write stages every file, publishes a marker, swaps the files in layout order (each old
    // file kept as its backup) and deletes the marker to commit. A marker found later means that write did not
    // commit: every file goes back to what it was before it.
    public sealed class SlotStore : ISlotStore
    {
        private readonly SlotLayout _layout;
        private readonly SaveLog _log;
        private readonly object _lock = new object();

        public SlotStore(SlotLayout layout, SaveLog log = null)
        {
            _layout = layout ?? throw new ArgumentNullException(nameof(layout));
            _log = log ?? SaveLog.Silent;
        }

        public bool Write(string slot, SlotFiles files, SlotFiles extras)
        {
            var paths = PathsOf(slot);
            if (files == null)
            {
                throw new ArgumentNullException(nameof(files));
            }

            CheckNames(files);

            byte[][] content;
            try
            {
                content = Encode(files);
            }
            catch (Exception e)
            {
                _log.WriteError($"Failed to write save '{slot}': could not encode its files: {e.Message}");
                return false;
            }

            lock (_lock)
            {
                return WriteLocked(paths, content, extras);
            }
        }

        public T Read<T>(string slot, Func<SlotFiles, T> decode) where T : class
        {
            var paths = PathsOf(slot);
            if (decode == null)
            {
                throw new ArgumentNullException(nameof(decode));
            }

            lock (_lock)
            {
                if (!PrepareRead(paths))
                {
                    return null;
                }
            }

            var result = Load(paths, decode, "Failed to load save");
            if (result != null)
            {
                return result;
            }

            lock (_lock)
            {
                if (!RollBackToBackups(paths))
                {
                    return null;
                }
            }

            return Load(paths, decode, "Failed to load the previous generation of save");
        }

        public byte[] ReadExtra(string slot, string name)
        {
            if (name == null)
            {
                throw new ArgumentNullException(nameof(name));
            }

            var path = Path.Combine(PathsOf(slot).Folder, name);
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }

                return Decode(name, File.ReadAllBytes(path));
            }
            catch (Exception e)
            {
                _log.WriteWarning($"Could not read '{name}' of save '{slot}': {e.Message}");
                return null;
            }
        }

        // Matches what the first write of a slot leaves at any point: its first file, that file's backup, or the
        // marker.
        public bool Exists(string slot)
        {
            var paths = PathsOf(slot);
            var first = paths.Files[0];
            return File.Exists(first.Path) || File.Exists(first.Backup) || File.Exists(paths.Marker);
        }

        public bool Delete(string slot)
        {
            var paths = PathsOf(slot);
            lock (_lock)
            {
                try
                {
                    if (Directory.Exists(paths.Folder))
                    {
                        Directory.Delete(paths.Folder, recursive: true);
                    }

                    return true;
                }
                catch (Exception e)
                {
                    _log.WriteError($"Failed to delete save '{slot}': {e.Message}");
                    return false;
                }
            }
        }

        public IEnumerable<string> Slots(string parent)
        {
            var slots = new List<string>();
            foreach (var folder in Groups(parent))
            {
                if (Exists(folder))
                {
                    slots.Add(folder);
                }
            }

            return slots;
        }

        public IEnumerable<string> Groups(string parent)
        {
            if (parent == null)
            {
                throw new ArgumentNullException(nameof(parent));
            }

            try
            {
                return Directory.Exists(parent) ? Directory.GetDirectories(parent) : Array.Empty<string>();
            }
            catch (Exception e)
            {
                _log.WriteError($"Failed to list the folders in '{parent}': {e.Message}");
                return Array.Empty<string>();
            }
        }

        private bool WriteLocked(SlotPaths slot, byte[][] content, SlotFiles extras)
        {
            try
            {
                Directory.CreateDirectory(slot.Folder);

                // Finish any interrupted write before its backup names are reused.
                FinishTransaction(slot);
                if (slot.AnyMissing() && slot.AnyBackup())
                {
                    RestoreWithoutMarker(slot);
                }

                foreach (var file in slot.Files)
                {
                    DeleteFile(file.Backup);
                    DeleteFile(file.Staged);
                }
            }
            catch (Exception e)
            {
                _log.WriteError($"Failed to write save '{slot}': could not prepare the slot: {e.Message}");
                return false;
            }

            var step = "";
            try
            {
                for (var i = 0; i < slot.Files.Length; i++)
                {
                    step = $"could not stage '{slot.Files[i].Name}'";
                    WriteDurable(slot.Files[i].Staged, content[i]);
                }

                // Published atomically before any file moves. Its flags say which files existed before this write,
                // so a brand-new slot recovers to empty.
                step = "could not publish the transaction marker";
                PublishMarker(slot, ExistingFlags(slot));
            }
            catch (Exception e)
            {
                _log.WriteError($"Failed to write save '{slot}': {step}: {e.Message}");
                DeleteStaged(slot);
                return false;
            }

            try
            {
                foreach (var file in slot.Files)
                {
                    step = $"could not replace '{file.Name}'";
                    if (File.Exists(file.Path))
                    {
                        File.Move(file.Path, file.Backup);
                    }

                    File.Move(file.Staged, file.Path);
                }

                // Deleting the marker commits the write. The backups must last until then.
                step = "could not commit";
                File.Delete(slot.Marker);
            }
            catch (Exception e)
            {
                _log.WriteError($"Failed to write save '{slot}': {step}: {e.Message}");

                // Put the previous files back. If that fails too the marker stays, and the next Read or Write
                // finishes it.
                try
                {
                    FinishTransaction(slot);
                }
                catch (Exception recovery)
                {
                    _log.WriteError($"Could not restore save '{slot}' after a failed write, the next access retries: {recovery.Message}");
                }

                DeleteStaged(slot);
                return false;
            }

            WriteExtras(slot, extras);

            foreach (var file in slot.Files)
            {
                try
                {
                    DeleteFile(file.Backup);
                }
                catch (Exception e)
                {
                    _log.WriteWarning($"Could not delete '{Path.GetFileName(file.Backup)}' of save '{slot}': {e.Message}");
                }
            }

            return true;
        }

        private bool PrepareRead(SlotPaths slot)
        {
            try
            {
                FinishTransaction(slot);
                if (!slot.AnyFile() && !slot.AnyBackup())
                {
                    return false;
                }

                RestoreWithoutMarker(slot);
                return true;
            }
            catch (Exception e)
            {
                _log.WriteError($"Failed to load save '{slot}': {e.Message}");
                return false;
            }
        }

        private T Load<T>(SlotPaths slot, Func<SlotFiles, T> decode, string failure) where T : class
        {
            var files = new SlotFiles();
            try
            {
                lock (_lock)
                {
                    foreach (var file in slot.Files)
                    {
                        files.Add(file.Name, ReadFile(file));
                    }
                }
            }
            catch (Exception e)
            {
                _log.WriteError($"{failure} '{slot}': {e.Message}");
                return null;
            }

            try
            {
                var result = decode(files);
                if (result == null)
                {
                    _log.WriteError($"{failure} '{slot}': its files decoded to nothing.");
                }

                return result;
            }
            catch (Exception e)
            {
                _log.WriteError($"{failure} '{slot}': {e.Message}");
                return null;
            }
        }

        private byte[] ReadFile(FilePaths file)
        {
            try
            {
                return Decode(file.Name, File.ReadAllBytes(file.Path));
            }
            catch (Exception e)
            {
                throw new IOException($"could not read '{file.Name}': {e.Message}", e);
            }
        }

        // For files that are all present but don't decode: go back to the previous generation, if every file
        // still has one.
        private bool RollBackToBackups(SlotPaths slot)
        {
            if (!slot.EveryBackup())
            {
                return false;
            }

            try
            {
                RollBack(slot, AllOf(slot));
                _log.WriteInfo($"Save '{slot}' did not load; rolled it back to its previous generation.");
                return true;
            }
            catch (Exception e)
            {
                _log.WriteError($"Failed to roll save '{slot}' back to its previous generation, the next access retries: {e.Message}");
                return false;
            }
        }

        // A marker means the last write did not commit. Every file goes back to what it was before that write:
        // restored from its backup if the write had moved it there, deleted if it didn't exist. The marker goes
        // last, so a recovery that stops part way is run again from the start.
        private void FinishTransaction(SlotPaths slot)
        {
            if (!File.Exists(slot.Marker))
            {
                return;
            }

            var flags = File.ReadAllText(slot.Marker);
            if (flags.Length != slot.Files.Length || flags.Trim('0', '1').Length != 0)
            {
                throw new InvalidDataException($"its transaction marker holds '{flags}', expected one '0' or '1' for each of its {slot.Files.Length} files.");
            }

            for (var i = 0; i < slot.Files.Length; i++)
            {
                RestoreFile(slot.Files[i], existed: flags[i] == '1');
            }

            File.Delete(slot.Marker);
            _log.WriteInfo($"Save '{slot}' had an unfinished write; restored the files it held before.");
        }

        private static void RestoreFile(FilePaths file, bool existed)
        {
            if (!existed)
            {
                DeleteFile(file.Path);
                return;
            }

            // No backup: the write hadn't moved this file yet, or an earlier recovery already put it back.
            if (!File.Exists(file.Backup))
            {
                if (!File.Exists(file.Path))
                {
                    throw new IOException($"'{file.Name}' and its backup are both missing.");
                }

                return;
            }

            DeleteFile(file.Path);
            File.Move(file.Backup, file.Path);
        }

        // A file missing with backups beside it and no marker: left by a write from before the marker existed.
        // Files are swapped in layout order, so the first missing one is where that write stopped. Every file
        // before it already holds the new generation and goes back to its backup; the missing one comes from its
        // backup; files after it were never touched, so a stale backup of one must not replace it. (A later file
        // that is missing too can only come from its backup.)
        private void RestoreWithoutMarker(SlotPaths slot)
        {
            var first = slot.FirstMissing();
            if (first < 0)
            {
                return;
            }

            var restore = new bool[slot.Files.Length];
            var count = 0;
            for (var i = 0; i < slot.Files.Length; i++)
            {
                var file = slot.Files[i];
                restore[i] = i <= first || !File.Exists(file.Path);
                if (!restore[i])
                {
                    continue;
                }

                if (!File.Exists(file.Backup))
                {
                    throw new IOException(File.Exists(file.Path)
                        ? $"'{file.Name}' can't go back to the generation of the missing '{slot.Files[first].Name}': it has no backup."
                        : $"'{file.Name}' is missing and has no backup.");
                }

                count++;
            }

            // The first file alone: one move, nothing to keep in step.
            if (count == 1)
            {
                File.Move(slot.Files[0].Backup, slot.Files[0].Path);
            }
            else
            {
                RollBack(slot, restore);
            }

            _log.WriteInfo($"Save '{slot}' was missing '{slot.Files[first].Name}'; restored it from its backup.");
        }

        // Puts the chosen files back to their backups through the marker, so a rollback that stops part way is
        // finished by the next Read or Write and a mix of generations is never loaded.
        private static void RollBack(SlotPaths slot, bool[] restore)
        {
            for (var i = 0; i < slot.Files.Length; i++)
            {
                // A file that stays must not be restored by the marker from a stale backup.
                if (!restore[i])
                {
                    DeleteFile(slot.Files[i].Backup);
                }
            }

            PublishMarker(slot, new string('1', slot.Files.Length));
            for (var i = 0; i < slot.Files.Length; i++)
            {
                RestoreFile(slot.Files[i], existed: true);
            }

            File.Delete(slot.Marker);
        }

        private static void PublishMarker(SlotPaths slot, string flags)
        {
            DeleteFile(slot.StagedMarker);
            WriteDurable(slot.StagedMarker, Encoding.ASCII.GetBytes(flags));
            File.Move(slot.StagedMarker, slot.Marker);
        }

        private static string ExistingFlags(SlotPaths slot)
        {
            var flags = new char[slot.Files.Length];
            for (var i = 0; i < flags.Length; i++)
            {
                flags[i] = File.Exists(slot.Files[i].Path) ? '1' : '0';
            }

            return new string(flags);
        }

        private static bool[] AllOf(SlotPaths slot)
        {
            var all = new bool[slot.Files.Length];
            for (var i = 0; i < all.Length; i++)
            {
                all[i] = true;
            }

            return all;
        }

        private void DeleteStaged(SlotPaths slot)
        {
            try
            {
                foreach (var file in slot.Files)
                {
                    DeleteFile(file.Staged);
                }

                DeleteFile(slot.StagedMarker);
            }
            catch (Exception e)
            {
                _log.WriteWarning($"Could not clean up the staged files of save '{slot}': {e.Message}");
            }
        }

        private void WriteExtras(SlotPaths slot, SlotFiles extras)
        {
            if (extras == null)
            {
                return;
            }

            foreach (var name in extras.Names)
            {
                if (IsLayoutFile(name))
                {
                    _log.WriteWarning($"Skipped extra '{name}' of save '{slot}': it is one of the slot's own files.");
                    continue;
                }

                var bytes = extras.Bytes(name);
                if (bytes == null || bytes.Length == 0)
                {
                    continue;
                }

                try
                {
                    WriteDurable(Path.Combine(slot.Folder, name), Encode(name, bytes));
                }
                catch (Exception e)
                {
                    _log.WriteWarning($"Failed to write '{name}' to save '{slot}': {e.Message}");
                }
            }
        }

        private bool IsLayoutFile(string name)
        {
            if (name == _layout.Marker || name == _layout.StagedName(_layout.Marker))
            {
                return true;
            }

            foreach (var file in _layout.Files)
            {
                if (name == file || name == _layout.BackupName(file) || name == _layout.StagedName(file))
                {
                    return true;
                }
            }

            return false;
        }

        private void CheckNames(SlotFiles files)
        {
            foreach (var name in _layout.Files)
            {
                if (!files.Contains(name))
                {
                    throw new ArgumentException($"'{name}' is missing; a write needs every file of the layout.", nameof(files));
                }
            }

            foreach (var name in files.Names)
            {
                if (!_layout.Files.Contains(name))
                {
                    throw new ArgumentException($"'{name}' is not a file of the layout; pass it as an extra.", nameof(files));
                }
            }
        }

        private byte[][] Encode(SlotFiles files)
        {
            var content = new byte[_layout.Files.Count][];
            for (var i = 0; i < content.Length; i++)
            {
                var name = _layout.Files[i];
                content[i] = Encode(name, files.Bytes(name));
            }

            return content;
        }

        private byte[] Encode(string name, byte[] bytes)
        {
            return _layout.TryGetTransform(name, out var transform) ? transform.Encode(bytes) : bytes;
        }

        private byte[] Decode(string name, byte[] bytes)
        {
            return _layout.TryGetTransform(name, out var transform) ? transform.Decode(bytes) : bytes;
        }

        private SlotPaths PathsOf(string slot)
        {
            if (slot == null)
            {
                throw new ArgumentNullException(nameof(slot));
            }

            return new SlotPaths(slot, _layout);
        }

        // Flushed to the disk, not only to the OS: the file may replace the only good copy right after.
        private static void WriteDurable(string path, byte[] bytes)
        {
            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(flushToDisk: true);
            }
        }

        private static void DeleteFile(string path)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
