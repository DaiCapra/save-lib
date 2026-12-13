namespace Artmann.Saves.Tests;

// Autosaves on a timer into rotating slots, kept backups every few hours, and the autosave owed when one was asked
// for during a write.
public class AutosaveScheduleTests
{
    [Test]
    public void Autosaves_On_Its_Timer()
    {
        var (harness, schedule) = Make();

        PassMinutes(harness, schedule, schedule.AutosaveMinutes);

        Assert.That(harness.Names(), Is.EqualTo(new[] { AutosaveSchedule.AutosavePrefix + 1 }));
    }

    [Test]
    public void Time_Adds_Up_Over_Frames()
    {
        var (harness, schedule) = Make();

        schedule.Update(schedule.AutosaveMinutes * 60 - 1, worldIsRunning: true);
        Assert.That(schedule.LastWrite, Is.Null);
        schedule.Update(1, worldIsRunning: true);
        schedule.LastWrite!.Within();

        Assert.That(harness.Names(), Is.EqualTo(new[] { "autosave-1" }));
    }

    [Test]
    public void Paused_Time_Does_Not_Count()
    {
        var (harness, schedule) = Make();

        schedule.Update(schedule.AutosaveMinutes * 60, worldIsRunning: false);

        Assert.That(schedule.LastWrite, Is.Null);
        Assert.That(harness.Store.Writes, Is.Empty);
    }

    // The oldest slot is written next, never the newest.
    [Test]
    public void Autosaves_Rotate_Through_Their_Slots()
    {
        var (harness, schedule) = Make();
        schedule.AutosaveSlots = 2;

        for (var i = 0; i < 3; i++)
        {
            PassMinutes(harness, schedule, schedule.AutosaveMinutes);
        }

        Assert.That(harness.Names(), Is.EquivalentTo(new[] { "autosave-1", "autosave-2" }));
        Assert.That(Newest(harness), Is.EqualTo("autosave-1"));
    }

    [Test]
    public void Backup_After_Its_Hours()
    {
        var (harness, schedule) = Make();

        schedule.Update(schedule.BackupHours * 3600, worldIsRunning: true);
        schedule.LastWrite!.Within();

        Assert.That(harness.Names(), Is.EqualTo(new[] { AutosaveSchedule.BackupPrefix + 1 }));

        // The autosave that was due too comes on the next frame.
        schedule.Update(0, worldIsRunning: true);
        schedule.LastWrite!.Within();
        Assert.That(harness.Names(), Is.EquivalentTo(new[] { "backup-1", "autosave-1" }));
    }

    [Test]
    public void No_Backups_When_Count_Is_Zero()
    {
        var (harness, schedule) = Make();
        schedule.BackupCount = 0;

        schedule.Update(schedule.BackupHours * 3600, worldIsRunning: true);
        schedule.LastWrite!.Within();

        Assert.That(harness.Names(), Is.EqualTo(new[] { "autosave-1" }));
    }

    [Test]
    public void A_Second_Save_Waits_For_The_First()
    {
        var (harness, schedule) = Make();
        var gate = new ManualResetEventSlim();
        harness.Store.BeforeWrite = _ => gate.Wait(TimeSpan.FromSeconds(10));

        var first = schedule.Autosave();
        Assert.That(first, Is.Not.Null);
        Assert.That(schedule.Autosave(), Is.Null);
        Assert.That(schedule.IsSaving, Is.True);

        gate.Set();
        Assert.That(first!.Within(), Is.True);
        Assert.That(schedule.Autosave(), Is.Not.Null);
        schedule.LastWrite!.Within();
        Assert.That(harness.Names(), Is.EquivalentTo(new[] { "autosave-1", "autosave-2" }));
    }

    [Test]
    public void A_Timer_Save_During_A_Write_Tries_Again_Next_Frame()
    {
        var (harness, schedule) = Make();
        var gate = new ManualResetEventSlim();
        harness.Store.BeforeWrite = _ => gate.Wait(TimeSpan.FromSeconds(10));
        var other = harness.Games.SaveAsync("manual");

        schedule.Update(schedule.AutosaveMinutes * 60, worldIsRunning: true);
        Assert.That(schedule.LastWrite, Is.Null);

        gate.Set();
        other.Within();
        schedule.Update(0, worldIsRunning: true);
        schedule.LastWrite!.Within();
        Assert.That(harness.Names(), Is.EquivalentTo(new[] { "manual", "autosave-1" }));
    }

    // Asked for while another write runs: it runs once that one ends, even in a paused world.
    [Test]
    public void An_Owed_Autosave_Runs_Once_The_Write_Ends()
    {
        var (harness, schedule) = Make();
        schedule.AutosaveSlots = 3;
        var gate = new ManualResetEventSlim();
        harness.Store.BeforeWrite = _ => gate.Wait(TimeSpan.FromSeconds(10));
        var first = schedule.Autosave()!;

        schedule.AutosaveWhenFree();
        Assert.That(schedule.IsAutosaveOwed, Is.True);
        schedule.Update(0, worldIsRunning: false);
        Assert.That(schedule.LastWrite, Is.SameAs(first));

        gate.Set();
        first.Within();
        schedule.Update(0, worldIsRunning: false);
        Assert.That(schedule.LastWrite, Is.Not.SameAs(first));
        schedule.LastWrite!.Within();

        Assert.That(schedule.IsAutosaveOwed, Is.False);
        Assert.That(harness.Names(), Is.EquivalentTo(new[] { "autosave-1", "autosave-2" }));
    }

    [Test]
    public void An_Owed_Autosave_Waits_For_A_World()
    {
        var (harness, schedule) = Make();
        var gate = new ManualResetEventSlim();
        harness.Store.BeforeWrite = _ => gate.Wait(TimeSpan.FromSeconds(10));
        var first = schedule.Autosave()!;
        schedule.AutosaveWhenFree();
        gate.Set();
        first.Within();

        schedule.Update(0, worldIsRunning: false, canSave: false);

        Assert.That(schedule.IsAutosaveOwed, Is.True);
        Assert.That(schedule.LastWrite, Is.SameAs(first));
    }

    [Test]
    public void AutosaveWhenFree_Saves_At_Once_When_Nothing_Is_Writing()
    {
        var (harness, schedule) = Make();

        schedule.AutosaveWhenFree();

        Assert.That(schedule.IsAutosaveOwed, Is.False);
        schedule.LastWrite!.Within();
        Assert.That(harness.Names(), Is.EqualTo(new[] { "autosave-1" }));
    }

    [Test]
    public void SaveAndWait_Writes_The_Next_Autosave_Slot()
    {
        var (harness, schedule) = Make();
        var raised = new List<bool>();
        harness.Games.SavingChanged += raised.Add;

        Assert.That(schedule.SaveAndWait(), Is.True);

        Assert.That(harness.Names(), Is.EqualTo(new[] { "autosave-1" }));
        Assert.That(schedule.IsSaving, Is.False);
        Assert.That(raised, Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public void SaveAndWait_Waits_For_A_Background_Write_First()
    {
        var (harness, schedule) = Make();
        var gate = new ManualResetEventSlim();
        harness.Store.BeforeWrite = _ => gate.Wait(TimeSpan.FromSeconds(10));
        var first = schedule.Autosave()!;
        _ = Task.Run(async () =>
        {
            await Task.Delay(50);
            gate.Set();
        });

        Assert.That(schedule.SaveAndWait(), Is.True);

        Assert.That(first.IsCompleted, Is.True);
        Assert.That(harness.Names(), Is.EquivalentTo(new[] { "autosave-1", "autosave-2" }));
    }

    [Test]
    public void SaveAndWait_Reports_A_Failure()
    {
        var (harness, schedule) = Make();
        harness.Store.FailWrite = _ => true;

        Assert.That(schedule.SaveAndWait(), Is.False);
    }

    [Test]
    public void The_Queue_Counts_Background_Successes_And_Failures()
    {
        var (harness, schedule) = Make();
        schedule.Autosave()!.Within();
        harness.Store.FailWrite = _ => true;
        schedule.Autosave()!.Within();

        Assert.That(harness.Games.Queue.Succeeded, Is.EqualTo(1));
        Assert.That(harness.Games.Queue.Failed, Is.EqualTo(1));
    }

    [Test]
    public void The_Schedule_Counts_Its_Own_Successes_And_Failures()
    {
        var (harness, schedule) = Make();
        schedule.Autosave()!.Within();
        harness.Store.FailWrite = _ => true;
        schedule.Autosave()!.Within();
        harness.Store.FailWrite = null;
        harness.Source.CaptureError = new InvalidOperationException("boom");
        schedule.Autosave()!.Within();

        Assert.That(schedule.Succeeded, Is.EqualTo(1));
        Assert.That(schedule.Failed, Is.EqualTo(2));
    }

    // Other saves are their callers' to count, the blocking SaveAndWait too.
    [Test]
    public void Saves_The_Schedule_Did_Not_Start_In_The_Background_Are_Not_Counted()
    {
        var (harness, schedule) = Make();
        harness.Games.SaveAsync("manual").Within();
        harness.Store.FailWrite = _ => true;
        harness.Games.SaveAsync("failed manual").Within();
        Assert.That(schedule.SaveAndWait(), Is.False);
        harness.Store.FailWrite = null;
        Assert.That(schedule.SaveAndWait(), Is.True);

        Assert.That(schedule.Succeeded, Is.Zero);
        Assert.That(schedule.Failed, Is.Zero);
    }

    // A save of the same name queued behind the schedule's is not mistaken for it.
    [Test]
    public void A_Save_With_The_Same_Name_Is_Not_Counted()
    {
        var (harness, schedule) = Make();
        var gate = new ManualResetEventSlim();
        var writes = 0;
        harness.Store.BeforeWrite = _ => gate.Wait(TimeSpan.FromSeconds(10));
        harness.Store.FailWrite = _ => Interlocked.Increment(ref writes) == 1;

        var autosave = schedule.Autosave()!;
        var manual = harness.Games.SaveAsync(AutosaveSchedule.AutosavePrefix + 1);
        gate.Set();

        Assert.That(autosave.Within(), Is.False);
        Assert.That(manual.Within(), Is.True);
        Assert.That(schedule.Failed, Is.EqualTo(1));
        Assert.That(schedule.Succeeded, Is.Zero);
    }

    [Test]
    public void A_Write_That_Throws_Is_Counted()
    {
        var harness = new Harness(options =>
            options.Extras.Add(new FakeExtra(null!, _ => Task.FromResult(new byte[] { 1 }))));
        var schedule = new AutosaveSchedule(harness.Games);

        Assert.That(schedule.Autosave()!.Within(), Is.False);

        Assert.That(schedule.Failed, Is.EqualTo(1));
    }

    // Whoever sees the save end, by IsSaving or by LastWrite, already sees its count.
    [Test]
    public void A_Save_Is_Counted_By_The_Time_Saving_Ends([Values] bool fail)
    {
        var (harness, schedule) = Make();
        schedule.AutosaveSlots = 3;
        harness.Store.FailWrite = _ => fail;

        for (var i = 1; i <= 200; i++)
        {
            var write = schedule.Autosave()!;
            while (schedule.IsSaving)
            {
                Thread.Yield();
            }

            Assert.That(fail ? schedule.Failed : schedule.Succeeded, Is.EqualTo(i));
            Assert.That(write.IsCompleted, Is.True);
        }

        Assert.That(fail ? schedule.Succeeded : schedule.Failed, Is.Zero);
    }

    [Test]
    public void A_Save_Is_Counted_By_The_Time_Its_Write_Completes()
    {
        var (harness, schedule) = Make();
        harness.Store.FailWrite = _ => true;
        var counts = new List<int>();

        for (var i = 0; i < 50; i++)
        {
            schedule.Autosave()!.ContinueWith(_ => counts.Add(schedule.Failed), TaskContinuationOptions.ExecuteSynchronously).Wait();
        }

        Assert.That(counts, Is.EqualTo(Enumerable.Range(1, 50)));
    }

    // Where a host told its players, it subscribes to SavingChanged: raised before the capture stalls the frame.
    [Test]
    public void A_Host_Hears_Of_A_Save_Before_Its_Capture()
    {
        var (harness, schedule) = Make();
        var told = new List<(bool Saving, int Captures)>();
        harness.Games.SavingChanged += saving => told.Add((saving, harness.Source.Captures));

        schedule.Autosave()!.Within();
        harness.Games.Update();

        Assert.That(told, Is.EqualTo(new[] { (true, 0), (false, 1) }));
    }

    private static (Harness Harness, AutosaveSchedule Schedule) Make()
    {
        var harness = new Harness();
        return (harness, new AutosaveSchedule(harness.Games));
    }

    private static void PassMinutes(Harness harness, AutosaveSchedule schedule, double minutes)
    {
        schedule.Update(minutes * 60, worldIsRunning: true);
        harness.Games.WaitForPendingSave();
    }

    private static string Newest(Harness harness)
    {
        return harness.Games.List()
            .OrderByDescending(save => RotatingSlots.ParseDate(save.Metadata.SavedAt))
            .First().Name;
    }
}
