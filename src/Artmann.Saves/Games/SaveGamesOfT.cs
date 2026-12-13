using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace Artmann.Saves
{
    // What a game calls to save and load. A save is captured on the main thread with the simulation held, then
    // written on a worker thread; writes land in the order the saves were taken. A load waits for those writes,
    // reads and decodes off the main thread, and restores on the caller's context.
    public sealed class SaveGames<TState, TMeta> : ISaveGames where TMeta : SlotMetadata
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private readonly ISaveSource<TState, TMeta> _source;
        private readonly SaveOptions _options;
        private readonly ISlotStore _store;
        private readonly SaveLog _log;
        private string _root;
        private volatile bool _isLoading;

        public SaveGames(ISaveSource<TState, TMeta> source, SaveOptions options)
        {
            _source = source ?? throw new ArgumentNullException(nameof(source));
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            if (string.IsNullOrEmpty(options.Root))
            {
                throw new ArgumentException("SaveOptions.Root is required.", nameof(options));
            }

            if (options.Store == null && options.Layout == null)
            {
                throw new ArgumentException("SaveOptions needs a Layout when it has no Store.", nameof(options));
            }

            _options = options;
            _log = options.Log ?? SaveLog.Silent;
            _store = options.Store ?? new SlotStore(options.Layout, options.Log);
            _root = options.Root;
            Queue = new SaveQueue(_log);
        }

        // The edge of IsSaving. Raised on the thread that saves, and from Update: never from a worker.
        public event Action<bool> SavingChanged
        {
            add => Queue.SavingChanged += value;
            remove => Queue.SavingChanged -= value;
        }

        // Once after each save, failed ones included, a write that threw too. Raised on the worker that wrote it,
        // before the save's task completes, or on the caller's thread when the capture failed.
        public event Action<SaveReport> Saved;

        // After each load, on the caller's context. Also when Restore threw, before the load throws.
        public event Action<LoadReport> Loaded;

        // The saves folder. Setting null or empty goes back to SaveOptions.Root.
        public string Root
        {
            get => _root;
            set => _root = string.IsNullOrEmpty(value) ? _options.Root : value;
        }

        public SaveQueue Queue { get; }

        public ISlotStore Store => _store;

        public bool IsSaving => Queue.IsSaving;

        // True from the call to Load until it returns, the wait for pending writes included.
        public bool IsLoading => _isLoading;

        // The folder of the current group: Root, or Root / Sanitize(Group()).
        public string GroupPath => _options.Group == null
            ? Root
            : Path.Combine(Root, SlotNames.Sanitize(_options.Group()));

        public string SlotPath(string name)
        {
            return Path.Combine(GroupPath, SlotNames.Sanitize(name));
        }

        // Saves and blocks until the save is written. Extras are asked for finished results. False when it failed.
        public bool Save(string name)
        {
            var success = Save(name, blocking: true, onSaved: null).GetAwaiter().GetResult();
            Queue.Update();
            return success;
        }

        // Captures now, before it returns; the task covers the write, which runs in the background. False when the
        // capture or the write failed. Never faults. onSaved gets this save's report, just before Saved: on the
        // writing thread before the task completes, or before this returns when the capture failed.
        public Task<bool> SaveAsync(string name, Action<SaveReport> onSaved = null)
        {
            return Save(name, blocking: false, onSaved);
        }

        public void WaitForPendingSave()
        {
            Queue.WaitForPending();
        }

        // Once per frame on the main thread: raises SavingChanged when a background write ended.
        public void Update()
        {
            Queue.Update();
        }

        public Task<bool> Load(string name)
        {
            return LoadFromPath(SlotPath(name));
        }

        // False = nothing loaded and the world is untouched: the slot is missing, unreadable, a hidden test save, or
        // Restore refused it. Throws only when Restore threw, so the world is gone too. onPhase is awaited before
        // each phase, so a progress screen can repaint. Loaded is raised for every outcome, false ones included.
        //
        // A slot that doesn't exist once pending writes have landed fails at once: no read on a worker, no hold, no
        // onPhase. With no write pending, the returned task is then already complete, so the caller's continuation
        // isn't posted to its context. IsLoading is true only for the call. When Store.Exists throws, the load
        // goes on to the read, which decides.
        public async Task<bool> LoadFromPath(string slot, Func<LoadPhase, Task> onPhase = null)
        {
            var watch = Stopwatch.StartNew();
            bool success;
            _isLoading = true;
            try
            {
                success = await LoadLocked(slot, onPhase);
            }
            catch
            {
                _isLoading = false;
                RaiseLoaded(slot, false, watch.Elapsed);
                throw;
            }

            _isLoading = false;
            RaiseLoaded(slot, success, watch.Elapsed);
            return success;
        }

        // Waits for pending writes first: a queued write may still be waiting for an extra or an earlier write.
        public bool Delete(string slot)
        {
            WaitForPendingSave();
            try
            {
                return _store.Delete(slot);
            }
            catch (Exception e)
            {
                _log.WriteError($"Failed to delete save '{slot}': {e}");
                return false;
            }
        }

        // The saves of the current group, test saves hidden unless IsTest.
        public List<SlotInfo<TMeta>> List()
        {
            return Collect(new[] { GroupPath });
        }

        // The saves of every group under Root. Without a Group, the same as List.
        public List<SlotInfo<TMeta>> ListAll()
        {
            if (_options.Group == null)
            {
                return List();
            }

            try
            {
                return Collect(_store.Groups(Root));
            }
            catch (Exception e)
            {
                _log.WriteError($"Failed to list saves under '{Root}': {e.Message}");
                return new List<SlotInfo<TMeta>>();
            }
        }

        public IEnumerable<(string Name, string SavedAt)> ListDates()
        {
            foreach (var save in List())
            {
                yield return (save.Name, save.Metadata?.SavedAt);
            }
        }

        // An extra file of a slot, such as its screenshot. Null when missing.
        public byte[] ReadExtra(string slot, string name)
        {
            try
            {
                return _store.ReadExtra(slot, name);
            }
            catch (Exception e)
            {
                _log.WriteWarning($"Could not read '{name}' of '{slot}': {e.Message}");
                return null;
            }
        }

        // A slot's state, read and decoded on the calling thread but not restored; test saves too. Default when there is no save or
        // none decodes; never throws for a bad slot. Doesn't wait for pending writes: it reads what the store holds
        // now (call WaitForPendingSave first to see them). Doesn't hold the simulation, count or raise events.
        public TState ReadState(string slot)
        {
            var decoded = Read(slot);
            return decoded == null ? default : decoded.Value;
        }

        // Null when the slot has no metadata or it doesn't read.
        public TMeta ReadMetadata(string slot)
        {
            var bytes = ReadExtra(slot, _options.MetadataFile);
            if (bytes == null)
            {
                return null;
            }

            try
            {
                var json = new SlotFiles().Add(_options.MetadataFile, bytes).Text(_options.MetadataFile);
                return JsonConvert.DeserializeObject<TMeta>(json, _options.MetadataSettings);
            }
            catch (Exception e)
            {
                _log.WriteWarning($"Could not read metadata of '{slot}': {e.Message}");
                return null;
            }
        }

        private Task<bool> Save(string name, bool blocking, Action<SaveReport> onSaved)
        {
            string slot = null;
            SlotFiles files;
            string metadata;
            List<(string Name, Task<byte[]> Bytes)> extras;
            TimeSpan captureTime;

            // IsSaving goes true before the capture, so a host can tell players before the main thread stalls. It
            // stays true through Enqueue, so the edge doesn't flicker.
            using (Queue.Begin())
            {
                var watch = Stopwatch.StartNew();
                try
                {
                    slot = SlotPath(name);

                    // The capture reads live game state, so it must finish before the simulation runs again.
                    // Everything handed to the write is immutable (strings, byte arrays), so the write, the slow
                    // part, runs on a worker without stalling play.
                    using (_options.HoldSimulation?.Invoke())
                    {
                        extras = StartExtras(blocking);
                        files = _source.Capture() ?? throw new InvalidOperationException("Capture returned no files.");
                        metadata = Describe();
                    }

                    captureTime = watch.Elapsed;
                    _log.WriteInfo($"Save '{name}': {(long)captureTime.TotalMilliseconds} ms on the main thread");
                }
                catch (Exception e)
                {
                    _log.WriteError($"Save '{name}' failed: {e}");
                    Queue.RecordFailure();
                    RaiseSaved(new SaveReport(slot, name, false, watch.Elapsed, TimeSpan.Zero, null), onSaved);
                    return Task.FromResult(false);
                }

                return Queue.Enqueue(() => Write(slot, name, files, metadata, extras, captureTime, onSaved));
            }
        }

        private string Describe()
        {
            var metadata = _source.Describe();
            if (metadata == null)
            {
                return null;
            }

            metadata.SavedAt = (_options.Now ?? (() => DateTime.Now))().ToString("o");
            metadata.Version = _options.Version;
            metadata.IsTest = IsTestNow();

            // Written now, on the main thread: the game may change its metadata object once the capture ends.
            return JsonConvert.SerializeObject(metadata, _options.MetadataSettings);
        }

        private List<(string Name, Task<byte[]> Bytes)> StartExtras(bool blocking)
        {
            var started = new List<(string, Task<byte[]>)>();
            if (_options.Extras == null)
            {
                return started;
            }

            foreach (var extra in _options.Extras)
            {
                if (extra == null)
                {
                    continue;
                }

                try
                {
                    var task = extra.Capture(blocking);
                    if (task != null)
                    {
                        started.Add((extra.Name, task));
                    }
                }
                catch (Exception e)
                {
                    _log.WriteWarning($"Save extra '{extra.Name}' failed: {e.Message}");
                }
            }

            return started;
        }

        // Runs on a worker, after every earlier write. Reports once whatever throws, before the queue's task ends.
        private async Task<bool> Write(
            string slot,
            string name,
            SlotFiles files,
            string metadata,
            List<(string Name, Task<byte[]> Bytes)> extras,
            TimeSpan captureTime,
            Action<SaveReport> onSaved)
        {
            SaveReport report = null;
            try
            {
                report = await WriteFiles(slot, name, files, metadata, extras, captureTime).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                _log.WriteError($"Save '{name}' failed: {e}");
            }
            finally
            {
                report = report ?? new SaveReport(slot, name, false, captureTime, TimeSpan.Zero, null);
                RaiseSaved(report, onSaved);
            }

            return report.Success;
        }

        private async Task<SaveReport> WriteFiles(
            string slot,
            string name,
            SlotFiles files,
            string metadata,
            List<(string Name, Task<byte[]> Bytes)> extras,
            TimeSpan captureTime)
        {
            var extraFiles = new SlotFiles();
            if (metadata != null)
            {
                extraFiles.Add(_options.MetadataFile, metadata);
            }

            await AddFinishedExtras(extras, extraFiles).ConfigureAwait(false);

            var watch = Stopwatch.StartNew();
            bool success;
            try
            {
                success = _store.Write(slot, files, extraFiles);
            }
            catch (Exception e)
            {
                _log.WriteError($"Save '{name}' write threw: {e}");
                success = false;
            }

            var writeTime = watch.Elapsed;

            var bytes = new Dictionary<string, long>(StringComparer.Ordinal);
            AddSizes(files, bytes);
            AddSizes(extraFiles, bytes);
            _log.WriteInfo($"Save '{name}' write: {(long)writeTime.TotalMilliseconds} ms ({Total(bytes) / 1024} KB), off the main thread");
            if (!success)
            {
                _log.WriteError($"Save '{name}' failed.");
            }

            return new SaveReport(slot, name, success, captureTime, writeTime, bytes);
        }

        // Late or failed extras don't hold up the save. The wait is bounded because a caller blocking the main
        // thread (quit) would stall an extra that finishes on the main thread forever.
        private async Task AddFinishedExtras(List<(string Name, Task<byte[]> Bytes)> extras, SlotFiles into)
        {
            if (extras.Count == 0)
            {
                return;
            }

            var all = new Task[extras.Count];
            for (var i = 0; i < extras.Count; i++)
            {
                all[i] = extras[i].Bytes;
            }

            await Task.WhenAny(Task.WhenAll(all), Task.Delay(_options.ExtraTimeout)).ConfigureAwait(false);

            foreach (var (extraName, task) in extras)
            {
                if (task.Status == TaskStatus.RanToCompletion)
                {
                    if (task.Result != null)
                    {
                        into.Add(extraName, task.Result);
                    }
                }
                else if (task.IsFaulted)
                {
                    _log.WriteWarning($"Save extra '{extraName}' failed: {task.Exception?.GetBaseException().Message}");
                }
                else if (task.IsCanceled)
                {
                    _log.WriteWarning($"Save extra '{extraName}' was canceled; saving without it.");
                }
                else
                {
                    _log.WriteWarning($"Save extra '{extraName}' timed out; saving without it.");
                }
            }
        }

        private async Task<bool> LoadLocked(string slot, Func<LoadPhase, Task> onPhase)
        {
            // A background save may still be writing this slot: let it land before reading, or the load would see
            // a previous generation. No ConfigureAwait(false) from here on: Restore must run on the caller's context.
            await Queue.Latest;

            if (!MayExist(slot))
            {
                return false;
            }

            if (ShouldHide(ReadMetadata(slot)))
            {
                _log.WriteWarning($"Ignoring test save '{slot}'.");
                return false;
            }

            using (_options.HoldSimulation?.Invoke())
            {
                await Report(onPhase, LoadPhase.Reading);
                var decoded = await Task.Run(() => Read(slot));
                if (decoded == null)
                {
                    _log.WriteError($"Failed to load save '{slot}': missing or unreadable.");
                    return false;
                }

                await Report(onPhase, LoadPhase.Restoring);
                return _source.Restore(decoded.Value);
            }
        }

        // False only when the store says the slot is missing. A throwing Exists counts as maybe: the read decides.
        private bool MayExist(string slot)
        {
            try
            {
                return _store.Exists(slot);
            }
            catch (Exception e)
            {
                _log.WriteWarning($"Could not check save '{slot}': {e.Message}");
                return true;
            }
        }

        // Nothing is touched before Restore, so any read error is a plain failed load.
        private Decoded Read(string slot)
        {
            try
            {
                return _store.Read(slot, files =>
                {
                    var state = _source.Decode(files);
                    return state == null ? null : new Decoded(state);
                });
            }
            catch (Exception e)
            {
                _log.WriteError($"Failed to read save '{slot}': {e}");
                return null;
            }
        }

        private List<SlotInfo<TMeta>> Collect(IEnumerable<string> groups)
        {
            var saves = new List<SlotInfo<TMeta>>();
            try
            {
                foreach (var group in groups)
                {
                    foreach (var slot in _store.Slots(group))
                    {
                        var metadata = ReadMetadata(slot);
                        if (ShouldHide(metadata))
                        {
                            continue;
                        }

                        saves.Add(new SlotInfo<TMeta>
                        {
                            Name = Path.GetFileName(slot),
                            Slot = slot,
                            Metadata = metadata,
                        });
                    }
                }
            }
            catch (Exception e)
            {
                _log.WriteError($"Failed to list saves: {e.Message}");
            }

            return saves;
        }

        private bool IsTestNow()
        {
            return _options.IsTest?.Invoke() == true;
        }

        private bool ShouldHide(TMeta metadata)
        {
            return metadata != null && metadata.IsTest && !IsTestNow();
        }

        // The caller's onSaved first, so a throwing Saved handler can't keep it from its outcome.
        private void RaiseSaved(SaveReport report, Action<SaveReport> onSaved)
        {
            try
            {
                onSaved?.Invoke(report);
            }
            catch (Exception e)
            {
                _log.WriteError($"A save's onSaved threw: {e}");
            }

            try
            {
                Saved?.Invoke(report);
            }
            catch (Exception e)
            {
                _log.WriteError($"A Saved handler threw: {e}");
            }
        }

        private void RaiseLoaded(string slot, bool success, TimeSpan duration)
        {
            Loaded?.Invoke(new LoadReport(slot, success, duration));
        }

        private static Task Report(Func<LoadPhase, Task> onPhase, LoadPhase phase)
        {
            return onPhase?.Invoke(phase) ?? Task.CompletedTask;
        }

        private static void AddSizes(SlotFiles files, Dictionary<string, long> into)
        {
            foreach (var file in files.Names)
            {
                into[file] = files.IsText(file) ? Utf8.GetByteCount(files.Text(file)) : files.Bytes(file).Length;
            }
        }

        private static long Total(Dictionary<string, long> bytes)
        {
            long total = 0;
            foreach (var size in bytes.Values)
            {
                total += size;
            }

            return total;
        }

        // A store's Read needs a class; TState may be a struct.
        private sealed class Decoded
        {
            public readonly TState Value;

            public Decoded(TState value)
            {
                Value = value;
            }
        }
    }
}
