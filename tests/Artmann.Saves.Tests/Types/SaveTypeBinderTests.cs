using Artmann.Saves.Tests.Types.Core;
using Newtonsoft.Json;

namespace Artmann.Saves.Tests.Types
{
    // The save binder rewrites core "$type" headers from the full assembly-qualified
    // name to the short simple name. These guard that the short form is emitted, that
    // it round-trips, and that old full-name saves still load.
    [TestFixture]
    public class SaveTypeBinderTests
    {
        private readonly SaveTypes _types = GameTypes.Types;
        private readonly SaveJsonSettings _settings = GameTypes.Settings();

        private static EntityData CreateHuman()
        {
            var brain = new Brain();
            brain.blackboard.values[Key.HasJob] = true;
            return new EntityData
            {
                id = 7,
                components = { new STransform { x = 2, y = 3 }, new Identifier { name = "human" }, brain },
            };
        }

        [Test]
        public void Emits_Short_Type_Token()
        {
            var json = JsonConvert.SerializeObject(CreateHuman(), _settings);

            Assert.That(json, Does.Contain("\"$type\": \"STransform\""));
            Assert.That(json, Does.Not.Contain("Artmann.Saves.Tests.Types.Core.STransform, " + GameTypes.AssemblyName));
        }

        [Test]
        public void Short_Form_Round_Trips_Components()
        {
            var data = CreateHuman();

            var json = JsonConvert.SerializeObject(data, _settings);
            var restored = JsonConvert.DeserializeObject<EntityData>(json, _settings);

            Assert.That(restored.components.Any(c => c is STransform), Is.True);
            Assert.That(restored.components.Any(c => c is Identifier), Is.True);
            Assert.That(restored.id, Is.EqualTo(data.id));
        }

        // Saves written before short names carry "Namespace.Type, Assembly" strings.
        // They must still resolve through the default-binder fallback.
        [Test]
        public void Loads_Legacy_Full_Type_Names()
        {
            var json = JsonConvert.SerializeObject(CreateHuman(), _settings);

            var legacy = json.Replace("\"$type\": \"STransform\"",
                "\"$type\": \"" + GameTypes.Name("Artmann.Saves.Tests.Types.Core.STransform, {asm}") + "\"");

            Assert.That(legacy, Is.Not.EqualTo(json));
            var restored = JsonConvert.DeserializeObject<EntityData>(legacy, _settings);
            Assert.That(restored.components.Any(c => c is STransform), Is.True);
        }

        [Test]
        public void Enum_Token_Round_Trips()
        {
            var data = CreateHuman();
            var brain = (Brain)data.components.Find(c => c is Brain);
            brain.blackboard.values[Key.JobType] = JobType.Construct;
            brain.mood = Brain.Mood.Angry;

            var json = JsonConvert.SerializeObject(data, _settings);
            Assert.That(json, Does.Not.Contain("Version="));

            var restored = JsonConvert.DeserializeObject<EntityData>(json, _settings);
            var restoredBrain = (Brain)restored.components.Find(c => c is Brain);
            Assert.That(restoredBrain.blackboard.values[Key.JobType], Is.EqualTo(JobType.Construct));
            Assert.That(restoredBrain.mood, Is.EqualTo(Brain.Mood.Angry));
        }

        [Test]
        public void Maps_Core_Type_Both_Ways()
        {
            Assert.That(_types.ToToken(typeof(STransform)), Is.EqualTo("STransform"));
            Assert.That(_types.FromShortToken("STransform"), Is.EqualTo(typeof(STransform)));
        }

        [Test]
        public void Colliding_Simple_Names_Fall_Back_To_Full_Names()
        {
            Assert.That(_types.ToShortToken(typeof(Core.Alpha.Twin)), Is.EqualTo("Artmann.Saves.Tests.Types.Core.Alpha.Twin"));
            Assert.That(_types.ToShortToken(typeof(Core.Beta.Twin)), Is.EqualTo("Artmann.Saves.Tests.Types.Core.Beta.Twin"));
            Assert.That(_types.FromShortToken("Twin"), Is.Null);
            Assert.That(_types.FromShortToken("Artmann.Saves.Tests.Types.Core.Beta.Twin"), Is.EqualTo(typeof(Core.Beta.Twin)));

            var holder = new ObjectHolder { value = new Core.Alpha.Twin { a = 4 } };
            var json = JsonConvert.SerializeObject(holder, _settings);
            Assert.That(json, Does.Contain("\"$type\": \"Artmann.Saves.Tests.Types.Core.Alpha.Twin\""));
            Assert.That(((Core.Alpha.Twin)JsonConvert.DeserializeObject<ObjectHolder>(json, _settings).value).a, Is.EqualTo(4));
        }

        [Test]
        public void Types_Outside_The_Short_Names_Use_The_Default_Binder()
        {
            var holder = new ObjectHolder { value = new Game.Building { floors = 3 } };

            var json = JsonConvert.SerializeObject(holder, _settings);

            Assert.That(json, Does.Contain("\"$type\": \"Artmann.Saves.Tests.Types.Game.Building, " + GameTypes.AssemblyName + "\""));
            Assert.That(((Game.Building)JsonConvert.DeserializeObject<ObjectHolder>(json, _settings).value).floors, Is.EqualTo(3));
        }

        [Test]
        public void Nested_Types_Get_Their_Simple_Name()
        {
            Assert.That(_types.ToToken(typeof(Brain.Mood)), Is.EqualTo("Mood"));
        }

        [Test]
        public void Settings_Set_Only_The_Type_Handling_And_Binder()
        {
            var settings = new SaveJsonSettings(_types);
            var defaults = new JsonSerializerSettings();

            Assert.That(settings.TypeNameHandling, Is.EqualTo(TypeNameHandling.Auto));
            Assert.That(settings.SerializationBinder, Is.InstanceOf<SaveTypeBinder>());
            Assert.That(((SaveTypeBinder)settings.SerializationBinder).Types, Is.SameAs(_types));
            Assert.That(settings.Types, Is.SameAs(_types));
            Assert.That(settings.Formatting, Is.EqualTo(defaults.Formatting));
            Assert.That(settings.NullValueHandling, Is.EqualTo(defaults.NullValueHandling));
            Assert.That(settings.DefaultValueHandling, Is.EqualTo(defaults.DefaultValueHandling));
            Assert.That(settings.Converters, Is.Empty);
        }
    }
}
