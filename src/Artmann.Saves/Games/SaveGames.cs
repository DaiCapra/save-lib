using System;
using Newtonsoft.Json;

namespace Artmann.Saves
{
    public static class SaveGames
    {
        // Saves the state get returns as one JSON file per slot, under root; a load hands the read state to set.
        // options may set anything else; its Root is replaced by root.
        public static SaveGames<TState, SlotMetadata> Json<TState>(
            string root,
            Func<TState> get,
            Action<TState> set,
            SaveOptions options = null,
            JsonSerializerSettings settings = null)
        {
            var own = options?.Copy() ?? new SaveOptions();
            own.Root = root;
            if (own.Store == null && own.Layout == null)
            {
                own.Layout = new SlotLayout(JsonSaveSource<TState>.File);
            }

            return new SaveGames<TState, SlotMetadata>(new JsonSaveSource<TState>(get, set, settings), own);
        }
    }
}
