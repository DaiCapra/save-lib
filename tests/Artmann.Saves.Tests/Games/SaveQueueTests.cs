namespace Artmann.Saves.Tests;

public class SaveQueueTests
{
    [Test]
    public void Writes_Land_In_Queue_Order()
    {
        var queue = new SaveQueue();
        var order = new List<string>();
        var gate = new ManualResetEventSlim();

        var first = queue.Enqueue(() =>
        {
            gate.Wait(TimeSpan.FromSeconds(10));
            lock (order)
            {
                order.Add("first");
            }

            return Task.FromResult(true);
        });
        var second = queue.Enqueue(() =>
        {
            lock (order)
            {
                order.Add("second");
            }

            return Task.FromResult(true);
        });
        gate.Set();

        Assert.That(second.Within(), Is.True);
        Assert.That(first.Within(), Is.True);
        Assert.That(order, Is.EqualTo(new[] { "first", "second" }));
    }

    [Test]
    public void Writes_Run_Off_The_Calling_Thread()
    {
        var queue = new SaveQueue();
        var thread = 0;

        queue.Enqueue(() =>
        {
            thread = Environment.CurrentManagedThreadId;
            return Task.FromResult(true);
        }).Within();

        Assert.That(thread, Is.Not.EqualTo(Environment.CurrentManagedThreadId));
    }

    [Test]
    public void A_Throwing_Write_Does_Not_Poison_The_Chain()
    {
        var queue = new SaveQueue();

        var failed = queue.Enqueue(() => throw new IOException("disk full"));
        var next = queue.Enqueue(() => Task.FromResult(true));

        Assert.That(failed.Within(), Is.False);
        Assert.That(next.Within(), Is.True);
        Assert.That(failed.IsFaulted, Is.False);
        Assert.That(queue.Failed, Is.EqualTo(1));
        Assert.That(queue.Succeeded, Is.EqualTo(1));
    }

    [Test]
    public void A_Write_Returning_False_Counts_As_Failed()
    {
        var queue = new SaveQueue();

        Assert.That(queue.Enqueue(() => Task.FromResult(false)).Within(), Is.False);

        Assert.That(queue.Failed, Is.EqualTo(1));
        Assert.That(queue.Succeeded, Is.Zero);
    }

    [Test]
    public void RecordFailure_Counts_A_Save_That_Never_Reached_The_Queue()
    {
        var queue = new SaveQueue();

        queue.RecordFailure();

        Assert.That(queue.Failed, Is.EqualTo(1));
        Assert.That(queue.IsSaving, Is.False);
    }

    [Test]
    public void IsSaving_Covers_A_Save_Being_Prepared_And_Its_Write()
    {
        var queue = new SaveQueue();
        var gate = new ManualResetEventSlim();
        Assert.That(queue.IsSaving, Is.False);

        var preparing = queue.Begin();
        Assert.That(queue.IsSaving, Is.True);
        var write = queue.Enqueue(() => Task.FromResult(gate.Wait(TimeSpan.FromSeconds(10))));
        preparing.Dispose();
        Assert.That(queue.IsSaving, Is.True);

        gate.Set();
        write.Within();
        Assert.That(queue.IsSaving, Is.False);
    }

    [Test]
    public void SavingChanged_Is_Raised_On_Edges_Only()
    {
        var queue = new SaveQueue();
        var raised = new List<bool>();
        queue.SavingChanged += raised.Add;
        var gate = new ManualResetEventSlim();

        var preparing = queue.Begin();
        var first = queue.Enqueue(() => Task.FromResult(gate.Wait(TimeSpan.FromSeconds(10))));
        preparing.Dispose();
        var second = queue.Enqueue(() => Task.FromResult(true));
        queue.Update();
        Assert.That(raised, Is.EqualTo(new[] { true }));

        gate.Set();
        first.Within();
        second.Within();
        Assert.That(raised, Is.EqualTo(new[] { true }), "a write that ends in the background waits for Update");

        queue.Update();
        queue.Update();
        Assert.That(raised, Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public void SavingChanged_Is_Never_Raised_From_A_Worker()
    {
        var queue = new SaveQueue();
        var threads = new List<int>();
        queue.SavingChanged += _ => threads.Add(Environment.CurrentManagedThreadId);

        for (var i = 0; i < 20; i++)
        {
            var write = queue.Enqueue(async () =>
            {
                await Task.Delay(1);
                return true;
            });
            if (i % 5 == 0)
            {
                write.Within();
                Thread.Sleep(5);
                queue.Update();
            }
        }

        queue.Latest.Within();
        Thread.Sleep(20);
        queue.Update();

        Assert.That(threads, Is.Not.Empty);
        Assert.That(threads, Is.All.EqualTo(Environment.CurrentManagedThreadId));
    }

    [Test]
    public void WaitForPending_Blocks_Until_Writes_Land_And_Raises_The_Edge()
    {
        var queue = new SaveQueue();
        var raised = new List<bool>();
        queue.SavingChanged += raised.Add;
        var landed = false;
        queue.Enqueue(async () =>
        {
            await Task.Delay(50);
            landed = true;
            return true;
        });

        queue.WaitForPending();

        Assert.That(landed, Is.True);
        Assert.That(queue.IsSaving, Is.False);
        Assert.That(raised, Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public void Disposing_A_Begin_Twice_Counts_Once()
    {
        var queue = new SaveQueue();
        var first = queue.Begin();
        var second = queue.Begin();

        first.Dispose();
        first.Dispose();

        Assert.That(queue.IsSaving, Is.True);
        second.Dispose();
        Assert.That(queue.IsSaving, Is.False);
    }
}
