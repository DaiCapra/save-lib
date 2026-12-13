using System.Reflection;
using Artmann.Saves.Tests.Types.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// Stand-ins for a game's types. The test assembly plays the game: types under the Core namespace get
// short names (like a game's core assembly), types under Game are trusted but keep full names.
namespace Artmann.Saves.Tests.Types
{
    internal static class GameTypes
    {
        public const string CorePrefix = "Artmann.Saves.Tests.Types.Core";

        public static readonly Assembly Assembly = typeof(GameTypes).Assembly;

        public static readonly string AssemblyName = Assembly.GetName().Name;

        // Configured the way a game configures it: its core is trusted and gets short names, its services aren't data.
        public static readonly SaveTypes Types = new SaveTypes(Options());

        public static SaveTypesOptions Options()
        {
            return new SaveTypesOptions
            {
                TrustedAssemblies = { Assembly },
                ShortNames = { new ShortNameSource(Assembly, CorePrefix) },
                NeverData = { typeof(IService) },
            };
        }

        // Indented, as games write saves, plus the converters that call Resolve and ToToken themselves.
        public static SaveJsonSettings Settings(SaveTypes types = null)
        {
            types ??= Types;
            return new SaveJsonSettings(types)
            {
                Formatting = Formatting.Indented,
                Converters = { new BlackboardConverter(types), new EnumConverter(types) },
            };
        }

        // "{asm}" stands for the test assembly's name, which test case attributes can't name.
        public static string Name(string name)
        {
            return name.Replace("{asm}", AssemblyName);
        }
    }

    internal class ObjectHolder
    {
        public object value;
    }

    // Writes each value with its type, as a game's blackboard does.
    internal class BlackboardConverter : JsonConverter
    {
        private readonly SaveTypes _types;

        public BlackboardConverter(SaveTypes types)
        {
            _types = types;
        }

        public override bool CanConvert(Type objectType)
        {
            return objectType == typeof(Blackboard);
        }

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            writer.WriteStartObject();
            foreach (var pair in ((Blackboard)value).values)
            {
                var type = pair.Value.GetType();
                writer.WritePropertyName(pair.Key.ToString());
                writer.WriteStartObject();
                writer.WritePropertyName("$type");
                writer.WriteValue(_types.ToToken(type));
                writer.WritePropertyName("$value");
                if (type.IsEnum)
                {
                    writer.WriteValue(pair.Value.ToString());
                }
                else
                {
                    serializer.Serialize(writer, pair.Value, type);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            var blackboard = new Blackboard();
            foreach (var property in JObject.Load(reader).Properties())
            {
                var type = _types.Resolve(property.Value["$type"]?.Value<string>());
                var value = property.Value["$value"];
                if (type == null || value == null)
                {
                    continue;
                }

                var key = (Key)Enum.Parse(typeof(Key), property.Name);
                blackboard.values[key] = type.IsEnum
                    ? Enum.Parse(type, value.Value<string>())
                    : value.ToObject(type, serializer);
            }

            return blackboard;
        }
    }

    // Keeps an enum's type next to its value, as a game's enum converter does.
    internal class EnumConverter : JsonConverter
    {
        private readonly SaveTypes _types;

        public EnumConverter(SaveTypes types)
        {
            _types = types;
        }

        public override bool CanConvert(Type objectType)
        {
            return objectType.IsEnum;
        }

        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            var obj = JObject.Load(reader);
            var typeName = obj["$type"]?.Value<string>();
            var value = obj["$value"]?.Value<string>();
            var type = _types.Resolve(typeName) ?? objectType;
            if (!type.IsEnum)
            {
                throw new JsonSerializationException($"Not an enum in a save: {typeName}");
            }

            return Enum.Parse(type, value);
        }

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            writer.WriteStartObject();
            writer.WritePropertyName("$type");
            writer.WriteValue(_types.ToToken(value.GetType()));
            writer.WritePropertyName("$value");
            writer.WriteValue(value.ToString());
            writer.WriteEndObject();
        }
    }
}

namespace Artmann.Saves.Tests.Types.Core
{
    // Stands in for a game's service base: never data.
    public interface IService
    {
    }

    public class FactionService : IService
    {
    }

    public class NodeController<T> : IService
    {
    }

    public class EatNode
    {
        public int hunger;
    }

    public delegate void Callback();

    public class SpriteAsset : UnityEngine.Object
    {
    }

    public enum Key
    {
        None,
        HasJob,
        JobType,
        Target,
    }

    public enum JobType
    {
        None,
        Haul,
        Construct,
    }

    public class EntityData
    {
        public int id;
        public List<object> components = new List<object>();
    }

    public class STransform
    {
        public int x;
        public int y;
    }

    public class Identifier
    {
        public string name;
    }

    public class Brain
    {
        public Blackboard blackboard = new Blackboard();
        public Mood mood;

        public enum Mood
        {
            Calm,
            Angry,
        }
    }

    public class Blackboard
    {
        public Dictionary<Key, object> values = new Dictionary<Key, object>();
    }

    public class Condition<TKey, TValue>
    {
        public TKey key;
        public TValue value;

        public Condition()
        {
        }

        public Condition(TKey key, TValue value)
        {
            this.key = key;
            this.value = value;
        }
    }
}

namespace Artmann.Saves.Tests.Types.Core.Alpha
{
    public class Twin
    {
        public int a;
    }
}

namespace Artmann.Saves.Tests.Types.Core.Beta
{
    public class Twin
    {
        public int b;
    }
}

// Trusted, but outside the short-name namespace: written by assembly-qualified name, like a game's other assemblies.
namespace Artmann.Saves.Tests.Types.Game
{
    public class Building
    {
        public int floors;
    }

    public class Pair<TFirst, TSecond>
    {
        public TFirst first;
        public TSecond second;
    }
}

// A second short-name source, for the tests of more than one.
namespace Artmann.Saves.Tests.Types.Extra
{
    public class Gadget
    {
        public int charge;
    }

    public class Identifier
    {
        public string label;
    }
}

// Checked by name: the library has no reference to Unity.
namespace UnityEngine
{
    public class Object
    {
    }
}
