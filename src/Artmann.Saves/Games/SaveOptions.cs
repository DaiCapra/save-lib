using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace Artmann.Saves
{
    // How SaveGames runs. Everything is optional but Root.
    public sealed class SaveOptions
    {
        // The saves folder.
        public string Root { get; set; }

        // The folder under Root for the current game, e.g. a world name. Null = slots directly under Root. An empty
        // name becomes "unknown".
        public Func<string> Group { get; set; }

        // Written into each save's metadata.
        public string Version { get; set; }

        public Func<DateTime> Now { get; set; } = () => DateTime.Now;

        // True while tests run: saves are marked as test saves, and test saves are listed and loaded. Otherwise test
        // saves are hidden and refused.
        public Func<bool> IsTest { get; set; } = () => false;

        // Called before a save's capture and before a load. Disposed when the simulation may run again. Null holds
        // nothing.
        public Func<IDisposable> HoldSimulation { get; set; }

        // How long a write waits for a late extra before it saves without it.
        public TimeSpan ExtraTimeout { get; set; } = TimeSpan.FromSeconds(2);

        public SaveLog Log { get; set; }

        // The slot's transactional files. Needed when Store is not given.
        public SlotLayout Layout { get; set; }

        // Default: new SlotStore(Layout, Log).
        public ISlotStore Store { get; set; }

        public List<ISaveExtra> Extras { get; set; } = new List<ISaveExtra>();

        public string MetadataFile { get; set; } = "metadata.json";

        public JsonSerializerSettings MetadataSettings { get; set; } = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore,
        };

        internal SaveOptions Copy()
        {
            return (SaveOptions)MemberwiseClone();
        }
    }
}
