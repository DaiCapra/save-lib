using Artmann.Saves.Tests.Types.Core;
using Newtonsoft.Json;

namespace Artmann.Saves.Tests.Types
{
    // A .NET server and an IL2CPP client read each other's saves and join snapshots, so a
    // type name must not name the runtime's own assembly (System.Private.CoreLib, mscorlib).
    [TestFixture]
    public class PortableTypeNameTests
    {
        private const int HostileDepth = 100000;

        private readonly SaveTypes _types = GameTypes.Types;
        private readonly SaveJsonSettings _settings = GameTypes.Settings();

        [Test]
        public void Save_Names_No_Runtime_Assembly()
        {
            var brain = new Brain();
            brain.blackboard.values[Key.HasJob] = true;
            brain.blackboard.values[Key.JobType] = JobType.Haul;
            brain.blackboard.values[Key.Target] = 12UL;
            var data = new EntityData
            {
                components =
                {
                    new STransform(),
                    brain,
                    new List<Condition<Key, bool>> { new Condition<Key, bool>(Key.HasJob, true) },
                    new Dictionary<string, int[]> { { "stack", new[] { 1, 2 } } },
                    (3, true, "x"),
                },
            };

            AssertPortable(JsonConvert.SerializeObject(data, _settings));
        }

        [Test]
        public void Blackboard_Values_Round_Trip()
        {
            var brain = new Brain();
            brain.blackboard.values[Key.HasJob] = true;
            brain.blackboard.values[Key.JobType] = JobType.Construct;
            var data = new EntityData { components = { brain } };

            var json = JsonConvert.SerializeObject(data, _settings);
            AssertPortable(json);

            var restored = JsonConvert.DeserializeObject<EntityData>(json, _settings);
            var restoredBrain = (Brain)restored.components.Find(c => c is Brain);
            Assert.That(restoredBrain.blackboard.values[Key.HasJob], Is.EqualTo(true));
            Assert.That(restoredBrain.blackboard.values[Key.JobType], Is.EqualTo(JobType.Construct));
        }

        [Test]
        public void Generic_Condition_Round_Trips()
        {
            var holder = new ObjectHolder { value = new Condition<Key, bool>(Key.HasJob, true) };

            var json = JsonConvert.SerializeObject(holder, _settings);
            AssertPortable(json);

            var restored = (Condition<Key, bool>)JsonConvert.DeserializeObject<ObjectHolder>(json, _settings).value;
            Assert.That(restored.key, Is.EqualTo(Key.HasJob));
            Assert.That(restored.value, Is.True);
        }

        [TestCase(typeof(bool))]
        [TestCase(typeof(ulong))]
        [TestCase(typeof(float))]
        [TestCase(typeof(string))]
        [TestCase(typeof(decimal))]
        [TestCase(typeof(Guid))]
        [TestCase(typeof(DateTime))]
        [TestCase(typeof(JobType))]
        [TestCase(typeof(STransform))]
        [TestCase(typeof(STransform[]))]
        [TestCase(typeof(int[][]))]
        [TestCase(typeof(int?))]
        [TestCase(typeof(List<ulong>))]
        [TestCase(typeof(Queue<string>))]
        [TestCase(typeof(HashSet<JobType>))]
        [TestCase(typeof(Dictionary<string, List<int>>))]
        [TestCase(typeof((int, bool, string)))]
        [TestCase(typeof(Condition<Key, bool>))]
        [TestCase(typeof(Condition<Key, JobType>))]
        [TestCase(typeof(List<Condition<Key, ulong>>))]
        public void Token_Is_Portable_And_Resolves(Type type)
        {
            var token = _types.ToToken(type);

            AssertPortable(token);
            Assert.That(_types.Resolve(token), Is.EqualTo(type));
        }

        // Newtonsoft cuts a type name at commas and brackets before the binder sees it.
        [TestCase(typeof(List<ulong>))]
        [TestCase(typeof(STransform[]))]
        [TestCase(typeof(Dictionary<string, List<int>>))]
        [TestCase(typeof((int, bool, string)))]
        [TestCase(typeof(Condition<Key, JobType>))]
        public void Object_Property_Round_Trips_Its_Type(Type type)
        {
            var value = type.IsArray
                ? Array.CreateInstance(type.GetElementType(), 1)
                : Activator.CreateInstance(type);

            var json = JsonConvert.SerializeObject(new ObjectHolder { value = value }, _settings);
            AssertPortable(json);

            var restored = JsonConvert.DeserializeObject<ObjectHolder>(json, _settings);
            Assert.That(restored.value, Is.InstanceOf(type));
        }

        // The four kinds found in saves made by the Unity game.
        [TestCase("System.Boolean, mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089", typeof(bool))]
        [TestCase("System.UInt64, mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089", typeof(ulong))]
        [TestCase("Artmann.Saves.Tests.Types.Core.Condition`2[[Artmann.Saves.Tests.Types.Core.Key, {asm}],[System.Boolean, mscorlib]], {asm}", typeof(Condition<Key, bool>))]
        [TestCase("Artmann.Saves.Tests.Types.Core.Condition`2[[Artmann.Saves.Tests.Types.Core.Key, {asm}],[Artmann.Saves.Tests.Types.Core.JobType, {asm}]], {asm}", typeof(Condition<Key, JobType>))]
        public void Unity_Save_Names_Resolve(string name, Type type)
        {
            Assert.That(_types.Resolve(GameTypes.Name(name)), Is.EqualTo(type));
        }

        [TestCase("System.Collections.Generic.List`1<System.IO.FileInfo>")]
        [TestCase("System.IO.FileInfo[]")]
        [TestCase("Artmann.Saves.Tests.Types.Core.NodeController`1<EatNode>")]
        [TestCase("System.Collections.Generic.List`1<FactionService>")]
        public void Unsafe_Token_Is_Refused(string name)
        {
            Assert.That(IsRefused(name), Is.True);

            var json = "{\"value\":{\"$type\":\"" + name + "\"}}";
            Assert.That(() => JsonConvert.DeserializeObject<ObjectHolder>(json, _settings), Throws.Exception);
        }

        [TestCase("System.Collections.Generic.List`1<")]
        [TestCase("System.Collections.Generic.List`1<>")]
        [TestCase("System.Collections.Generic.List`1<System.Int32;System.Int32>")]
        [TestCase("System.Collections.Generic.List`1<System.Int32>>")]
        [TestCase("System.Collections.Generic.Dictionary`2<System.Int32>")]
        [TestCase("System.Nullable`1<System.String>")]
        [TestCase("System.Collections.Generic.List`1")]
        [TestCase("<>")]
        [TestCase("[]")]
        [TestCase("System.Int32[")]
        public void Broken_Token_Is_Refused(string name)
        {
            Assert.That(IsRefused(name), Is.True);
        }

        // A hostile save must not overflow the stack, which would end the process.
        [Test]
        public void Deep_Token_Is_Refused()
        {
            var opened = string.Concat(Enumerable.Repeat("System.Collections.Generic.List`1<", HostileDepth));
            var closed = new string('>', HostileDepth);
            var arrays = string.Concat(Enumerable.Repeat("[]", HostileDepth));

            Assert.That(IsRefused(opened + "System.Int32" + closed), Is.True);
            Assert.That(IsRefused("System.Int32" + arrays), Is.True);
            Assert.That(_types.FromPortableName("System.Int32" + arrays), Is.Null);
        }

        [Test]
        public void Deep_Token_In_Json_Is_Refused()
        {
            var arrays = string.Concat(Enumerable.Repeat("[]", HostileDepth));
            var json = "{\"value\":{\"$type\":\"System.Int32" + arrays + "\"}}";

            var e = Assert.Throws<JsonSerializationException>(() => JsonConvert.DeserializeObject<ObjectHolder>(json, _settings));
            Assert.That(e.InnerException, Is.InstanceOf<JsonSerializationException>()
                .With.Message.EqualTo("Type name too long in a save."));
        }

        // Null, or the policy's own exception. Any other exception fails the test.
        private bool IsRefused(string name)
        {
            try
            {
                return _types.Resolve(name) == null;
            }
            catch (JsonSerializationException)
            {
                return true;
            }
        }

        private static void AssertPortable(string text)
        {
            Assert.That(text, Does.Not.Contain("System.Private"));
            Assert.That(text, Does.Not.Contain("mscorlib"));
            Assert.That(text, Does.Not.Contain("PublicKeyToken"));
        }
    }
}
