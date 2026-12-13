namespace Artmann.Saves.Tests;

// ReadState decodes a slot without restoring it, on the calling thread, and touches nothing else.
public class ReadStateTests
{
    [Test]
    public void ReadState_Returns_The_Saved_State_Without_Restoring_It()
    {
        var harness = new Harness();
        harness.Source.World = "saved";
        harness.Games.Save("slot");
        harness.Source.World = "live";

        var state = harness.Games.ReadState(harness.Games.SlotPath("slot"));

        Assert.That(state.World, Is.EqualTo("saved"));
        Assert.That(harness.Source.Restores, Is.Zero);
        Assert.That(harness.Source.World, Is.EqualTo("live"));
    }

    [Test]
    public void ReadState_Decodes_On_The_Calling_Thread()
    {
        var harness = new Harness();
        harness.Games.Save("slot");
        var slot = harness.Games.SlotPath("slot");

        var thread = Task.Run(() =>
        {
            harness.Games.ReadState(slot);
            return Environment.CurrentManagedThreadId;
        }).Within();

        Assert.That(harness.Source.DecodeThread, Is.EqualTo(thread));
    }

    [Test]
    public void ReadState_Of_A_Missing_Slot_Is_Null()
    {
        var harness = new Harness();

        Assert.That(harness.Games.ReadState(harness.Games.SlotPath("missing")), Is.Null);
        Assert.That(harness.Games.ReadState(null!), Is.Null);
    }

    [TestCase("throws")]
    [TestCase("null")]
    public void ReadState_Of_A_Slot_That_Does_Not_Decode_Is_Null(string failure)
    {
        var harness = new Harness();
        harness.Games.Save("slot");
        harness.Source.DecodeError = failure == "throws" ? new FormatException("truncated") : null;
        harness.Source.DecodeToNull = failure == "null";

        Assert.That(harness.Games.ReadState(harness.Games.SlotPath("slot")), Is.Null);
    }

    [Test]
    public void ReadState_Leaves_Counters_Events_And_The_Hold_Alone()
    {
        var harness = new Harness();
        harness.Games.Save("slot");
        var events = new List<string>();
        harness.Games.Saved += _ => events.Add("saved");
        harness.Games.Loaded += _ => events.Add("loaded");
        harness.Games.SavingChanged += _ => events.Add("saving");
        var succeeded = harness.Games.Queue.Succeeded;
        var failed = harness.Games.Queue.Failed;
        var held = harness.Hold.Held;

        harness.Games.ReadState(harness.Games.SlotPath("slot"));
        harness.Games.ReadState(harness.Games.SlotPath("missing"));

        Assert.That(events, Is.Empty);
        Assert.That(harness.Games.Queue.Succeeded, Is.EqualTo(succeeded));
        Assert.That(harness.Games.Queue.Failed, Is.EqualTo(failed));
        Assert.That(harness.Hold.Held, Is.EqualTo(held));
        Assert.That(harness.Games.IsLoading, Is.False);
        Assert.That(harness.Games.IsSaving, Is.False);
    }

    [Test]
    public void ReadState_Does_Not_Wait_For_A_Pending_Write()
    {
        var readback = new TaskCompletionSource<byte[]>();
        var harness = new Harness(options =>
        {
            options.ExtraTimeout = TimeSpan.FromSeconds(10);
            options.Extras.Add(new FakeExtra("screenshot.png", _ => readback.Task));
        });
        harness.Source.World = "saved";
        var pending = harness.Games.SaveAsync("slot");

        Assert.That(harness.Games.ReadState(harness.Games.SlotPath("slot")), Is.Null);
        Assert.That(pending.IsCompleted, Is.False);

        readback.SetResult(null!);
        Assert.That(pending.Within(), Is.True);
        Assert.That(harness.Games.ReadState(harness.Games.SlotPath("slot")).World, Is.EqualTo("saved"));
    }

    [Test]
    public void ReadState_Works_With_A_Value_Type_State()
    {
        var source = new NumberSource { Number = 42 };
        var games = new SaveGames<int, SlotMetadata>(source, new SaveOptions { Root = "saves", Store = new InMemorySlotStore() });
        Assert.That(games.Save("slot"), Is.True);

        Assert.That(games.ReadState(games.SlotPath("slot")), Is.EqualTo(42));
        Assert.That(games.ReadState(games.SlotPath("missing")), Is.Zero);

        source.Broken = true;
        Assert.That(games.ReadState(games.SlotPath("slot")), Is.Zero);
    }

    // A world that is one number.
    private sealed class NumberSource : ISaveSource<int, SlotMetadata>
    {
        public int Number;
        public bool Broken;

        public SlotFiles Capture() => new SlotFiles().Add("number.txt", Number.ToString());
        public SlotMetadata Describe() => null!;

        public int Decode(SlotFiles files)
        {
            if (Broken)
            {
                throw new FormatException("broken");
            }

            return int.Parse(files.Text("number.txt"));
        }

        public bool Restore(int state) => true;
    }
}
