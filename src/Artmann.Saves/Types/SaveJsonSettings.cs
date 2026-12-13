using System;
using Newtonsoft.Json;

namespace Artmann.Saves
{
    // Newtonsoft settings that write and read "$type" through SaveTypes. Formatting, null
    // handling and converters are left to the game.
    public class SaveJsonSettings : JsonSerializerSettings
    {
        public SaveJsonSettings(SaveTypes types)
        {
            Types = types ?? throw new ArgumentNullException(nameof(types));
            TypeNameHandling = TypeNameHandling.Auto;
            SerializationBinder = new SaveTypeBinder(types);
        }

        public SaveTypes Types { get; }
    }
}
