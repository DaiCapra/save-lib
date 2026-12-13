namespace Artmann.Saves.Tests;

// Slots in memory, named by path like SlotStore's folders. Thread-safe; records every write in order.
public sealed class InMemorySlotStore : ISlotStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Dictionary<string, byte[]>> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, byte[]>> _extras = new(StringComparer.Ordinal);
    private readonly List<(string Slot, Dictionary<string, byte[]> Files)> _writes = new();

    // Runs on the writing thread before each write: a test blocks it, or throws from it.
    public Action<string>? BeforeWrite { get; set; }

    // True fails the write to that slot, leaving it as it was.
    public Func<string, bool>? FailWrite { get; set; }

    // Thrown from Exists, as a broken store would.
    public Exception? ExistsError { get; set; }

    public List<(string Slot, Dictionary<string, byte[]> Files)> Writes
    {
        get
        {
            lock (_gate)
            {
                return _writes.ToList();
            }
        }
    }

    public bool Write(string slot, SlotFiles files, SlotFiles extras)
    {
        BeforeWrite?.Invoke(slot);
        lock (_gate)
        {
            if (FailWrite?.Invoke(slot) == true)
            {
                return false;
            }

            var copy = Copy(files);
            _files[slot] = copy;
            _extras[slot] = extras == null ? new Dictionary<string, byte[]>() : Copy(extras);
            _writes.Add((slot, copy));
            return true;
        }
    }

    public T Read<T>(string slot, Func<SlotFiles, T> decode) where T : class
    {
        SlotFiles files;
        lock (_gate)
        {
            if (!_files.TryGetValue(slot, out var stored))
            {
                return null!;
            }

            files = new SlotFiles();
            foreach (var (name, bytes) in stored)
            {
                files.Add(name, bytes);
            }
        }

        // A decode that throws means broken files; there is no previous generation here.
        try
        {
            return decode(files);
        }
        catch (Exception)
        {
            return null!;
        }
    }

    public byte[] ReadExtra(string slot, string name)
    {
        lock (_gate)
        {
            return _extras.TryGetValue(slot, out var extras) && extras.TryGetValue(name, out var bytes) ? bytes : null!;
        }
    }

    public bool Exists(string slot)
    {
        if (ExistsError != null)
        {
            throw ExistsError;
        }

        lock (_gate)
        {
            return _files.ContainsKey(slot);
        }
    }

    public bool Delete(string slot)
    {
        lock (_gate)
        {
            _files.Remove(slot);
            _extras.Remove(slot);
            return true;
        }
    }

    public IEnumerable<string> Slots(string parent)
    {
        lock (_gate)
        {
            return _files.Keys.Where(slot => Same(Path.GetDirectoryName(slot), parent)).OrderBy(slot => slot, StringComparer.Ordinal).ToList();
        }
    }

    public IEnumerable<string> Groups(string parent)
    {
        lock (_gate)
        {
            return _files.Keys
                .Select(slot => Path.GetDirectoryName(slot)!)
                .Where(group => Same(Path.GetDirectoryName(group), parent))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(group => group, StringComparer.Ordinal)
                .ToList();
        }
    }

    // A file as text, or null.
    public string? Text(string slot, string file)
    {
        lock (_gate)
        {
            return _files.TryGetValue(slot, out var files) && files.TryGetValue(file, out var bytes)
                ? System.Text.Encoding.UTF8.GetString(bytes)
                : null;
        }
    }

    // Replaces one file of a slot, as a crash or a hand edit would.
    public void Put(string slot, string file, byte[] bytes)
    {
        lock (_gate)
        {
            if (!_files.TryGetValue(slot, out var files))
            {
                _files[slot] = files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                _extras[slot] = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            }

            files[file] = bytes;
        }
    }

    public void PutExtra(string slot, string name, byte[] bytes)
    {
        lock (_gate)
        {
            if (!_extras.TryGetValue(slot, out var extras))
            {
                _extras[slot] = extras = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            }

            extras[name] = bytes;
        }
    }

    private static Dictionary<string, byte[]> Copy(SlotFiles files)
    {
        var copy = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var name in files.Names)
        {
            copy[name] = files.Bytes(name);
        }

        return copy;
    }

    private static bool Same(string? a, string? b)
    {
        return a != null && b != null
            && string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.Ordinal);
    }
}
