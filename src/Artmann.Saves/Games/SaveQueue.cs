using System;
using System.Threading;
using System.Threading.Tasks;

namespace Artmann.Saves
{
    // Order and threads of saving. Writes run on worker threads, one after another, in the order they were queued.
    // IsSaving covers every queued write and every save still being prepared (Begin).
    //
    // SavingChanged is raised on edges only, and only on the thread that calls into the queue: Begin, the dispose of
    // what it returns, Enqueue, WaitForPending and Update. Never from a worker, because UI subscribes to it. A write
    // that ends in the background has no caller to tell, so the game calls Update once per frame on its main thread.
    public sealed class SaveQueue
    {
        private readonly object _gate = new object();
        private readonly SaveLog _log;

        // The newest write. Writes chain, so it ends after every earlier one.
        private Task<bool> _latest = Task.FromResult(true);
        private int _preparing;
        private int _raised;
        private int _failed;
        private int _succeeded;

        public SaveQueue(SaveLog log = null)
        {
            _log = log ?? SaveLog.Silent;
        }

        // The IsSaving edge: true when saving starts, false once nothing is queued or being prepared.
        public event Action<bool> SavingChanged;

        public bool IsSaving => Volatile.Read(ref _preparing) > 0 || !Latest.IsCompleted;

        // Saves that failed, whether in their write or before it (RecordFailure).
        public int Failed => Volatile.Read(ref _failed);

        public int Succeeded => Volatile.Read(ref _succeeded);

        // The newest write: completes once every write queued so far has landed. Never faults.
        public Task<bool> Latest
        {
            get
            {
                lock (_gate)
                {
                    return _latest;
                }
            }
        }

        // Marks a save as being prepared until the result is disposed: IsSaving goes true now, so an indicator can
        // paint (or players be told) before the capture stalls the main thread.
        public IDisposable Begin()
        {
            Interlocked.Increment(ref _preparing);
            RaiseEdge();
            return new Preparing(this);
        }

        // Runs write on a worker thread once every earlier write has ended. The task is false when write returned
        // false or threw; it never faults.
        public Task<bool> Enqueue(Func<Task<bool>> write)
        {
            if (write == null)
            {
                throw new ArgumentNullException(nameof(write));
            }

            Task<bool> queued;
            lock (_gate)
            {
                queued = _latest = Run(_latest, write);
            }

            RaiseEdge();
            return queued;
        }

        // Counts a save that failed before it reached the queue, such as a failed capture.
        public void RecordFailure()
        {
            Interlocked.Increment(ref _failed);
        }

        // Blocks until every queued write has landed. For shutdown: quitting mid-write must not tear a save.
        public void WaitForPending()
        {
            Latest.GetAwaiter().GetResult();
            RaiseEdge();
        }

        // Once per frame, on the main thread: raises the edge of a write that ended in the background.
        public void Update()
        {
            RaiseEdge();
        }

        private async Task<bool> Run(Task<bool> previous, Func<Task<bool>> write)
        {
            // Chain on the previous write so saves land in the order they were taken, including back-to-back saves
            // into the same slot. A failed write is logged and reported as false, never left faulted: the chain
            // would otherwise poison every later save, load and delete.
            bool success;
            try
            {
                await previous.ConfigureAwait(false);
                success = await Task.Run(write).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                _log.WriteError($"Save write failed: {e}");
                success = false;
            }

            if (success)
            {
                Interlocked.Increment(ref _succeeded);
            }
            else
            {
                Interlocked.Increment(ref _failed);
            }

            return success;
        }

        private void RaiseEdge()
        {
            var saving = IsSaving ? 1 : 0;
            if (Interlocked.Exchange(ref _raised, saving) == saving)
            {
                return;
            }

            SavingChanged?.Invoke(saving == 1);
        }

        private sealed class Preparing : IDisposable
        {
            private SaveQueue _queue;

            public Preparing(SaveQueue queue)
            {
                _queue = queue;
            }

            public void Dispose()
            {
                var queue = Interlocked.Exchange(ref _queue, null);
                if (queue == null)
                {
                    return;
                }

                Interlocked.Decrement(ref queue._preparing);
                queue.RaiseEdge();
            }
        }
    }
}
