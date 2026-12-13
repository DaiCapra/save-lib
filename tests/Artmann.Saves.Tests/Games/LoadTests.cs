namespace Artmann.Saves.Tests;

// A load waits for pending writes, reads and decodes off the main thread, and restores on the caller's context.
// False leaves the world untouched; only a throwing Restore throws.
public class LoadTests
{
    [Test]
    public void Load_Restores_The_Saved_State()
    {
        var harness = new Harness();
        harness.Source.World = "saved";
        harness.Games.Save("slot");
        harness.Source.World = "changed";

        Assert.That(harness.Games.Load("slot").Within(), Is.True);

        Assert.That(harness.Source.World, Is.EqualTo("saved"));
    }

    [Test]
    public void Load_Waits_For_A_Pending_Write()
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
        Assert.That(loading.IsCompleted, Is.False);
        readback.SetResult(new byte[] { 1 });

        Assert.That(loading.Within(), Is.True);
        Assert.That(pending.Result, Is.True);
        Assert.That(harness.Source.World, Is.EqualTo("saved"));
    }

    [Test]
    public void Load_Restores_On_The_Callers_Context_And_Decodes_Off_It()
    {
        var readback = new TaskCompletionSource<byte[]>();
        var harness = new Harness(options =>
        {
            options.ExtraTimeout = TimeSpan.FromSeconds(10);
            options.Extras.Add(new FakeExtra("screenshot.png", _ => readback.Task));
        });

        var mainThread = 0;
        var loaded = PumpContext.Run(async context =>
        {
            mainThread = context.ThreadId;
            var pending = harness.Games.SaveAsync("slot");
            _ = Task.Run(async () =>
            {
                await Task.Delay(20);
                readback.SetResult(new byte[] { 1 });
            });
            var success = await harness.Games.Load("slot");
            Assert.That(pending.IsCompleted, Is.True);
            return success;
        });

        Assert.That(loaded, Is.True);
        Assert.That(harness.Source.RestoreThread, Is.EqualTo(mainThread));
        Assert.That(harness.Source.DecodeThread, Is.Not.EqualTo(mainThread));
    }

    [Test]
    public void Load_Of_A_Missing_Slot_Returns_False()
    {
        var harness = new Harness();
        harness.Source.World = "live";

        Assert.That(harness.Games.Load("missing").Within(), Is.False);
        Assert.That(harness.Games.LoadFromPath(Path.Combine(harness.Root, "elsewhere")).Within(), Is.False);

        Assert.That(harness.Source.Restores, Is.Zero);
        Assert.That(harness.Source.World, Is.EqualTo("live"));
    }

    [Test]
    public void Load_Of_A_Broken_Slot_Returns_False()
    {
        var harness = new Harness();
        harness.Games.Save("slot");
        harness.Source.World = "live";
        harness.Source.DecodeError = new FormatException("truncated");

        Assert.That(harness.Games.Load("slot").Within(), Is.False);

        Assert.That(harness.Source.Restores, Is.Zero);
        Assert.That(harness.Source.World, Is.EqualTo("live"));
    }

    [Test]
    public void Load_Of_A_Slot_That_Decodes_To_Null_Returns_False()
    {
        var harness = new Harness();
        harness.Games.Save("slot");
        harness.Source.DecodeToNull = true;

        Assert.That(harness.Games.Load("slot").Within(), Is.False);
        Assert.That(harness.Source.Restores, Is.Zero);
    }

    [Test]
    public void A_Refused_Restore_Returns_False()
    {
        var harness = new Harness();
        harness.Source.World = "saved";
        harness.Games.Save("slot");
        harness.Source.World = "live";
        harness.Source.RestoreResult = false;

        Assert.That(harness.Games.Load("slot").Within(), Is.False);
        Assert.That(harness.Source.World, Is.EqualTo("live"));
    }

    [Test]
    public void A_Throwing_Restore_Throws_And_Still_Cleans_Up()
    {
        var harness = new Harness();
        harness.Games.Save("slot");
        harness.Source.RestoreError = new InvalidOperationException("world gone");
        var reports = new List<LoadReport>();
        harness.Games.Loaded += reports.Add;
        var held = harness.Hold.Held;

        Assert.ThrowsAsync<InvalidOperationException>(() => harness.Games.Load("slot"));

        Assert.That(harness.Games.IsLoading, Is.False);
        Assert.That(harness.Hold.Held, Is.EqualTo(held + 1));
        Assert.That(harness.Hold.IsHeld, Is.False);
        Assert.That(reports.Select(report => report.Success), Is.EqualTo(new[] { false }));
    }

    [Test]
    public void IsLoading_Is_True_For_The_Whole_Load()
    {
        var readback = new TaskCompletionSource<byte[]>();
        var harness = new Harness(options =>
        {
            options.ExtraTimeout = TimeSpan.FromSeconds(10);
            options.Extras.Add(new FakeExtra("screenshot.png", _ => readback.Task));
        });
        var seen = new List<bool>();
        harness.Source.OnRestore = () => seen.Add(harness.Games.IsLoading);
        harness.Games.SaveAsync("slot");

        var loading = harness.Games.LoadFromPath(harness.Games.SlotPath("slot"), _ =>
        {
            seen.Add(harness.Games.IsLoading);
            return Task.CompletedTask;
        });
        seen.Add(harness.Games.IsLoading);
        readback.SetResult(null!);

        Assert.That(loading.Within(), Is.True);
        Assert.That(seen, Is.EqualTo(new[] { true, true, true, true }));
        Assert.That(harness.Games.IsLoading, Is.False);
    }

    [Test]
    public void OnPhase_Is_Awaited_Before_Each_Phase()
    {
        var harness = new Harness();
        harness.Games.Save("slot");
        var order = new List<string>();
        harness.Source.OnRestore = () => order.Add("restore");

        var loaded = harness.Games.LoadFromPath(harness.Games.SlotPath("slot"), async phase =>
        {
            await Task.Delay(10);
            lock (order)
            {
                order.Add(phase.ToString());
            }
        }).Within();

        Assert.That(loaded, Is.True);
        Assert.That(order, Is.EqualTo(new[] { "Reading", "Restoring", "restore" }));
    }

    [Test]
    public void A_Broken_Slot_Reports_Only_The_Reading_Phase()
    {
        var harness = new Harness();
        harness.Games.Save("slot");
        harness.Source.DecodeError = new FormatException("truncated");
        var phases = new List<LoadPhase>();

        harness.Games.LoadFromPath(harness.Games.SlotPath("slot"), phase =>
        {
            phases.Add(phase);
            return Task.CompletedTask;
        }).Within();

        Assert.That(phases, Is.EqualTo(new[] { LoadPhase.Reading }));
    }

    [Test]
    public void The_Simulation_Is_Held_For_The_Whole_Load()
    {
        var harness = new Harness();
        harness.Games.Save("slot");
        var held = new List<bool>();
        harness.Source.OnRestore = () => held.Add(harness.Hold.IsHeld);

        harness.Games.LoadFromPath(harness.Games.SlotPath("slot"), _ =>
        {
            held.Add(harness.Hold.IsHeld);
            return Task.CompletedTask;
        }).Within();

        Assert.That(held, Is.EqualTo(new[] { true, true, true }));
        Assert.That(harness.Hold.IsHeld, Is.False);
    }

    // One hold for the save, one for the load. A missing slot fails before the hold.
    [TestCase("missing", 1)]
    [TestCase("broken", 2)]
    [TestCase("refused", 2)]
    public void The_Hold_Is_Released_When_A_Load_Fails(string failure, int holds)
    {
        var harness = new Harness();
        harness.Games.Save("slot");
        harness.Source.DecodeError = failure == "broken" ? new FormatException("truncated") : null;
        harness.Source.RestoreResult = failure != "refused";

        Assert.That(harness.Games.Load(failure == "missing" ? "missing" : "slot").Within(), Is.False);

        Assert.That(harness.Hold.IsHeld, Is.False);
        Assert.That(harness.Hold.Held, Is.EqualTo(holds));
    }

    [Test]
    public void Loaded_Reports_Slot_And_Success()
    {
        var harness = new Harness();
        harness.Games.Save("slot");
        var reports = new List<LoadReport>();
        harness.Games.Loaded += reports.Add;

        harness.Games.Load("slot").Within();
        harness.Games.Load("missing").Within();

        Assert.That(reports.Select(report => (Path.GetFileName(report.Slot), report.Success)),
            Is.EqualTo(new[] { ("slot", true), ("missing", false) }));
    }
}
