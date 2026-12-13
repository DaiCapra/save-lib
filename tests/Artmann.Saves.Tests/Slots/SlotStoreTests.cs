using System.IO.Compression;
using System.Text;
using Artmann.Saves;

namespace Artmann.Saves.Tests.Slots
{
    public class SlotStoreTests : SlotTestBase
    {
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void Write_Then_Read_Round_Trips(int count)
        {
            var layout = Layout(count);
            var store = Store(layout);
            var slot = SlotPath();

            Assert.That(store.Write(slot, Generation(layout, "A"), null), Is.True);

            Assert.That(Read(store, layout, slot), Is.EqualTo("A"));
            Assert.That(FileNames(slot), Is.EqualTo(layout.Files.OrderBy(n => n, StringComparer.Ordinal).ToArray()),
                "no backups, staged files or marker are left after a commit");
            Assert.That(Errors, Is.Empty);
        }

        [TestCase(1)]
        [TestCase(3)]
        public void Read_Returns_The_Newest_Generation_After_Several_Writes(int count)
        {
            var layout = Layout(count);
            var store = Store(layout);
            var slot = SlotPath();

            store.Write(slot, Generation(layout, "A"), null);
            store.Write(slot, Generation(layout, "B"), null);
            store.Write(slot, Generation(layout, "C"), null);

            Assert.That(Read(store, layout, slot), Is.EqualTo("C"));
            Assert.That(FileNames(slot), Has.Length.EqualTo(count));
        }

        [Test]
        public void Text_Is_Stored_As_Utf8_Without_A_Byte_Order_Mark()
        {
            var layout = new SlotLayout("save.json");
            var store = Store(layout);
            var slot = SlotPath();
            const string text = "{\"name\":\"Ærdenstøne ✓\"}";

            store.Write(slot, new SlotFiles().Add("save.json", text), null);

            var bytes = File.ReadAllBytes(Path.Combine(slot, "save.json"));
            Assert.That(bytes, Is.EqualTo(new UTF8Encoding(false).GetBytes(text)));
            Assert.That(store.Read(slot, files => files.Text("save.json")), Is.EqualTo(text));
        }

        [Test]
        public void Bytes_Round_Trip_Unchanged()
        {
            var layout = new SlotLayout("save.json", "terrain.bin");
            var store = Store(layout);
            var slot = SlotPath();
            var terrain = Enumerable.Range(0, 1024).Select(i => (byte)(i * 7)).ToArray();

            store.Write(slot, new SlotFiles().Add("save.json", "{}").Add("terrain.bin", terrain), null);

            Assert.That(File.ReadAllBytes(Path.Combine(slot, "terrain.bin")), Is.EqualTo(terrain));
            Assert.That(store.Read(slot, files => files.Bytes("terrain.bin")), Is.EqualTo(terrain));
        }

        [Test]
        public void Read_Returns_Null_For_A_Missing_Slot()
        {
            var store = Store(Pair);

            Assert.That(Read(store, Pair, SlotPath("nothing")), Is.Null);
            Assert.That(Errors, Is.Empty, "a slot that was never written is not an error");
        }

        [Test]
        public void Read_Returns_Null_For_An_Empty_Folder()
        {
            var store = Store(Pair);
            Directory.CreateDirectory(SlotPath());

            Assert.That(Read(store, Pair, SlotPath()), Is.Null);
            Assert.That(Errors, Is.Empty);
        }

        [Test]
        public void Write_Throws_When_A_Layout_File_Is_Missing()
        {
            var store = Store(Pair);

            Assert.Throws<ArgumentException>(() => store.Write(SlotPath(), new SlotFiles().Add("save.json", "{}"), null));
            Assert.That(Directory.Exists(SlotPath()), Is.False);
        }

        [Test]
        public void Write_Throws_For_A_File_Not_In_The_Layout()
        {
            var store = Store(Pair);
            var files = Generation(Pair, "A").Add("metadata.json", "{}");

            Assert.Throws<ArgumentException>(() => store.Write(SlotPath(), files, null));
        }

        [TestCase("save.json.tmp")]
        [TestCase("terrain.bin.tmp")]
        [TestCase("save-backup.json")]
        [TestCase("terrain-backup.bin")]
        public void Failed_Write_Leaves_The_Old_Generation_Readable(string blocked)
        {
            var store = Store(Pair);
            var slot = SlotPath();
            store.Write(slot, Generation(Pair, "A"), null);

            // A folder where the write must put a file: the cheap stand-in for a full disk or a denied path.
            Directory.CreateDirectory(Path.Combine(slot, blocked));

            Assert.That(store.Write(slot, Generation(Pair, "B"), null), Is.False);

            Assert.That(Read(store, Pair, slot), Is.EqualTo("A"));
            Assert.That(OnDisk(slot, "save.json"), Is.EqualTo(Content("A", "save.json")));
            Assert.That(FileNames(slot), Is.EqualTo(new[] { blocked, "save.json", "terrain.bin" }.OrderBy(n => n, StringComparer.Ordinal)),
                "staged files and the marker are cleaned up");
            Assert.That(Errors, Has.Count.EqualTo(1));
            Assert.That(Errors[0], Does.Contain(slot));
        }

        [Test]
        public void Failed_Write_Names_The_File_It_Could_Not_Stage()
        {
            var store = Store(Pair);
            var slot = SlotPath();
            Directory.CreateDirectory(Path.Combine(slot, "terrain.bin.tmp"));

            store.Write(slot, Generation(Pair, "A"), null);

            Assert.That(Errors.Single(), Does.Contain(slot).And.Contain("'terrain.bin'"));
        }

        [Test]
        public void Failed_First_Write_Leaves_No_Save()
        {
            var store = Store(Pair);
            var slot = SlotPath();
            Directory.CreateDirectory(Path.Combine(slot, "terrain.bin"));

            Assert.That(store.Write(slot, Generation(Pair, "A"), null), Is.False);

            Assert.That(File.Exists(Path.Combine(slot, "save.json")), Is.False);
            Assert.That(store.Exists(slot), Is.False);
            Assert.That(Read(store, Pair, slot), Is.Null);
        }

        [Test]
        public void Write_Returns_False_When_The_Slot_Is_A_File()
        {
            var store = Store(Pair);
            var slot = SlotPath();
            File.WriteAllText(slot, "blocker");

            Assert.That(store.Write(slot, Generation(Pair, "A"), null), Is.False);
            Assert.That(Errors.Single(), Does.Contain(slot));
        }

        [Test]
        public void Write_Recovers_After_A_Failed_Write()
        {
            var store = Store(Pair);
            var slot = SlotPath();
            store.Write(slot, Generation(Pair, "A"), null);
            var blocker = Path.Combine(slot, "terrain-backup.bin");
            Directory.CreateDirectory(blocker);
            store.Write(slot, Generation(Pair, "B"), null);
            Directory.Delete(blocker);

            Assert.That(store.Write(slot, Generation(Pair, "C"), null), Is.True);
            Assert.That(Read(store, Pair, slot), Is.EqualTo("C"));
        }

        [Test]
        public void Writes_From_Many_Threads_Leave_One_Whole_Generation()
        {
            var store = Store(Three);
            var slot = SlotPath();

            var results = new bool[16];
            Parallel.For(0, results.Length, i => results[i] = store.Write(slot, Generation(Three, $"G{i}"), null));

            Assert.That(results, Is.All.True);
            Assert.That(Read(store, Three, slot), Does.Not.Contain("+"));
            Assert.That(FileNames(slot), Has.Length.EqualTo(3));
        }

        [Test]
        public void Transforms_Encode_On_Disk_And_Decode_On_Read()
        {
            var layout = new SlotLayout("save.json", "terrain.bin")
                .Transform("save.json", Zip, Unzip)
                .Transform("terrain.bin", Xor, Xor)
                .Transform("screenshot.png", Xor, Xor);
            var store = Store(layout);
            var slot = SlotPath();
            var terrain = new byte[] { 1, 2, 3, 4 };
            var screenshot = new byte[] { 9, 8, 7 };

            store.Write(slot,
                new SlotFiles().Add("save.json", "{\"a\":1}").Add("terrain.bin", terrain),
                new SlotFiles().Add("screenshot.png", screenshot));

            Assert.That(File.ReadAllBytes(Path.Combine(slot, "terrain.bin")), Is.EqualTo(Xor(terrain)));
            Assert.That(File.ReadAllBytes(Path.Combine(slot, "screenshot.png")), Is.EqualTo(Xor(screenshot)));
            Assert.That(Unzip(File.ReadAllBytes(Path.Combine(slot, "save.json"))), Is.EqualTo(Encoding.UTF8.GetBytes("{\"a\":1}")));

            var read = store.Read(slot, files => files);
            Assert.That(read.Text("save.json"), Is.EqualTo("{\"a\":1}"));
            Assert.That(read.Bytes("terrain.bin"), Is.EqualTo(terrain));
            Assert.That(store.ReadExtra(slot, "screenshot.png"), Is.EqualTo(screenshot));
        }

        [Test]
        public void Failing_Encode_Fails_The_Write_And_Leaves_The_Slot()
        {
            var layout = new SlotLayout("save.json").Transform("save.json", _ => throw new InvalidOperationException("no"), b => b);
            var store = Store(layout);

            Assert.That(store.Write(SlotPath(), new SlotFiles().Add("save.json", "{}"), null), Is.False);
            Assert.That(Directory.Exists(SlotPath()), Is.False);
            Assert.That(Errors.Single(), Does.Contain("no"));
        }

        [Test]
        public void Transform_That_Fails_To_Decode_Rolls_Back_Like_A_Broken_File()
        {
            var layout = new SlotLayout("save.json").Transform("save.json", b => b,
                b => Encoding.UTF8.GetString(b) == "B:save.json" ? throw new InvalidDataException("bad") : b);
            var store = Store(layout);
            var slot = SlotPath();
            Put(slot, "save.json", "B:save.json");
            Put(slot, "save-backup.json", "A:save.json");

            Assert.That(Read(store, layout, slot), Is.EqualTo("A"));
        }

        [Test]
        public void Extras_Are_Written_Beside_The_Files()
        {
            var store = Store(Pair);
            var slot = SlotPath();

            store.Write(slot, Generation(Pair, "A"),
                new SlotFiles().Add("metadata.json", "{\"v\":1}").Add("screenshot.png", new byte[] { 1, 2 }));

            Assert.That(OnDisk(slot, "metadata.json"), Is.EqualTo("{\"v\":1}"));
            Assert.That(store.ReadExtra(slot, "screenshot.png"), Is.EqualTo(new byte[] { 1, 2 }));
        }

        [Test]
        public void Empty_Extras_Are_Skipped()
        {
            var store = Store(Pair);
            var slot = SlotPath();

            Assert.That(store.Write(slot, Generation(Pair, "A"),
                new SlotFiles().Add("metadata.json", "").Add("screenshot.png", Array.Empty<byte>())), Is.True);

            Assert.That(File.Exists(Path.Combine(slot, "metadata.json")), Is.False);
            Assert.That(File.Exists(Path.Combine(slot, "screenshot.png")), Is.False);
        }

        [Test]
        public void Empty_Extra_Leaves_The_Previous_One()
        {
            var store = Store(Pair);
            var slot = SlotPath();
            store.Write(slot, Generation(Pair, "A"), new SlotFiles().Add("screenshot.png", new byte[] { 1 }));

            store.Write(slot, Generation(Pair, "B"), new SlotFiles().Add("screenshot.png", Array.Empty<byte>()));

            Assert.That(store.ReadExtra(slot, "screenshot.png"), Is.EqualTo(new byte[] { 1 }));
        }

        [Test]
        public void Failing_Extra_Does_Not_Fail_The_Write()
        {
            var store = Store(Pair);
            var slot = SlotPath();
            Directory.CreateDirectory(Path.Combine(slot, "screenshot.png"));

            var written = store.Write(slot, Generation(Pair, "A"),
                new SlotFiles().Add("screenshot.png", new byte[] { 1 }).Add("metadata.json", "{}"));

            Assert.That(written, Is.True);
            Assert.That(Read(store, Pair, slot), Is.EqualTo("A"));
            Assert.That(OnDisk(slot, "metadata.json"), Is.EqualTo("{}"), "the other extras are still written");
            Assert.That(Errors, Is.Empty);
            Assert.That(Warnings.Single(), Does.Contain("screenshot.png").And.Contain(slot));
        }

        [Test]
        public void Extra_Named_Like_A_Slot_File_Is_Skipped()
        {
            var store = Store(Pair);
            var slot = SlotPath();

            store.Write(slot, Generation(Pair, "A"), new SlotFiles().Add("save.json", "oops").Add("save-transaction", "1"));

            Assert.That(Read(store, Pair, slot), Is.EqualTo("A"));
            Assert.That(File.Exists(Path.Combine(slot, "save-transaction")), Is.False);
            Assert.That(Warnings, Has.Count.EqualTo(2));
        }

        [Test]
        public void ReadExtra_Returns_Null_When_Missing()
        {
            var store = Store(Pair);
            var slot = SlotPath();
            store.Write(slot, Generation(Pair, "A"), null);

            Assert.That(store.ReadExtra(slot, "screenshot.png"), Is.Null);
            Assert.That(store.ReadExtra(SlotPath("nothing"), "screenshot.png"), Is.Null);
            Assert.That(Warnings, Is.Empty);
        }

        [Test]
        public void Delete_Removes_The_Slot_Folder()
        {
            var store = Store(Pair);
            var slot = SlotPath();
            store.Write(slot, Generation(Pair, "A"), new SlotFiles().Add("screenshot.png", new byte[] { 1 }));

            Assert.That(store.Delete(slot), Is.True);

            Assert.That(Directory.Exists(slot), Is.False);
            Assert.That(store.Exists(slot), Is.False);
        }

        [Test]
        public void Delete_Is_True_For_A_Missing_Slot()
        {
            Assert.That(Store(Pair).Delete(SlotPath("nothing")), Is.True);
        }

        [Test]
        public void Slots_Lists_Only_Folders_Holding_A_Save()
        {
            var store = Store(Pair);
            store.Write(SlotPath("one"), Generation(Pair, "A"), null);
            store.Write(SlotPath("two"), Generation(Pair, "A"), null);
            Directory.CreateDirectory(SlotPath("empty"));
            Put(SlotPath("terrain-only"), "terrain.bin", "A:terrain.bin");
            File.WriteAllText(SlotPath("file.txt"), "not a folder");

            Assert.That(store.Slots(Root), Is.EquivalentTo(new[] { SlotPath("one"), SlotPath("two") }));
            Assert.That(store.Groups(Root), Is.EquivalentTo(new[] { SlotPath("one"), SlotPath("two"), SlotPath("empty"), SlotPath("terrain-only") }));
        }

        [Test]
        public void Slots_And_Groups_Are_Empty_For_A_Missing_Parent()
        {
            var store = Store(Pair);

            Assert.That(store.Slots(Path.Combine(Root, "nothing")), Is.Empty);
            Assert.That(store.Groups(Path.Combine(Root, "nothing")), Is.Empty);
            Assert.That(Errors, Is.Empty);
        }

        [TestCase("save.json", true)]
        [TestCase("save-backup.json", true)]
        [TestCase("save-transaction", true)]
        [TestCase("terrain.bin", false)]
        [TestCase("terrain-backup.bin", false)]
        [TestCase("screenshot.png", false)]
        public void Exists_Looks_At_The_First_File_Its_Backup_And_The_Marker(string file, bool exists)
        {
            var slot = SlotPath();
            Put(slot, file, "x");

            Assert.That(Store(Pair).Exists(slot), Is.EqualTo(exists));
        }

        [Test]
        public void Exists_Is_False_For_A_Missing_Folder()
        {
            Assert.That(Store(Pair).Exists(SlotPath("nothing")), Is.False);
        }

        private static byte[] Xor(byte[] bytes)
        {
            return bytes.Select(b => (byte)(b ^ 0x5A)).ToArray();
        }

        private static byte[] Zip(byte[] bytes)
        {
            using var output = new MemoryStream();
            using (var zip = new GZipStream(output, CompressionLevel.Fastest))
            {
                zip.Write(bytes, 0, bytes.Length);
            }

            return output.ToArray();
        }

        private static byte[] Unzip(byte[] bytes)
        {
            using var zip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
            using var output = new MemoryStream();
            zip.CopyTo(output);
            return output.ToArray();
        }
    }
}
