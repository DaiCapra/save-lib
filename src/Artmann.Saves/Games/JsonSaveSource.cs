using System;
using Newtonsoft.Json;

namespace Artmann.Saves
{
    // The simple case: the whole state as one JSON file, save.json.
    public sealed class JsonSaveSource<TState> : ISaveSource<TState, SlotMetadata>
    {
        public const string File = "save.json";

        private readonly Func<TState> _get;
        private readonly Action<TState> _set;
        private readonly JsonSerializerSettings _settings;

        public JsonSaveSource(Func<TState> get, Action<TState> set, JsonSerializerSettings settings = null)
        {
            _get = get ?? throw new ArgumentNullException(nameof(get));
            _set = set ?? throw new ArgumentNullException(nameof(set));
            _settings = settings;
        }

        public SlotFiles Capture()
        {
            return new SlotFiles().Add(File, JsonConvert.SerializeObject(_get(), _settings));
        }

        public SlotMetadata Describe()
        {
            return new SlotMetadata();
        }

        public TState Decode(SlotFiles files)
        {
            var json = files.Text(File);
            return json == null ? default : JsonConvert.DeserializeObject<TState>(json, _settings);
        }

        public bool Restore(TState state)
        {
            _set(state);
            return true;
        }
    }
}
