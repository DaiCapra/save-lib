using System;
using System.Collections.Generic;

namespace Artmann.Saves
{
    // What SaveGames.Saved tells about one save.
    public sealed class SaveReport
    {
        private static readonly IReadOnlyDictionary<string, long> NoFiles = new Dictionary<string, long>();

        internal SaveReport(string slot, string name, bool success, TimeSpan capture, TimeSpan write,
            IReadOnlyDictionary<string, long> bytes)
        {
            Slot = slot;
            Name = name;
            Success = success;
            Capture = capture;
            Write = write;
            Bytes = bytes ?? NoFiles;
        }

        public string Slot { get; }
        public string Name { get; }
        public bool Success { get; }

        // Time on the main thread: extras started, Capture and Describe.
        public TimeSpan Capture { get; }

        // Time in the store, off the main thread. Zero when the capture failed.
        public TimeSpan Write { get; }

        // Size of each file handed to the store, extras included. Empty when the capture failed.
        public IReadOnlyDictionary<string, long> Bytes { get; }
    }

    // What SaveGames.Loaded tells about one load.
    public sealed class LoadReport
    {
        internal LoadReport(string slot, bool success, TimeSpan duration)
        {
            Slot = slot;
            Success = success;
            Duration = duration;
        }

        public string Slot { get; }
        public bool Success { get; }
        public TimeSpan Duration { get; }
    }
}
