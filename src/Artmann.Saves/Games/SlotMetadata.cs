using Newtonsoft.Json;

namespace Artmann.Saves
{
    // Base of a game's metadata, written beside each save. JSON names are lowercase and flat, so a game's own fields
    // sit next to these and existing metadata.json files keep reading.
    public class SlotMetadata
    {
        // Round-trip ("o") date.
        [JsonProperty("savedAt")] public string SavedAt;
        [JsonProperty("version")] public string Version;
        [JsonProperty("isTest")] public bool IsTest;
    }
}
