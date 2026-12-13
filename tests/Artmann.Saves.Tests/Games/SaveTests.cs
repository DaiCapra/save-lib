using System.Text;
using Newtonsoft.Json.Linq;

namespace Artmann.Saves.Tests;

// A save captures on the caller's thread with the simulation held, then writes on a worker, in save order.
public class SaveTests
{
    [Test]
    public void SaveAsync_Writes_The_Slot_And_Clears_IsSaving()
    {
        var harness = new Harness();
        harness.Source.World = "forest";

        Assert.That(harness.Games.SaveAsync("slot").Within(), Is.True);

        Assert.That(harness.Games.IsSaving, Is.False);
        Assert.That(harness.Names(), Is.EqualTo(new[] { "slot" }));
        Assert.That(harness.Store.Text(harness.Games.SlotPath("slot"), FakeSource.File), Is.EqualTo("forest"));
    }

    [Test]
    public void Save_Blocks_Until_Written()
    {
        var harness = new Harness();
        harness.Store.BeforeWrite = _ => Thread.Sleep(50);

        Assert.That(harness.Games.Save("slot"), Is.True);

        Assert.That(harness.Games.IsSaving, Is.False);
        Assert.That(harness.Store.Writes, Has.Count.EqualTo(1));
    }

    [Test]
    public void SaveAsync_Captures_Before_It_Returns()
    {
        var harness = new Harness();
        var gate = new ManualResetEventSlim();
        harness.Store.BeforeWrite = _ => gate.Wait(TimeSpan.FromSeconds(10));

        var pending = harness.Games.SaveAsync("slot");
        harness.Source.World = "changed after the capture";

        Assert.That(harness.Source.Captures, Is.EqualTo(1));
        Assert.That(harness.Hold.IsHeld, Is.False);
        Assert.That(pending.IsCompleted, Is.False);
        gate.Set();
        Assert.That(pending.Within(), Is.True);
        Assert.That(harness.Store.Text(harness.Games.SlotPath("slot"), FakeSource.File), Is.EqualTo("empty"));
    }

    [Test]
    public void Back_To_Back_Saves_Into_One_Slot_Land_In_Order()
    {
        var late = new TaskCompletionSource<byte[]>();
        var calls = 0;
        var extra = new FakeExtra("screenshot.png", _ => ++calls == 1 ? late.Task : Task.FromResult(new byte[] { 2 }));
        var harness = new Harness(options => options.Extras.Add(extra));

        harness.Source.World = "first";
        var first = harness.Games.SaveAsync("slot");
        harness.Source.World = "second";
        var second = harness.Games.SaveAsync("slot");
        late.SetResult(new byte[] { 1 });

        Assert.That(first.Within(), Is.True);
        Assert.That(second.Within(), Is.True);
        Assert.That(harness.Store.Writes.Select(write => Encoding.UTF8.GetString(write.Files[FakeSource.File])),
            Is.EqualTo(new[] { "first", "second" }));
        Assert.That(harness.Store.Text(harness.Games.SlotPath("slot"), FakeSource.File), Is.EqualTo("second"));
        Assert.That(harness.Games.List(), Has.Count.EqualTo(1));
    }

    [Test]
    public void Save_During_A_Write_Queues_Behind_It()
    {
        var harness = new Harness();
        var writing = new ManualResetEventSlim();
        var gate = new ManualResetEventSlim();
        harness.Store.BeforeWrite = slot =>
        {
            if (slot.EndsWith("a", StringComparison.Ordinal))
            {
                writing.Set();
                gate.Wait(TimeSpan.FromSeconds(10));
            }
        };

        var first = harness.Games.SaveAsync("a");
        Assert.That(writing.Wait(TimeSpan.FromSeconds(10)), Is.True);
        var second = harness.Games.SaveAsync("b");
        Thread.Sleep(50);
        Assert.That(second.IsCompleted, Is.False);
        Assert.That(harness.Source.Captures, Is.EqualTo(2), "the second capture does not wait for the first write");

        gate.Set();
        Assert.That(first.Within() && second.Within(), Is.True);
        Assert.That(harness.Store.Writes.Select(write => Path.GetFileName(write.Slot)), Is.EqualTo(new[] { "a", "b" }));
    }

    [Test]
    public void A_Failed_Write_Does_Not_Poison_Later_Saves()
    {
        var harness = new Harness();
        harness.Store.FailWrite = slot => slot.EndsWith("blocked", StringComparison.Ordinal);

        var failed = harness.Games.SaveAsync("blocked");
        var next = harness.Games.SaveAsync("next");

        Assert.That(failed.Within(), Is.False);
        Assert.That(next.Within(), Is.True);
        Assert.That(harness.Games.Load("next").Within(), Is.True);
        Assert.That(harness.Games.Queue.Failed, Is.EqualTo(1));
        Assert.That(harness.Games.Queue.Succeeded, Is.EqualTo(1));
    }

    [Test]
    public void A_Throwing_Store_Fails_Only_That_Save()
    {
        var harness = new Harness();
        var calls = 0;
        harness.Store.BeforeWrite = _ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                throw new IOException("disk full");
            }
        };

        Assert.That(harness.Games.Save("first"), Is.False);
        Assert.That(harness.Games.Save("second"), Is.True);
        Assert.That(harness.Errors, Is.Not.Empty);
    }

    [Test]
    public void A_Failed_Capture_Returns_False_And_Does_Not_Throw()
    {
        var harness = new Harness();
        harness.Source.CaptureError = new InvalidOperationException("boom");

        var pending = harness.Games.SaveAsync("slot");

        Assert.That(pending.IsCompleted, Is.True);
        Assert.That(pending.Result, Is.False);
        Assert.That(harness.Games.Save("slot"), Is.False);
        Assert.That(harness.Store.Writes, Is.Empty);
        Assert.That(harness.Games.Queue.Failed, Is.EqualTo(2));
        Assert.That(harness.Games.IsSaving, Is.False);
    }

    [Test]
    public void A_Failed_Describe_Returns_False()
    {
        var harness = new Harness();
        harness.Source.DescribeError = new InvalidOperationException("boom");

        Assert.That(harness.Games.SaveAsync("slot").Within(), Is.False);
        Assert.That(harness.Store.Writes, Is.Empty);
    }

    [Test]
    public void The_Library_Fills_The_Metadata()
    {
        var harness = new Harness();

        harness.Games.Save("slot");

        var metadata = harness.Games.List().Single().Metadata;
        Assert.That(metadata.SavedAt, Is.EqualTo(new DateTime(2026, 1, 1, 12, 1, 0).ToString("o")));
        Assert.That(metadata.Version, Is.EqualTo("1.2.3"));
        Assert.That(metadata.IsTest, Is.False);
        Assert.That(metadata.ExpeditionName, Is.EqualTo("fake"));
        Assert.That(metadata.Playtime, Is.EqualTo(3661f));
    }

    [Test]
    public void Saves_Made_In_Tests_Are_Marked()
    {
        var harness = new Harness { IsTest = true };

        harness.Games.Save("slot");

        Assert.That(harness.Games.List().Single().Metadata.IsTest, Is.True);
    }

    [Test]
    public void Metadata_Json_Is_Flat_And_Lowercase()
    {
        var harness = new Harness();

        harness.Games.Save("slot");

        var bytes = harness.Games.ReadExtra(harness.Games.SlotPath("slot"), "metadata.json");
        var json = JObject.Parse(Encoding.UTF8.GetString(bytes));
        Assert.That(json.Properties().Select(property => property.Name),
            Is.EquivalentTo(new[] { "savedAt", "version", "isTest", "expeditionName", "playtime" }));
    }

    [Test]
    public void A_Late_Extra_Is_Written_When_It_Arrives()
    {
        var readback = new TaskCompletionSource<byte[]>();
        var harness = new Harness(options =>
        {
            options.ExtraTimeout = TimeSpan.FromSeconds(10);
            options.Extras.Add(new FakeExtra("screenshot.png", _ => readback.Task));
        });
        var png = new byte[] { 1, 2, 3, 4 };

        var pending = harness.Games.SaveAsync("slot");
        Thread.Sleep(20);
        Assert.That(pending.IsCompleted, Is.False);
        readback.SetResult(png);

        Assert.That(pending.Within(), Is.True);
        Assert.That(harness.Games.ReadExtra(harness.Games.SlotPath("slot"), "screenshot.png"), Is.EqualTo(png));
    }

    [Test]
    public void An_Extra_That_Never_Finishes_Does_Not_Hold_Up_The_Save()
    {
        var harness = new Harness(options =>
            options.Extras.Add(new FakeExtra("screenshot.png", _ => new TaskCompletionSource<byte[]>().Task)));

        Assert.That(harness.Games.SaveAsync("async").Within(), Is.True);
        Assert.That(harness.Games.Save("blocking"), Is.True);

        Assert.That(harness.Games.ReadExtra(harness.Games.SlotPath("async"), "screenshot.png"), Is.Null);
        Assert.That(harness.Names(), Is.EquivalentTo(new[] { "async", "blocking" }));
        Assert.That(harness.Warnings, Has.Some.Contains("timed out"));
    }

    [Test]
    public void Failed_Extras_Are_Left_Out()
    {
        var harness = new Harness(options =>
        {
            options.Extras.Add(new FakeExtra("faulted.png", _ => Task.FromException<byte[]>(new IOException("gpu lost"))));
            options.Extras.Add(new FakeExtra("throws.png", _ => throw new InvalidOperationException("no device")));
            options.Extras.Add(new FakeExtra("none.png", _ => null));
            options.Extras.Add(new FakeExtra("empty.png", _ => Task.FromResult<byte[]>(null!)));
            options.Extras.Add(new FakeExtra("good.png", _ => Task.FromResult(new byte[] { 7 })));
        });

        Assert.That(harness.Games.SaveAsync("slot").Within(), Is.True);

        var slot = harness.Games.SlotPath("slot");
        Assert.That(harness.Games.ReadExtra(slot, "faulted.png"), Is.Null);
        Assert.That(harness.Games.ReadExtra(slot, "throws.png"), Is.Null);
        Assert.That(harness.Games.ReadExtra(slot, "none.png"), Is.Null);
        Assert.That(harness.Games.ReadExtra(slot, "empty.png"), Is.Null);
        Assert.That(harness.Games.ReadExtra(slot, "good.png"), Is.EqualTo(new byte[] { 7 }));
    }

    // A blocking save holds the main thread, where a readback finishes: it must ask for a finished extra.
    [Test]
    public void A_Blocking_Save_Asks_For_Finished_Extras()
    {
        var extra = new FakeExtra("screenshot.png", _ => Task.FromResult(new byte[] { 1 }));
        var harness = new Harness(options => options.Extras.Add(extra));

        harness.Games.Save("blocking");
        harness.Games.SaveAsync("async").Within();

        Assert.That(extra.Asked, Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public void Extras_Start_While_Held_Before_The_Capture()
    {
        Harness harness = null!;
        var seen = new List<(bool Held, int Captures)>();
        harness = new Harness(options => options.Extras.Add(new FakeExtra("screenshot.png", _ =>
        {
            seen.Add((harness.Hold.IsHeld, harness.Source.Captures));
            return Task.FromResult(new byte[] { 1 });
        })));

        harness.Games.Save("slot");

        Assert.That(seen, Is.EqualTo(new[] { (true, 0) }));
    }

    [Test]
    public void The_Capture_Runs_While_The_Simulation_Is_Held()
    {
        var harness = new Harness();

        harness.Games.SaveAsync("slot").Within();

        Assert.That(harness.Source.CapturedWhileHeld, Is.True);
        Assert.That(harness.Source.Calls, Is.EqualTo(new[] { "capture", "describe" }));
    }

    [TestCase(null)]
    [TestCase("capture")]
    [TestCase("describe")]
    public void The_Hold_Is_Released_After_A_Save(string? failure)
    {
        var harness = new Harness();
        if (failure == "capture")
        {
            harness.Source.CaptureError = new InvalidOperationException("boom");
        }
        else if (failure == "describe")
        {
            harness.Source.DescribeError = new InvalidOperationException("boom");
        }

        var success = harness.Games.SaveAsync("slot").Within();

        Assert.That(success, Is.EqualTo(failure == null));
        Assert.That(harness.Hold.Held, Is.EqualTo(1));
        Assert.That(harness.Hold.Released, Is.EqualTo(1));
    }

    [Test]
    public void The_Hold_Is_Released_Before_The_Write()
    {
        var harness = new Harness();
        var heldDuringWrite = true;
        harness.Store.BeforeWrite = _ => heldDuringWrite = harness.Hold.IsHeld;

        harness.Games.Save("slot");

        Assert.That(heldDuringWrite, Is.False);
    }

    [Test]
    public void A_Throwing_Hold_Fails_The_Save()
    {
        var harness = new Harness(options => options.HoldSimulation = () => throw new InvalidOperationException("no clock"));

        Assert.That(harness.Games.SaveAsync("slot").Within(), Is.False);
        Assert.That(harness.Source.Captures, Is.Zero);
    }

    [Test]
    public void Saved_Reports_Slot_Name_Timings_And_Sizes()
    {
        var harness = new Harness(options =>
            options.Extras.Add(new FakeExtra("screenshot.png", _ => Task.FromResult(new byte[] { 1, 2, 3 }))));
        harness.Source.World = "åäö";
        var reports = new List<SaveReport>();
        harness.Games.Saved += reports.Add;

        harness.Games.SaveAsync("slot").Within();

        var report = reports.Single();
        Assert.That(report.Slot, Is.EqualTo(harness.Games.SlotPath("slot")));
        Assert.That(report.Name, Is.EqualTo("slot"));
        Assert.That(report.Success, Is.True);
        Assert.That(report.Capture, Is.GreaterThanOrEqualTo(TimeSpan.Zero));
        Assert.That(report.Write, Is.GreaterThanOrEqualTo(TimeSpan.Zero));
        Assert.That(report.Bytes[FakeSource.File], Is.EqualTo(6));
        Assert.That(report.Bytes["screenshot.png"], Is.EqualTo(3));
        Assert.That(report.Bytes["metadata.json"], Is.GreaterThan(0));
    }

    [Test]
    public void Saved_Reports_Failures()
    {
        var harness = new Harness();
        var reports = new List<SaveReport>();
        harness.Games.Saved += reports.Add;
        harness.Store.FailWrite = _ => true;

        harness.Games.Save("write");
        harness.Source.CaptureError = new InvalidOperationException("boom");
        harness.Games.Save("capture");

        Assert.That(reports.Select(report => (report.Name, report.Success)), Is.EqualTo(new[] { ("write", false), ("capture", false) }));
        Assert.That(reports[1].Bytes, Is.Empty);
    }

    // An extra with no name throws when its file is added, before the store is asked.
    [Test]
    public void A_Write_That_Throws_Before_The_Store_Is_Reported_Once()
    {
        var harness = new Harness(options =>
            options.Extras.Add(new FakeExtra(null!, _ => Task.FromResult(new byte[] { 1 }))));
        var reports = new List<SaveReport>();
        harness.Games.Saved += reports.Add;

        var write = harness.Games.SaveAsync("slot");

        Assert.That(write.Within(), Is.False);
        Assert.That(write.IsFaulted, Is.False);
        Assert.That(harness.Store.Writes, Is.Empty);
        Assert.That(reports.Select(report => (report.Name, report.Success)), Is.EqualTo(new[] { ("slot", false) }));
        Assert.That(harness.Games.Queue.Failed, Is.EqualTo(1));
        Assert.That(harness.Games.SaveAsync("next").Within(), Is.False);
    }

    // The store wrote, then the write's log line threw.
    [Test]
    public void A_Write_That_Throws_After_The_Store_Is_Reported_Once()
    {
        var harness = new Harness(options => options.Log.Info = message =>
        {
            if (message.Contains(" write: "))
            {
                throw new InvalidOperationException("log broke");
            }
        });
        var reports = new List<SaveReport>();
        harness.Games.Saved += reports.Add;

        Assert.That(harness.Games.SaveAsync("slot").Within(), Is.False);

        Assert.That(harness.Store.Writes, Has.Count.EqualTo(1));
        Assert.That(reports.Select(report => (report.Name, report.Success)), Is.EqualTo(new[] { ("slot", false) }));
        Assert.That(harness.Games.Queue.Failed, Is.EqualTo(1));
        Assert.That(harness.Games.Queue.Succeeded, Is.Zero);
    }

    [Test]
    public void OnSaved_Gets_The_Report_Before_Saving_Ends()
    {
        var harness = new Harness();
        var order = new List<string>();
        var savingWhenTold = false;
        harness.Games.Saved += _ => order.Add("saved");

        var write = harness.Games.SaveAsync("slot", report =>
        {
            savingWhenTold = harness.Games.IsSaving;
            order.Add("onSaved " + report.Success);
        });

        Assert.That(write.Within(), Is.True);
        Assert.That(savingWhenTold, Is.True);
        Assert.That(order, Is.EqualTo(new[] { "onSaved True", "saved" }));
    }

    [Test]
    public void OnSaved_Hears_Of_A_Failed_Capture_Before_SaveAsync_Returns()
    {
        var harness = new Harness();
        harness.Source.CaptureError = new InvalidOperationException("boom");
        var reports = new List<SaveReport>();

        var write = harness.Games.SaveAsync("slot", reports.Add);

        Assert.That(reports.Select(report => (report.Name, report.Success)), Is.EqualTo(new[] { ("slot", false) }));
        Assert.That(write.Within(), Is.False);
    }

    [Test]
    public void A_Throwing_OnSaved_Still_Raises_Saved()
    {
        var harness = new Harness();
        var reports = new List<SaveReport>();
        harness.Games.Saved += reports.Add;

        var write = harness.Games.SaveAsync("slot", _ => throw new InvalidOperationException("handler"));

        Assert.That(write.Within(), Is.True);
        Assert.That(reports, Has.Count.EqualTo(1));
    }

    [Test]
    public void SavingChanged_Goes_True_Before_The_Capture()
    {
        var harness = new Harness();
        var capturesWhenRaised = new List<int>();
        harness.Games.SavingChanged += saving =>
        {
            if (saving)
            {
                capturesWhenRaised.Add(harness.Source.Captures);
            }
        };

        harness.Games.SaveAsync("slot").Within();

        Assert.That(capturesWhenRaised, Is.EqualTo(new[] { 0 }));
    }

    [Test]
    public void SavingChanged_Edges_Of_A_Background_Save_Wait_For_Update()
    {
        var harness = new Harness();
        var raised = new List<bool>();
        harness.Games.SavingChanged += raised.Add;

        harness.Games.SaveAsync("a").Within();
        Assert.That(raised, Is.EqualTo(new[] { true }));

        harness.Games.Update();
        Assert.That(raised, Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public void SavingChanged_Edges_Of_A_Blocking_Or_Failed_Save_Come_At_Once()
    {
        var harness = new Harness();
        var raised = new List<bool>();
        harness.Games.SavingChanged += raised.Add;

        harness.Games.Save("a");
        harness.Source.CaptureError = new InvalidOperationException("boom");
        harness.Games.SaveAsync("b");

        Assert.That(raised, Is.EqualTo(new[] { true, false, true, false }));
    }

    [Test]
    public void SavingChanged_Is_Never_Raised_From_A_Worker()
    {
        var readback = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var harness = new Harness(options =>
            options.Extras.Add(new FakeExtra("screenshot.png", _ => readback.Task)));
        var threads = new List<int>();
        harness.Games.SavingChanged += _ => threads.Add(Environment.CurrentManagedThreadId);

        var first = harness.Games.SaveAsync("a");
        var second = harness.Games.SaveAsync("b");
        Task.Run(() => readback.SetResult(new byte[] { 1 }));
        first.Within();
        second.Within();
        Thread.Sleep(20);
        harness.Games.Update();
        harness.Games.Save("c");

        Assert.That(threads, Has.Count.EqualTo(4));
        Assert.That(threads, Is.All.EqualTo(Environment.CurrentManagedThreadId));
    }

    [Test]
    public void WaitForPendingSave_Blocks_Until_The_Write_Lands()
    {
        var harness = new Harness();
        harness.Store.BeforeWrite = _ => Thread.Sleep(50);

        harness.Games.SaveAsync("slot");
        harness.Games.WaitForPendingSave();

        Assert.That(harness.Games.IsSaving, Is.False);
        Assert.That(harness.Names(), Is.EqualTo(new[] { "slot" }));
    }

    [Test]
    public void Delete_Waits_For_The_Queued_Write_Including_Extras()
    {
        var readback = new TaskCompletionSource<byte[]>();
        var harness = new Harness(options =>
        {
            options.ExtraTimeout = TimeSpan.FromSeconds(10);
            options.Extras.Add(new FakeExtra("screenshot.png", _ => readback.Task));
        });
        var pending = harness.Games.SaveAsync("slot");
        Assert.That(harness.Games.IsSaving, Is.True);
        _ = Task.Run(async () =>
        {
            await Task.Delay(50);
            readback.SetResult(null!);
        });

        Assert.That(harness.Games.Delete(harness.Games.SlotPath("slot")), Is.True);

        Assert.That(pending.IsCompletedSuccessfully && pending.Result, Is.True);
        Assert.That(harness.Games.List(), Is.Empty);
    }

    [Test]
    public void Describe_Returning_Null_Saves_Without_Metadata()
    {
        var source = new NoMetadataSource();
        var store = new InMemorySlotStore();
        var games = new SaveGames<string, SlotMetadata>(source, new SaveOptions { Root = "saves", Store = store });

        Assert.That(games.Save("slot"), Is.True);

        var save = games.List().Single();
        Assert.That(save.Metadata, Is.Null);
        Assert.That(games.ReadExtra(save.Slot, "metadata.json"), Is.Null);
    }

    private sealed class NoMetadataSource : ISaveSource<string, SlotMetadata>
    {
        public SlotFiles Capture() => new SlotFiles().Add("a.txt", "a");
        public SlotMetadata Describe() => null!;
        public string Decode(SlotFiles files) => files.Text("a.txt");
        public bool Restore(string state) => true;
    }
}
