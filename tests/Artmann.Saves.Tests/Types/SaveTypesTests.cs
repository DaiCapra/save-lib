using System.Diagnostics;
using Artmann.Saves.Tests.Types.Core;
using Newtonsoft.Json;

namespace Artmann.Saves.Tests.Types
{
    [TestFixture]
    public class SaveTypesTests
    {
        private readonly SaveTypes _types = GameTypes.Types;
        private readonly SaveJsonSettings _settings = GameTypes.Settings();

        private static string FileInfoName => typeof(FileInfo).AssemblyQualifiedName;

        [Test]
        public void Allows_Enum_From_Another_Assembly()
        {
            Assert.That(_types.IsAllowed(typeof(DayOfWeek)), Is.True);
            Assert.That(_types.Resolve(typeof(DayOfWeek).AssemblyQualifiedName), Is.EqualTo(typeof(DayOfWeek)));
        }

        [Test]
        public void Allows_Core_Type()
        {
            Assert.That(_types.IsAllowed(typeof(STransform)), Is.True);
        }

        [Test]
        public void Refuses_A_Service()
        {
            Assert.That(_types.IsAllowed(typeof(FactionService)), Is.False);
            Assert.That(_types.FromShortToken(nameof(FactionService)), Is.Null);
        }

        [TestCase("FactionService")]
        [TestCase("Artmann.Saves.Tests.Types.Core.FactionService, {asm}")]
        public void Service_Type_Name_In_Json_Throws(string typeName)
        {
            var json = "{\"value\":{\"$type\":\"" + GameTypes.Name(typeName) + "\"}}";

            Assert.That(() => JsonConvert.DeserializeObject<ObjectHolder>(json, _settings), Throws.Exception);
        }

        [Test]
        public void Refuses_Delegates_And_Unity_Objects()
        {
            Assert.That(_types.IsData(typeof(Callback)), Is.False);
            Assert.That(_types.IsData(typeof(SpriteAsset)), Is.False);
            Assert.That(_types.IsAllowed(typeof(Callback)), Is.False);
            Assert.That(_types.IsAllowed(typeof(SpriteAsset)), Is.False);
            Assert.That(_types.ToShortToken(typeof(Callback)), Is.Null);
            Assert.That(_types.ToShortToken(typeof(SpriteAsset)), Is.Null);
        }

        [Test]
        public void Allows_Primitive_And_String()
        {
            Assert.That(_types.IsAllowed(typeof(bool)), Is.True);
            Assert.That(_types.IsAllowed(typeof(string)), Is.True);
        }

        [Test]
        public void Allows_List_Of_Int()
        {
            Assert.That(_types.IsAllowed(typeof(List<int>)), Is.True);
        }

        [Test]
        public void Allows_Nested_Dictionary()
        {
            Assert.That(_types.IsAllowed(typeof(Dictionary<string, List<int>>)), Is.True);
        }

        [Test]
        public void Allows_Array_Of_Core_Type()
        {
            Assert.That(_types.IsAllowed(typeof(STransform[])), Is.True);
        }

        [Test]
        public void Allows_Core_Generic_With_Core_Arguments()
        {
            Assert.That(_types.IsAllowed(typeof(Condition<Key, bool>)), Is.True);
        }

        [Test]
        public void Allows_A_Trusted_Type_Outside_The_Short_Names()
        {
            Assert.That(_types.IsAllowed(typeof(Game.Building)), Is.True);
            Assert.That(_types.IsAllowed(typeof(Game.Pair<int, STransform>)), Is.True);
            Assert.That(_types.IsAllowed(typeof(Game.Pair<int, FileInfo>)), Is.False);
        }

        [Test]
        public void Rejects_Foreign_Type_In_Binder()
        {
            var binder = new SaveTypeBinder(_types);

            var e = Assert.Throws<JsonSerializationException>(() => binder.BindToType(null, FileInfoName));
            Assert.That(e.Message, Is.EqualTo("Type not allowed in a save: " + FileInfoName));
        }

        [Test]
        public void Rejects_Foreign_Types()
        {
            Assert.That(_types.IsAllowed(typeof(FileInfo)), Is.False);
            Assert.That(_types.IsAllowed(typeof(Process)), Is.False);
            Assert.That(_types.IsAllowed(typeof(object)), Is.False);
            Assert.That(_types.IsAllowed(null), Is.False);
        }

        [Test]
        public void Rejects_Generic_With_Foreign_Argument()
        {
            Assert.That(_types.IsAllowed(typeof(List<FileInfo>)), Is.False);
        }

        [Test]
        public void Resolve_Returns_Null_For_Unknown_Name()
        {
            Assert.That(_types.Resolve("Does.Not.Exist, Nowhere"), Is.Null);
            Assert.That(_types.Resolve(null), Is.Null);
            Assert.That(_types.Resolve(""), Is.Null);
        }

        [Test]
        public void Resolve_Rejects_Foreign_Type()
        {
            var e = Assert.Throws<JsonSerializationException>(() => _types.Resolve(FileInfoName));
            Assert.That(e.Message, Is.EqualTo("Type not allowed in a save: " + FileInfoName));
        }

        [Test]
        public void Resolve_Rejects_An_Over_Long_Name()
        {
            var name = new string('A', SaveTypes.MaxNameLength + 1);

            var e = Assert.Throws<JsonSerializationException>(() => _types.Resolve(name));
            Assert.That(e.Message, Is.EqualTo("Type name too long in a save."));
            Assert.DoesNotThrow(() => _types.CheckLength(new string('A', SaveTypes.MaxNameLength)));
            Assert.DoesNotThrow(() => _types.CheckLength(null));
        }

        [Test]
        public void Rejects_Foreign_Type_In_Json_Object_Property()
        {
            var json = "{\"value\": {\"$type\": \"" + FileInfoName + "\", \"$value\": \"x\"}}";

            Assert.Throws<JsonSerializationException>(() =>
                JsonConvert.DeserializeObject<ObjectHolder>(json, _settings));
        }

        [Test]
        public void Blackboard_Rejects_Foreign_Type()
        {
            var json = "{\"" + Key.HasJob + "\": {\"$type\": \"" + FileInfoName + "\", \"$value\": \"x\"}}";

            Assert.Throws<JsonSerializationException>(() =>
                JsonConvert.DeserializeObject<Blackboard>(json, _settings));
        }

        [Test]
        public void Enum_Converter_Rejects_Foreign_Type()
        {
            var json = "{\"$type\": \"" + FileInfoName + "\", \"$value\": \"x\"}";

            Assert.Throws<JsonSerializationException>(() =>
                JsonConvert.DeserializeObject<JobType>(json, _settings));
        }

        [Test]
        public void Enum_Converter_Rejects_Non_Enum_Type()
        {
            var json = "{\"$type\": \"" + typeof(int).AssemblyQualifiedName + "\", \"$value\": \"1\"}";

            Assert.Throws<JsonSerializationException>(() =>
                JsonConvert.DeserializeObject<JobType>(json, _settings));
        }

        [Test]
        public void Legacy_Names_Still_Resolve()
        {
            Assert.That(_types.Resolve("STransform"), Is.EqualTo(typeof(STransform)));
            Assert.That(_types.Resolve(typeof(bool).AssemblyQualifiedName), Is.EqualTo(typeof(bool)));
            Assert.That(
                _types.Resolve(GameTypes.Name("Artmann.Saves.Tests.Types.Core.Condition`2[[Artmann.Saves.Tests.Types.Core.Key, {asm}],[System.Boolean, mscorlib]], {asm}")),
                Is.EqualTo(typeof(Condition<Key, bool>)));
        }

        // As Type.GetType called from the game's core: a full name without an assembly is found there.
        [Test]
        public void Resolves_A_Full_Name_Without_Assembly_In_The_Short_Name_Assembly()
        {
            Assert.That(_types.Resolve("Artmann.Saves.Tests.Types.Core.STransform"), Is.EqualTo(typeof(STransform)));
            Assert.That(_types.Resolve("Artmann.Saves.Tests.Types.Game.Building"), Is.EqualTo(typeof(Game.Building)));
            Assert.That(_types.Resolve("System.Int32"), Is.EqualTo(typeof(int)));
            Assert.That(
                _types.Resolve("System.Collections.Generic.List`1[[Artmann.Saves.Tests.Types.Game.Building]]"),
                Is.EqualTo(typeof(List<Game.Building>)));
        }

        [Test]
        public void Finds_Only_The_Allowed_Generics()
        {
            Assert.That(_types.FindAllowedGeneric("System.Collections.Generic.List`1"), Is.EqualTo(typeof(List<>)));
            Assert.That(_types.FindAllowedGeneric("System.ValueTuple`3"), Is.EqualTo(typeof(ValueTuple<,,>)));
            Assert.That(_types.FindAllowedGeneric("System.Collections.Generic.LinkedList`1"), Is.Null);
            Assert.That(_types.FindAllowedGeneric(null), Is.Null);
        }
    }
}
