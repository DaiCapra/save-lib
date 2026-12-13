using System.Text;
using Artmann.Saves;

namespace Artmann.Saves.Tests.Slots
{
    // A temp folder per test. Content is "<generation>:<file>", so a read tells which generation each file is from.
    public abstract class SlotTestBase
    {
        protected static readonly SlotLayout Pair = new SlotLayout("save.json", "terrain.bin");
        protected static readonly SlotLayout Three = new SlotLayout("save.json", "terrain.bin", "rooms.bin");

        protected string Root { get; private set; }
        protected List<string> Errors { get; } = new List<string>();
        protected List<string> Warnings { get; } = new List<string>();

        [SetUp]
        public void CreateRoot()
        {
            Root = Path.Combine(Path.GetTempPath(), $"artmann-saves-slots-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Root);
            Errors.Clear();
            Warnings.Clear();
        }

        [TearDown]
        public void DeleteRoot()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }

        protected string SlotPath(string name = "slot")
        {
            return Path.Combine(Root, name);
        }

        protected SlotStore Store(SlotLayout layout)
        {
            var log = new SaveLog { Error = Errors.Add, Warning = Warnings.Add };
            return new SlotStore(layout, log);
        }

        protected static SlotLayout Layout(int files)
        {
            return new SlotLayout(Three.Files.Take(files).ToArray());
        }

        protected static SlotFiles Generation(SlotLayout layout, string generation)
        {
            var files = new SlotFiles();
            foreach (var name in layout.Files)
            {
                files.Add(name, Content(generation, name));
            }

            return files;
        }

        protected static string Content(string generation, string file)
        {
            return $"{generation}:{file}";
        }

        // The generation every file is from, "A+B" when they differ. Content "broken" throws, as a corrupt file would.
        protected static Func<SlotFiles, string> Decoder(SlotLayout layout)
        {
            return files => string.Join("+", layout.Files.Select(name =>
            {
                var text = files.Text(name);
                if (text == "broken")
                {
                    throw new InvalidDataException($"'{name}' is broken.");
                }

                return text.Split(':')[0];
            }).Distinct());
        }

        protected static string Read(SlotStore store, SlotLayout layout, string slot)
        {
            return store.Read(slot, Decoder(layout));
        }

        // Writes one file of the slot by hand, as a crash would have left it.
        protected static void Put(string slot, string file, string content)
        {
            Directory.CreateDirectory(slot);
            File.WriteAllText(Path.Combine(slot, file), content, new UTF8Encoding(false));
        }

        protected static string OnDisk(string slot, string file)
        {
            return File.ReadAllText(Path.Combine(slot, file));
        }

        protected static string[] FileNames(string slot)
        {
            return Directory.GetFileSystemEntries(slot).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray()!;
        }
    }
}
