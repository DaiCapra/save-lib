using System.Collections.Concurrent;
using Newtonsoft.Json;

namespace Artmann.Saves.Tests;

public sealed class FakeState
{
    public string World = "";
}

// A game's metadata: its own fields beside the library's, flat.
public sealed class FakeMeta : SlotMetadata
{
    [JsonProperty("expeditionName")] public string? ExpeditionName;
    [JsonProperty("playtime")] public float Playtime;
}

// A world that is one string, saved as one file.
public sealed class FakeSource : ISaveSource<FakeState, FakeMeta>
{
    public const string File = "world.txt";

    private readonly HoldCounter? _hold;

    public FakeSource(HoldCounter? hold = null)
    {
        _hold = hold;
    }

    public string World { get; set; } = "empty";

    public Exception? CaptureError { get; set; }
    public Exception? DescribeError { get; set; }
    public Exception? DecodeError { get; set; }
    public bool DecodeToNull { get; set; }
    public bool RestoreResult { get; set; } = true;
    public Exception? RestoreError { get; set; }
    public Action? OnRestore { get; set; }

    public int Captures;
    public int Restores;
    public bool CapturedWhileHeld = true;
    public int DecodeThread;
    public int RestoreThread;
    public ConcurrentQueue<string> Calls { get; } = new();

    public SlotFiles Capture()
    {
        Calls.Enqueue("capture");
        Interlocked.Increment(ref Captures);
        if (_hold != null && !_hold.IsHeld)
        {
            CapturedWhileHeld = false;
        }

        if (CaptureError != null)
        {
            throw CaptureError;
        }

        return new SlotFiles().Add(File, World);
    }

    public FakeMeta Describe()
    {
        Calls.Enqueue("describe");
        if (DescribeError != null)
        {
            throw DescribeError;
        }

        return new FakeMeta { ExpeditionName = "fake", Playtime = 3661f, IsTest = false };
    }

    public FakeState Decode(SlotFiles files)
    {
        Calls.Enqueue("decode");
        DecodeThread = Environment.CurrentManagedThreadId;
        if (DecodeError != null)
        {
            throw DecodeError;
        }

        return DecodeToNull ? null! : new FakeState { World = files.Text(File) };
    }

    public bool Restore(FakeState state)
    {
        Calls.Enqueue("restore");
        RestoreThread = Environment.CurrentManagedThreadId;
        Restores++;
        OnRestore?.Invoke();
        if (RestoreError != null)
        {
            throw RestoreError;
        }

        if (RestoreResult)
        {
            World = state.World;
        }

        return RestoreResult;
    }
}

public sealed class FakeExtra : ISaveExtra
{
    private readonly Func<bool, Task<byte[]>?> _capture;

    public FakeExtra(string name, Func<bool, Task<byte[]>?> capture)
    {
        Name = name;
        _capture = capture;
    }

    public string Name { get; }

    public List<bool> Asked { get; } = new();

    public Task<byte[]> Capture(bool blocking)
    {
        Asked.Add(blocking);
        return _capture(blocking)!;
    }
}

// Counts HoldSimulation calls and releases.
public sealed class HoldCounter
{
    public int Held;
    public int Released;

    public bool IsHeld => Held > Released;

    public IDisposable Hold()
    {
        Held++;
        return new Release(this);
    }

    private sealed class Release : IDisposable
    {
        private HoldCounter? _counter;

        public Release(HoldCounter counter)
        {
            _counter = counter;
        }

        public void Dispose()
        {
            if (_counter != null)
            {
                _counter.Released++;
                _counter = null;
            }
        }
    }
}

// A game's main thread: posts run one at a time on the thread that called Run.
public sealed class PumpContext : SynchronizationContext
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _posts = new();

    public int ThreadId { get; private set; }

    public override void Post(SendOrPostCallback d, object? state)
    {
        try
        {
            _posts.Add((d, state));
        }
        catch (InvalidOperationException)
        {
            ThreadPool.QueueUserWorkItem(_ => d(state));
        }
    }

    public static T Run<T>(Func<PumpContext, Task<T>> body)
    {
        var previous = Current;
        var context = new PumpContext { ThreadId = Environment.CurrentManagedThreadId };
        SetSynchronizationContext(context);
        try
        {
            var task = body(context);
            task.ContinueWith(_ => context._posts.CompleteAdding(), TaskScheduler.Default);
            foreach (var (callback, state) in context._posts.GetConsumingEnumerable())
            {
                callback(state);
            }

            return task.GetAwaiter().GetResult();
        }
        finally
        {
            SetSynchronizationContext(previous);
        }
    }
}

// A SaveGames over memory, with a clock that moves a minute per save, a group and the test flag to change.
public sealed class Harness
{
    public static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(200);

    public Harness(Action<SaveOptions>? configure = null)
    {
        Source = new FakeSource(Hold);
        Root = Path.Combine(Path.GetTempPath(), $"artmann-saves-games-{Guid.NewGuid():N}");
        Options = new SaveOptions
        {
            Root = Root,
            Group = () => Group,
            Version = "1.2.3",
            Now = () => Clock = Clock.AddMinutes(1),
            IsTest = () => IsTest,
            HoldSimulation = Hold.Hold,
            Store = Store,
            ExtraTimeout = ShortTimeout,
            Log = new SaveLog
            {
                Warning = message => Warnings.Enqueue(message),
                Error = message => Errors.Enqueue(message),
            },
        };
        configure?.Invoke(Options);
        Games = new SaveGames<FakeState, FakeMeta>(Source, Options);
    }

    public string Root { get; }
    public InMemorySlotStore Store { get; } = new();
    public HoldCounter Hold { get; } = new();
    public FakeSource Source { get; }
    public SaveOptions Options { get; }
    public SaveGames<FakeState, FakeMeta> Games { get; }
    public string Group { get; set; } = "world";
    public bool IsTest { get; set; }
    public DateTime Clock { get; set; } = new(2026, 1, 1, 12, 0, 0);
    public ConcurrentQueue<string> Warnings { get; } = new();
    public ConcurrentQueue<string> Errors { get; } = new();

    public List<string> Names() => Games.List().Select(save => save.Name).ToList();
}

public static class TaskWaits
{
    // A wait that fails the test instead of hanging it.
    public static T Within<T>(this Task<T> task, int seconds = 10)
    {
        Assert.That(task.Wait(TimeSpan.FromSeconds(seconds)), Is.True, "timed out");
        return task.Result;
    }
}
