using Artmann.Saves.Tests.Types.Core;
using Newtonsoft.Json;

namespace Artmann.Saves.Tests.Types
{
    [TestFixture]
    public class SaveTypesOptionsTests
    {
        // Tokens are the save format: these must never change for a given configuration.
        [Test]
        public void Tokens_Stay_The_Same()
        {
            var types = GameTypes.Types;
            var game = GameTypes.AssemblyName;

            Assert.That(types.ToToken(typeof(STransform)), Is.EqualTo("STransform"));
            Assert.That(types.ToToken(typeof(Brain.Mood)), Is.EqualTo("Mood"));
            Assert.That(types.ToToken(typeof(Core.Alpha.Twin)), Is.EqualTo("Artmann.Saves.Tests.Types.Core.Alpha.Twin"));
            Assert.That(types.ToToken(typeof(bool)), Is.EqualTo("System.Boolean"));
            Assert.That(types.ToToken(typeof(STransform[])), Is.EqualTo("STransform[]"));
            Assert.That(types.ToToken(typeof(int[][])), Is.EqualTo("System.Int32[][]"));
            Assert.That(types.ToToken(typeof(int?)), Is.EqualTo("System.Nullable`1<System.Int32>"));
            Assert.That(types.ToToken(typeof(Dictionary<string, List<int>>)),
                Is.EqualTo("System.Collections.Generic.Dictionary`2<System.String;System.Collections.Generic.List`1<System.Int32>>"));
            Assert.That(types.ToToken(typeof((int, bool, string))),
                Is.EqualTo("System.ValueTuple`3<System.Int32;System.Boolean;System.String>"));
            Assert.That(types.ToToken(typeof(Condition<Key, bool>)),
                Is.EqualTo("Artmann.Saves.Tests.Types.Core.Condition`2<Key;System.Boolean>"));

            // A generic anywhere in a short-name assembly gets a portable name, whatever its namespace.
            Assert.That(types.ToToken(typeof(Game.Pair<int, STransform>)),
                Is.EqualTo("Artmann.Saves.Tests.Types.Game.Pair`2<System.Int32;STransform>"));

            // No portable name: the full assembly-qualified name, version included. (The binder writes
            // Newtonsoft's shorter "Type, Assembly" instead; see SaveTypeBinderTests.)
            Assert.That(types.ToToken(typeof(Game.Building)), Is.EqualTo(typeof(Game.Building).AssemblyQualifiedName));
            Assert.That(types.ToToken(typeof(Game.Building)), Does.StartWith("Artmann.Saves.Tests.Types.Game.Building, " + game + ", Version="));
            Assert.That(types.ToToken(typeof(DayOfWeek)), Is.EqualTo(typeof(DayOfWeek).AssemblyQualifiedName));
            Assert.That(types.ToToken(typeof(int[,])), Is.EqualTo(typeof(int[,]).AssemblyQualifiedName));
            Assert.That(types.ToToken(typeof(List<Game.Building>)), Is.EqualTo(typeof(List<Game.Building>).AssemblyQualifiedName));
            Assert.That(types.ToPortableName(typeof(Game.Building)), Is.Null);
        }

        [Test]
        public void Untrusted_Assembly_Types_Are_Refused()
        {
            var types = new SaveTypes(new SaveTypesOptions());

            Assert.That(types.IsAllowed(typeof(Game.Building)), Is.False);
            Assert.That(types.IsAllowed(typeof(List<int>)), Is.True);
            Assert.That(types.ToShortToken(typeof(STransform)), Is.Null);
            Assert.Throws<JsonSerializationException>(() => types.Resolve(typeof(Game.Building).AssemblyQualifiedName));
        }

        [Test]
        public void Trusts_An_Assembly_By_Name()
        {
            var types = new SaveTypes(new SaveTypesOptions { TrustedAssemblyNames = { GameTypes.AssemblyName } });

            Assert.That(types.IsAllowed(typeof(Game.Building)), Is.True);
            Assert.That(types.Resolve(typeof(Game.Building).AssemblyQualifiedName), Is.EqualTo(typeof(Game.Building)));
            Assert.That(types.IsAllowed(typeof(FileInfo)), Is.False);
        }

        [Test]
        public void Trusts_An_Assembly_By_Reference()
        {
            var types = new SaveTypes(new SaveTypesOptions { TrustedAssemblies = { GameTypes.Assembly } });

            Assert.That(types.IsAllowed(typeof(Game.Building)), Is.True);
            Assert.That(types.ToShortToken(typeof(STransform)), Is.Null);
        }

        // The binder returns short-name types without asking the policy, so their assembly must be trusted.
        [Test]
        public void A_Short_Name_Assembly_Is_Trusted()
        {
            var options = new SaveTypesOptions { ShortNames = { new ShortNameSource(GameTypes.Assembly, GameTypes.CorePrefix) } };
            var types = new SaveTypes(options);

            Assert.That(types.IsAllowed(typeof(STransform)), Is.True);
            Assert.That(types.IsAllowed(typeof(Game.Building)), Is.True);
        }

        [Test]
        public void Never_Data_Types_Are_Refused_And_Get_No_Token()
        {
            var options = GameTypes.Options();
            options.NeverData.Clear();
            var open = new SaveTypes(options);

            Assert.That(open.IsData(typeof(FactionService)), Is.True);
            Assert.That(open.ToShortToken(typeof(FactionService)), Is.EqualTo("FactionService"));
            Assert.That(GameTypes.Types.IsData(typeof(FactionService)), Is.False);
            Assert.That(GameTypes.Types.IsData(typeof(IService)), Is.False);
            Assert.That(GameTypes.Types.ToShortToken(typeof(FactionService)), Is.Null);
            Assert.Throws<JsonSerializationException>(() => GameTypes.Types.Resolve(typeof(FactionService).AssemblyQualifiedName));
        }

        [Test]
        public void Delegates_And_Unity_Objects_Are_Never_Data_Without_Options()
        {
            var types = new SaveTypes(new SaveTypesOptions());

            Assert.That(types.IsData(typeof(Callback)), Is.False);
            Assert.That(types.IsData(typeof(Action)), Is.False);
            Assert.That(types.IsData(typeof(SpriteAsset)), Is.False);
            Assert.That(types.IsData(typeof(STransform)), Is.True);
        }

        [Test]
        public void Allows_An_Extra_Generic()
        {
            var options = GameTypes.Options();
            options.AllowedGenerics.Add(typeof(LinkedList<>));
            var types = new SaveTypes(options);
            var settings = GameTypes.Settings(types);
            const string name = "System.Collections.Generic.LinkedList`1<STransform>";

            Assert.That(GameTypes.Types.IsAllowed(typeof(LinkedList<STransform>)), Is.False);
            Assert.That(types.IsAllowed(typeof(LinkedList<STransform>)), Is.True);
            Assert.That(types.IsAllowed(typeof(LinkedList<FileInfo>)), Is.False);
            Assert.That(types.FindAllowedGeneric("System.Collections.Generic.LinkedList`1"), Is.EqualTo(typeof(LinkedList<>)));
            Assert.That(types.ToToken(typeof(LinkedList<STransform>)), Is.EqualTo(name));
            Assert.That(types.Resolve(name), Is.EqualTo(typeof(LinkedList<STransform>)));
            Assert.Throws<JsonSerializationException>(() => GameTypes.Types.Resolve(typeof(LinkedList<STransform>).AssemblyQualifiedName));

            var holder = new ObjectHolder { value = new LinkedList<STransform>(new[] { new STransform { x = 5 } }) };
            var json = JsonConvert.SerializeObject(holder, settings);
            Assert.That(json, Does.Contain("\"$type\": \"" + name + "\""));
            var restored = (LinkedList<STransform>)JsonConvert.DeserializeObject<ObjectHolder>(json, settings).value;
            Assert.That(restored.First.Value.x, Is.EqualTo(5));
        }

        [Test]
        public void Refuses_An_Allowed_Generic_That_Is_Not_A_Definition()
        {
            var options = new SaveTypesOptions { AllowedGenerics = { typeof(LinkedList<int>) } };

            Assert.Throws<ArgumentException>(() => new SaveTypes(options));
        }

        [Test]
        public void Refuses_Null_Options()
        {
            Assert.Throws<ArgumentNullException>(() => new SaveTypes(null));
            Assert.Throws<ArgumentException>(() => new SaveTypes(new SaveTypesOptions { TrustedAssemblies = { null } }));
            Assert.Throws<ArgumentException>(() => new SaveTypes(new SaveTypesOptions { ShortNames = { null } }));
            Assert.Throws<ArgumentNullException>(() => new SaveTypeBinder(null));
            Assert.Throws<ArgumentNullException>(() => new SaveJsonSettings(null));
        }

        // Simple names are unique across all sources: a name taken in two sources is written in full in both.
        [Test]
        public void A_Second_Short_Name_Source_Shares_The_Collision_Rule()
        {
            var options = GameTypes.Options();
            options.ShortNames.Add(new ShortNameSource(GameTypes.Assembly, "Artmann.Saves.Tests.Types.Extra"));
            var types = new SaveTypes(options);

            Assert.That(types.ToShortToken(typeof(Extra.Gadget)), Is.EqualTo("Gadget"));
            Assert.That(types.FromShortToken("Gadget"), Is.EqualTo(typeof(Extra.Gadget)));
            Assert.That(types.ToShortToken(typeof(STransform)), Is.EqualTo("STransform"));
            Assert.That(types.ToShortToken(typeof(Identifier)), Is.EqualTo("Artmann.Saves.Tests.Types.Core.Identifier"));
            Assert.That(types.ToShortToken(typeof(Extra.Identifier)), Is.EqualTo("Artmann.Saves.Tests.Types.Extra.Identifier"));
            Assert.That(types.FromShortToken("Identifier"), Is.Null);

            Assert.That(GameTypes.Types.ToShortToken(typeof(Identifier)), Is.EqualTo("Identifier"));
            Assert.That(GameTypes.Types.ToShortToken(typeof(Extra.Gadget)), Is.Null);
        }

        [Test]
        public void Overlapping_Sources_Count_A_Type_Once()
        {
            var options = GameTypes.Options();
            options.ShortNames.Add(new ShortNameSource(GameTypes.Assembly, GameTypes.CorePrefix + ".Alpha"));
            var types = new SaveTypes(options);

            Assert.That(types.ToShortToken(typeof(STransform)), Is.EqualTo("STransform"));
            Assert.That(types.ToShortToken(typeof(Core.Alpha.Twin)), Is.EqualTo("Artmann.Saves.Tests.Types.Core.Alpha.Twin"));
        }

        [TestCase("Legacy.Types.Core.STransform, LegacyAssembly")]
        [TestCase("Legacy.Types.Core.Condition`2<Key;System.Boolean>")]
        public void Renames_Let_Old_Names_Load(string oldName)
        {
            var options = GameTypes.Options();
            options.Renames.Add(new TypeNameRename("Legacy.Types", "Artmann.Saves.Tests.Types"));
            options.Renames.Add(new TypeNameRename("LegacyAssembly", GameTypes.AssemblyName));
            var types = new SaveTypes(options);
            var expected = types.Rename(oldName).Contains("Condition") ? typeof(Condition<Key, bool>) : typeof(STransform);

            Assert.That(types.Resolve(oldName), Is.EqualTo(expected));
            Assert.That(GameTypes.Types.Resolve(oldName), Is.Null);

            var json = "{\"value\":{\"$type\":\"" + oldName + "\"}}";
            Assert.That(JsonConvert.DeserializeObject<ObjectHolder>(json, GameTypes.Settings(types)).value, Is.InstanceOf(expected));
            Assert.That(() => JsonConvert.DeserializeObject<ObjectHolder>(json, GameTypes.Settings()), Throws.Exception);
        }

        [Test]
        public void Renames_Still_Check_Every_Type()
        {
            var options = GameTypes.Options();
            options.Renames.Add(new TypeNameRename("Legacy.Types", "Artmann.Saves.Tests.Types"));
            var types = new SaveTypes(options);

            Assert.Throws<JsonSerializationException>(() => types.Resolve("Legacy.Types.Core.FactionService"));
            Assert.Throws<JsonSerializationException>(() => types.Resolve(typeof(FileInfo).AssemblyQualifiedName));
        }

        [Test]
        public void Later_Option_Changes_Do_Not_Reach_A_Built_Instance()
        {
            var options = GameTypes.Options();
            var types = new SaveTypes(options);
            options.NeverData.Clear();
            options.TrustedAssemblies.Clear();
            options.ShortNames.Clear();
            options.AllowedGenerics.Add(typeof(LinkedList<>));

            Assert.That(types.IsData(typeof(FactionService)), Is.False);
            Assert.That(types.ToShortToken(typeof(STransform)), Is.EqualTo("STransform"));
            Assert.That(types.IsAllowed(typeof(LinkedList<int>)), Is.False);
        }

        [Test]
        public void Reads_From_Many_Threads_Agree()
        {
            var types = new SaveTypes(GameTypes.Options());
            var settings = GameTypes.Settings(types);
            var samples = new[]
            {
                typeof(STransform), typeof(Brain.Mood), typeof(Core.Beta.Twin), typeof(int?), typeof(STransform[]),
                typeof(Dictionary<string, List<int>>), typeof(Condition<Key, JobType>), typeof(Game.Building),
                typeof((int, bool, string)), typeof(List<Condition<Key, ulong>>),
            };
            var expected = samples.Select(t => types.ToToken(t)).ToArray();
            var holder = new ObjectHolder { value = new List<Condition<Key, bool>> { new Condition<Key, bool>(Key.HasJob, true) } };
            var json = JsonConvert.SerializeObject(holder, settings);
            var failures = 0;

            Parallel.For(0, 2000, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
            {
                var index = i % samples.Length;
                var token = types.ToToken(samples[index]);
                var ok = token == expected[index] &&
                         types.Resolve(token) == samples[index] &&
                         types.IsAllowed(samples[index]) &&
                         JsonConvert.SerializeObject(holder, settings) == json &&
                         JsonConvert.DeserializeObject<ObjectHolder>(json, settings).value is List<Condition<Key, bool>>;
                if (!ok)
                {
                    Interlocked.Increment(ref failures);
                }
            });

            Assert.That(failures, Is.Zero);
        }
    }
}
