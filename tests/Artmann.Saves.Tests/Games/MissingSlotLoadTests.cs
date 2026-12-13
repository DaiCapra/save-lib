namespace Artmann.Saves.Tests;

// A load of a slot that doesn't exist, once pending writes have landed, fails at once: no worker, no hold, no phases.
public class MissingSlotLoadTests
{
    [Test]
    public void A_Missing_Slot_Fails_Without_Posting_To_The_Callers_Context()
    {
        var harness = new Harness();
        var context = new CountingContext();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        Task<bool> loading;
        try
        {
            loading = harness.Games.Load("missing");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        // The context never runs posts, so a hop would leave the task unfinished.
        Assert.That(loading.IsCompleted, Is.True);
        Assert.That(loading.Result, Is.False);
        Assert.That(context.Posts, Is.Zero);
    }

    [Test]
    public void A_Missing_Slot_Fails_On_A_Pump_Without_A_Hop()
    {
        var harness = new Harness();

        var (loaded, completedAtOnce) = PumpContext.Run(async _ =>
        {
            var loading = harness.Games.Load("missing");
            var done = loading.IsCompleted;
            return (await loading, done);
        });

        Assert.That(loaded, Is.False);
        Assert.That(completedAtOnce, Is.True);
    }

    [Test]
    public void A_Missing_Slot_Neither_Holds_Nor_Reports_Phases()
    {
        var harness = new Harness();
        harness.Source.World = "live";
        var phases = new List<LoadPhase>();

        var loaded = harness.Games.LoadFromPath(harness.Games.SlotPath("missing"), phase =>
        {
            phases.Add(phase);
            return Task.CompletedTask;
        }).Within();

        Assert.That(loaded, Is.False);
        Assert.That(phases, Is.Empty);
        Assert.That(harness.Hold.Held, Is.Zero);
        Assert.That(harness.Source.Calls, Is.Empty);
        Assert.That(harness.Source.World, Is.EqualTo("live"));
    }

    [Test]
    public void A_Missing_Slot_Raises_Loaded_With_False()
    {
        var harness = new Harness();
        var reports = new List<LoadReport>();
        harness.Games.Loaded += reports.Add;

        harness.Games.Load("missing").Within();

        Assert.That(reports.Select(report => (Path.GetFileName(report.Slot), report.Success)),
            Is.EqualTo(new[] { ("missing", false) }));
        Assert.That(harness.Games.IsLoading, Is.False);
    }

    [Test]
    public void A_Load_Waits_For_The_Pending_Write_That_Creates_The_Slot()
    {
        var readback = new TaskCompletionSource<byte[]>();
        var harness = new Harness(options =>
        {
            options.ExtraTimeout = TimeSpan.FromSeconds(10);
            options.Extras.Add(new FakeExtra("screenshot.png", _ => readback.Task));
        });
        harness.Source.World = "saved";

        var pending = harness.Games.SaveAsync("slot");
        harness.Source.World = "changed";
        var loading = harness.Games.Load("slot");
        Thread.Sleep(20);
        Assert.That(harness.Store.Exists(harness.Games.SlotPath("slot")), Is.False);
        Assert.That(loading.IsCompleted, Is.False);
        readback.SetResult(new byte[] { 1 });

        Assert.That(loading.Within(), Is.True);
        Assert.That(pending.Result, Is.True);
        Assert.That(harness.Source.World, Is.EqualTo("saved"));
    }

    [Test]
    public void A_Missing_Slot_Is_Loading_While_It_Waits_For_A_Write()
    {
        var readback = new TaskCompletionSource<byte[]>();
        var harness = new Harness(options =>
        {
            options.ExtraTimeout = TimeSpan.FromSeconds(10);
            options.Extras.Add(new FakeExtra("screenshot.png", _ => readback.Task));
        });
        var reports = new List<LoadReport>();
        harness.Games.Loaded += report =>
        {
            lock (reports)
            {
                reports.Add(report);
            }
        };

        harness.Games.SaveAsync("other");
        var loading = harness.Games.Load("missing");
        Assert.That(harness.Games.IsLoading, Is.True);
        readback.SetResult(null!);

        Assert.That(loading.Within(), Is.False);
        Assert.That(harness.Games.IsLoading, Is.False);
        Assert.That(harness.Hold.Held, Is.EqualTo(1));
        Assert.That(reports.Select(report => report.Success), Is.EqualTo(new[] { false }));
    }

    [Test]
    public void A_Throwing_Exists_Lets_The_Read_Decide()
    {
        var harness = new Harness();
        harness.Source.World = "saved";
        harness.Games.Save("slot");
        harness.Source.World = "live";
        harness.Store.ExistsError = new IOException("disk gone");

        Assert.That(harness.Games.Load("missing").Within(), Is.False);
        Assert.That(harness.Source.World, Is.EqualTo("live"));

        Assert.That(harness.Games.Load("slot").Within(), Is.True);
        Assert.That(harness.Source.World, Is.EqualTo("saved"));
        Assert.That(harness.Warnings, Is.Not.Empty);
    }

    // Counts posts and never runs them.
    private sealed class CountingContext : SynchronizationContext
    {
        public int Posts;

        public override void Post(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref Posts);
        }
    }
}
