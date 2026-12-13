using System;
using System.Threading;
using System.Threading.Tasks;

namespace Artmann.Saves
{
    // When to save on its own: autosaves on a timer, longer kept backups, and on demand. Rotating slots, so a write
    // never lands on the newest save. To tell players while the world is being saved, subscribe to the SaveGames'
    // SavingChanged, and keep calling its Update each frame.
    public sealed class AutosaveSchedule
    {
        public const string AutosavePrefix = "autosave-";
        public const string BackupPrefix = "backup-";

        private const double SecondsPerMinute = 60;
        private const double SecondsPerHour = 3600;

        private readonly ISaveGames _saves;
        private readonly RotatingSlots _slots;

        private double _sinceAutosave;
        private double _sinceBackup;

        // An autosave was asked for while a write was still going: it runs once that write ends, even in a paused
        // world.
        private bool _isAutosaveOwed;

        private int _failed;
        private int _succeeded;

        public AutosaveSchedule(ISaveGames saves)
        {
            _saves = saves ?? throw new ArgumentNullException(nameof(saves));
            _slots = new RotatingSlots(saves);
        }

        public double AutosaveMinutes { get; set; } = 10;
        public int AutosaveSlots { get; set; } = 5;

        // A copy kept for longer, so a broken world found late can be rolled back.
        public double BackupHours { get; set; } = 12;

        // 0 keeps no backups.
        public int BackupCount { get; set; } = 3;

        public bool IsSaving => _saves.IsSaving;

        public bool IsAutosaveOwed => _isAutosaveOwed;

        // The newest autosave or backup this schedule started. Null before the first.
        public Task<bool> LastWrite { get; private set; }

        // The autosaves and backups this schedule started in the background, failed captures included; not
        // SaveAndWait, whose caller gets its result. A save is counted before it stops being saving: whoever sees
        // IsSaving go false, or LastWrite complete, sees its count. Read from any thread.
        public int Failed => Volatile.Read(ref _failed);

        public int Succeeded => Volatile.Read(ref _succeeded);

        // Once a frame. A world that isn't running (paused) doesn't change, so its time doesn't count. canSave false
        // (no world) also holds back an owed autosave.
        public void Update(double unscaledSeconds, bool worldIsRunning, bool canSave = true)
        {
            if (_isAutosaveOwed && canSave && !IsSaving)
            {
                _isAutosaveOwed = false;
                Autosave();
            }

            if (!worldIsRunning || !canSave)
            {
                return;
            }

            _sinceAutosave += unscaledSeconds;
            _sinceBackup += unscaledSeconds;

            var isBackupDue = BackupCount > 0 && _sinceBackup >= BackupHours * SecondsPerHour;
            if (isBackupDue && SaveInBackground(BackupPrefix, BackupCount) != null)
            {
                _sinceBackup = 0;
            }
            else if (_sinceAutosave >= AutosaveMinutes * SecondsPerMinute)
            {
                Autosave();
            }
        }

        // An autosave that writes in the background: true once written. Null when a write is still going, so the
        // caller can try again later.
        public Task<bool> Autosave()
        {
            var write = SaveInBackground(AutosavePrefix, AutosaveSlots);
            if (write != null)
            {
                _sinceAutosave = 0;
            }

            return write;
        }

        // An autosave now, or as soon as the write in progress ends.
        public void AutosaveWhenFree()
        {
            if (Autosave() == null)
            {
                _isAutosaveOwed = true;
            }
        }

        // An autosave that waits for earlier writes and its own, for shutdown. False when it failed.
        public bool SaveAndWait()
        {
            _saves.WaitForPendingSave();
            return _saves.Save(_slots.Next(AutosavePrefix, AutosaveSlots));
        }

        private Task<bool> SaveInBackground(string prefix, int slotCount)
        {
            if (IsSaving)
            {
                return null;
            }

            // The slot is picked from what is on disk, which is why only one write runs at a time.
            return LastWrite = _saves.SaveAsync(_slots.Next(prefix, slotCount), Count);
        }

        // On the writing thread, before the save's task completes.
        private void Count(SaveReport report)
        {
            if (report.Success)
            {
                Interlocked.Increment(ref _succeeded);
            }
            else
            {
                Interlocked.Increment(ref _failed);
            }
        }
    }
}
