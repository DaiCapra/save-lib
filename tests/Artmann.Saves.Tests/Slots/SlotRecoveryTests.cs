using Artmann.Saves;

namespace Artmann.Saves.Tests.Slots
{
    // Each test crafts the folder a crash leaves behind (generation A is the old save, B the new one) and checks that
    // Read gets back a whole generation, or fails cleanly.
    public class SlotRecoveryTests : SlotTestBase
    {
        [Test]
        public void Write_Leaves_Todays_Names_And_Marker_Mid_Transaction()
        {
            // The compatibility pin: saves written by the game before this library must keep loading, and its
            // own mid-write folders must look the same. The swap of terrain.bin fails on a folder in the way, and
            // the error is logged before the rollback, so the log sees the folder mid-transaction.
            var slot = SlotPath();
            string[] names = null;
            string marker = null;
            string save = null;
            var log = new SaveLog
            {
                Error = _ =>
                {
                    names ??= FileNames(slot);
                    marker ??= OnDisk(slot, "save-transaction");
                    save ??= OnDisk(slot, "save.json");
                },
            };
            var store = new SlotStore(Pair, log);
            store.Write(slot, Generation(Pair, "A"), null);
            Directory.CreateDirectory(Path.Combine(slot, "terrain-backup.bin"));

            Assert.That(store.Write(slot, Generation(Pair, "B"), null), Is.False);

            Assert.That(names, Is.EqualTo(new[]
            {
                "save-backup.json", "save-transaction", "save.json", "terrain-backup.bin", "terrain.bin", "terrain.bin.tmp",
            }));
            Assert.That(marker, Is.EqualTo("11"));
            Assert.That(save, Is.EqualTo(Content("B", "save.json")));
            Assert.That(OnDisk(slot, "save.json"), Is.EqualTo(Content("A", "save.json")), "rolled back after the log");
        }

        [Test]
        public void First_Write_Marks_Files_That_Did_Not_Exist()
        {
            var slot = SlotPath();
            string marker = null;
            var store = new SlotStore(Pair, new SaveLog { Error = _ => marker ??= OnDisk(slot, "save-transaction") });
            Directory.CreateDirectory(Path.Combine(slot, "terrain.bin"));

            store.Write(slot, Generation(Pair, "A"), null);

            Assert.That(marker, Is.EqualTo("00"));
            Assert.That(File.Exists(Path.Combine(slot, "save.json")), Is.False);
        }

        [Test]
        public void Read_Recovers_A_Folder_Left_Mid_Write_By_The_Old_Code()
        {
            // Today's code crashed after promoting save.json, with terrain.bin moved to its backup.
            var slot = SlotPath();
            Put(slot, "save-transaction", "11");
            Put(slot, "save.json", Content("B", "save.json"));
            Put(slot, "save-backup.json", Content("A", "save.json"));
            Put(slot, "terrain-backup.bin", Content("A", "terrain.bin"));
            Put(slot, "terrain.bin.tmp", Content("B", "terrain.bin"));
            var store = Store(Pair);

            Assert.That(store.Exists(slot), Is.True);
            Assert.That(Read(store, Pair, slot), Is.EqualTo("A"));
            Assert.That(File.Exists(Path.Combine(slot, "save-transaction")), Is.False);

            Assert.That(store.Write(slot, Generation(Pair, "C"), null), Is.True);
            Assert.That(FileNames(slot), Is.EqualTo(new[] { "save.json", "terrain.bin" }));
            Assert.That(Read(store, Pair, slot), Is.EqualTo("C"));
        }

        [TestCase(0)] // marker published, no moves
        [TestCase(1)] // save moved to backup
        [TestCase(2)] // new save promoted, old terrain still present
        [TestCase(3)] // terrain moved to backup
        [TestCase(4)] // both new files promoted, commit not yet recorded
        public void Interrupted_Transaction_Restores_The_Previous_Pair(int stage)
        {
            var slot = SlotPath();
            CraftCrash(slot, Pair, "11", stage);
            var store = Store(Pair);

            Assert.That(store.Slots(Root), Does.Contain(slot));
            Assert.That(Read(store, Pair, slot), Is.EqualTo("A"));
            Assert.That(OnDisk(slot, "save.json"), Is.EqualTo(Content("A", "save.json")));
            Assert.That(Read(store, Pair, slot), Is.EqualTo("A"), "recovery can be repeated");
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        public void Read_Returns_The_Old_Generation_When_The_Marker_Is_Present(int stage)
        {
            var slot = SlotPath();
            CraftCrash(slot, Three, "111", stage);
            var store = Store(Three);

            Assert.That(store.Exists(slot), Is.True);
            Assert.That(Read(store, Three, slot), Is.EqualTo("A"));
            foreach (var file in Three.Files)
            {
                Assert.That(OnDisk(slot, file), Is.EqualTo(Content("A", file)));
                Assert.That(File.Exists(Path.Combine(slot, Three.BackupName(file))), Is.False);
            }

            Assert.That(File.Exists(Path.Combine(slot, "save-transaction")), Is.False);
            Assert.That(Errors, Is.Empty);
        }

        [TestCase(0)]
        [TestCase(3)]
        [TestCase(6)]
        public void Write_Finishes_An_Interrupted_Transaction_First(int stage)
        {
            var slot = SlotPath();
            CraftCrash(slot, Three, "111", stage);
            var store = Store(Three);

            Assert.That(store.Write(slot, Generation(Three, "C"), null), Is.True);

            Assert.That(Read(store, Three, slot), Is.EqualTo("C"));
            Assert.That(FileNames(slot), Is.EqualTo(new[] { "rooms.bin", "save.json", "terrain.bin" }));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void Interrupted_First_Write_Leaves_No_Save(int promoted)
        {
            var slot = SlotPath();
            Put(slot, "save-transaction", "000");
            for (var i = 0; i < 3; i++)
            {
                var file = Three.Files[i];
                Put(slot, i < promoted ? file : Three.StagedName(file), Content("B", file));
            }

            var store = Store(Three);

            Assert.That(store.Exists(slot), Is.True, "the marker alone counts, as before");
            Assert.That(Read(store, Three, slot), Is.Null);
            Assert.That(store.Exists(slot), Is.False);
            Assert.That(store.Slots(Root), Does.Not.Contain(slot));
            Assert.That(Three.Files.Any(f => File.Exists(Path.Combine(slot, f))), Is.False);
            Assert.That(Errors, Is.Empty);
        }

        [Test]
        public void Interrupted_First_Write_Of_The_Pair_Leaves_No_Save()
        {
            var slot = SlotPath();
            Put(slot, "save-transaction", "00");
            Put(slot, "save.json", Content("B", "save.json"));
            var store = Store(Pair);

            Assert.That(Read(store, Pair, slot), Is.Null);
            Assert.That(store.Slots(Root), Does.Not.Contain(slot));
        }

        [Test]
        public void Read_Restores_Save_From_Its_Backup_When_Terrain_Is_Present()
        {
            // No marker: crash between the two moves of the save.json replace, terrain untouched.
            var slot = SlotPath();
            Put(slot, "save-backup.json", Content("A", "save.json"));
            Put(slot, "terrain.bin", Content("A", "terrain.bin"));
            var store = Store(Pair);

            Assert.That(store.Slots(Root), Does.Contain(slot), "a backup-only slot is listed");
            Assert.That(Read(store, Pair, slot), Is.EqualTo("A"));
        }

        [Test]
        public void Read_Rolls_Back_Both_When_Terrain_Is_Missing()
        {
            // No marker: crash in the terrain replace, save.json already a generation ahead.
            var slot = SlotPath();
            Put(slot, "save.json", Content("B", "save.json"));
            Put(slot, "save-backup.json", Content("A", "save.json"));
            Put(slot, "terrain-backup.bin", Content("A", "terrain.bin"));
            var store = Store(Pair);

            Assert.That(Read(store, Pair, slot), Is.EqualTo("A"));
            Assert.That(FileNames(slot), Is.EqualTo(new[] { "save.json", "terrain.bin" }));
        }

        [Test]
        public void Stale_Terrain_Backup_Does_Not_Replace_Present_Terrain()
        {
            // No marker: crash in the save.json replace while a terrain backup from an older write lingers. The
            // present terrain matches save-backup.json; the terrain backup is a generation older.
            var slot = SlotPath();
            Put(slot, "save-backup.json", Content("B", "save.json"));
            Put(slot, "terrain.bin", Content("B", "terrain.bin"));
            Put(slot, "terrain-backup.bin", Content("A", "terrain.bin"));
            var store = Store(Pair);

            Assert.That(Read(store, Pair, slot), Is.EqualTo("B"));
            Assert.That(OnDisk(slot, "terrain.bin"), Is.EqualTo(Content("B", "terrain.bin")));
        }

        [Test]
        public void Read_Fails_Cleanly_Without_Backups()
        {
            var slot = SlotPath();
            Put(slot, "save.json", Content("A", "save.json"));
            var store = Store(Pair);

            Assert.That(Read(store, Pair, slot), Is.Null);
            Assert.That(Errors.Single(), Does.Contain(slot).And.Contain("terrain.bin"));
            Assert.That(OnDisk(slot, "save.json"), Is.EqualTo(Content("A", "save.json")));
        }

        [Test]
        public void Missing_Last_File_Rolls_Back_Every_File_Before_It()
        {
            var slot = SlotPath();
            Put(slot, "save.json", Content("B", "save.json"));
            Put(slot, "terrain.bin", Content("B", "terrain.bin"));
            foreach (var file in Three.Files)
            {
                Put(slot, Three.BackupName(file), Content("A", file));
            }

            Assert.That(Read(Store(Three), Three, slot), Is.EqualTo("A"));
            Assert.That(FileNames(slot), Is.EqualTo(new[] { "rooms.bin", "save.json", "terrain.bin" }));
        }

        [Test]
        public void Missing_Middle_File_Leaves_The_Files_After_It()
        {
            var slot = SlotPath();
            Put(slot, "save.json", Content("B", "save.json"));
            Put(slot, "save-backup.json", Content("A", "save.json"));
            Put(slot, "terrain-backup.bin", Content("A", "terrain.bin"));
            Put(slot, "rooms.bin", Content("A", "rooms.bin"));
            Put(slot, "rooms-backup.bin", Content("Z", "rooms.bin"));

            Assert.That(Read(Store(Three), Three, slot), Is.EqualTo("A"));
            Assert.That(OnDisk(slot, "rooms.bin"), Is.EqualTo(Content("A", "rooms.bin")));
        }

        [Test]
        public void Missing_First_File_Leaves_Every_Other_File()
        {
            var slot = SlotPath();
            Put(slot, "save-backup.json", Content("A", "save.json"));
            Put(slot, "terrain.bin", Content("A", "terrain.bin"));
            Put(slot, "terrain-backup.bin", Content("Z", "terrain.bin"));
            Put(slot, "rooms.bin", Content("A", "rooms.bin"));
            Put(slot, "rooms-backup.bin", Content("Z", "rooms.bin"));

            Assert.That(Read(Store(Three), Three, slot), Is.EqualTo("A"));
            Assert.That(OnDisk(slot, "terrain.bin"), Is.EqualTo(Content("A", "terrain.bin")));
            Assert.That(OnDisk(slot, "rooms.bin"), Is.EqualTo(Content("A", "rooms.bin")));
        }

        [Test]
        public void Missing_File_Fails_When_A_File_Before_It_Has_No_Backup()
        {
            var slot = SlotPath();
            Put(slot, "save.json", Content("B", "save.json"));
            Put(slot, "terrain-backup.bin", Content("A", "terrain.bin"));
            Put(slot, "rooms.bin", Content("A", "rooms.bin"));

            Assert.That(Read(Store(Three), Three, slot), Is.Null, "B's save with A's terrain must not load");
            Assert.That(OnDisk(slot, "save.json"), Is.EqualTo(Content("B", "save.json")), "nothing moved");
            Assert.That(File.Exists(Path.Combine(slot, "terrain-backup.bin")), Is.True);
        }

        [Test]
        public void Broken_File_Rolls_Back_To_The_Previous_Generation()
        {
            var slot = SlotPath();
            Put(slot, "save.json", "broken");
            Put(slot, "terrain.bin", Content("B", "terrain.bin"));
            Put(slot, "save-backup.json", Content("A", "save.json"));
            Put(slot, "terrain-backup.bin", Content("A", "terrain.bin"));
            var store = Store(Pair);

            Assert.That(Read(store, Pair, slot), Is.EqualTo("A"));
            Assert.That(OnDisk(slot, "save.json"), Is.EqualTo(Content("A", "save.json")));
            Assert.That(OnDisk(slot, "terrain.bin"), Is.EqualTo(Content("A", "terrain.bin")));
            Assert.That(Errors.Single(), Does.Contain(slot).And.Contain("broken"));
        }

        [Test]
        public void Decode_Returning_Null_Rolls_Back_To_The_Previous_Generation()
        {
            var slot = SlotPath();
            Put(slot, "save.json", "null");
            Put(slot, "terrain.bin", Content("B", "terrain.bin"));
            Put(slot, "save-backup.json", Content("A", "save.json"));
            Put(slot, "terrain-backup.bin", Content("A", "terrain.bin"));
            var decode = Decoder(Pair);

            var result = Store(Pair).Read(slot, files => files.Text("save.json") == "null" ? null : decode(files));

            Assert.That(result, Is.EqualTo("A"));
        }

        [Test]
        public void Broken_File_Without_Backups_Reads_Null()
        {
            var slot = SlotPath();
            Put(slot, "save.json", "broken");
            Put(slot, "terrain.bin", Content("A", "terrain.bin"));
            var store = Store(Pair);

            Assert.That(Read(store, Pair, slot), Is.Null);
            Assert.That(OnDisk(slot, "save.json"), Is.EqualTo("broken"));
        }

        [Test]
        public void Broken_File_With_Only_Some_Backups_Reads_Null()
        {
            var slot = SlotPath();
            Put(slot, "save.json", "broken");
            Put(slot, "terrain.bin", Content("A", "terrain.bin"));
            Put(slot, "save-backup.json", Content("A", "save.json"));

            Assert.That(Read(Store(Pair), Pair, slot), Is.Null);
            Assert.That(OnDisk(slot, "terrain.bin"), Is.EqualTo(Content("A", "terrain.bin")));
        }

        [Test]
        public void Broken_Backup_Reads_Null_After_The_Rollback()
        {
            var slot = SlotPath();
            Put(slot, "save.json", "broken");
            Put(slot, "terrain.bin", Content("B", "terrain.bin"));
            Put(slot, "save-backup.json", "broken");
            Put(slot, "terrain-backup.bin", Content("A", "terrain.bin"));

            Assert.That(Read(Store(Pair), Pair, slot), Is.Null);
            Assert.That(Errors, Has.Count.EqualTo(2));
        }

        [TestCase("save.json")]
        [TestCase("terrain.bin")]
        public void Blocked_Rollback_Stays_Marked_And_Retries(string lockedFile)
        {
            if (!OperatingSystem.IsWindows())
            {
                Assert.Ignore("This test uses Windows delete-sharing semantics.");
            }

            var slot = SlotPath();
            Put(slot, "save.json", Content("B", "save.json"));
            Put(slot, "terrain.bin", "broken");
            Put(slot, "save-backup.json", Content("A", "save.json"));
            Put(slot, "terrain-backup.bin", Content("A", "terrain.bin"));
            var store = Store(Pair);

            using (File.Open(Path.Combine(slot, lockedFile), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.That(Read(store, Pair, slot), Is.Null);
                Assert.That(OnDisk(slot, "save-transaction"), Is.EqualTo("11"));
                Assert.That(Read(store, Pair, slot), Is.Null, "a partial rollback must not be loaded");
            }

            Assert.That(Read(store, Pair, slot), Is.EqualTo("A"));
            Assert.That(OnDisk(slot, "save.json"), Is.EqualTo(Content("A", "save.json")));
            Assert.That(File.Exists(Path.Combine(slot, "save-transaction")), Is.False);
        }

        [TestCase("1")]
        [TestCase("111")]
        [TestCase("1x")]
        [TestCase("")]
        public void Invalid_Marker_Reads_Null_And_Touches_Nothing(string marker)
        {
            var slot = SlotPath();
            Put(slot, "save-transaction", marker);
            Put(slot, "save.json", Content("B", "save.json"));
            Put(slot, "save-backup.json", Content("A", "save.json"));
            Put(slot, "terrain.bin", Content("A", "terrain.bin"));
            var store = Store(Pair);

            Assert.That(Read(store, Pair, slot), Is.Null);
            Assert.That(store.Write(slot, Generation(Pair, "C"), null), Is.False);
            Assert.That(Errors, Has.All.Contain(slot).And.All.Contain("marker"));
            Assert.That(FileNames(slot), Is.EqualTo(new[] { "save-backup.json", "save-transaction", "save.json", "terrain.bin" }));
        }

        // Crafts a crash part way through a write from generation A to B. Each file takes two steps, in layout
        // order: the old file moves to its backup, then the staged new file moves into place. The stage is how
        // many steps were done.
        private static void CraftCrash(string slot, SlotLayout layout, string marker, int stage)
        {
            Put(slot, layout.Marker, marker);
            for (var i = 0; i < layout.Files.Count; i++)
            {
                var file = layout.Files[i];
                Put(slot, stage > 2 * i ? layout.BackupName(file) : file, Content("A", file));
                Put(slot, stage > 2 * i + 1 ? file : layout.StagedName(file), Content("B", file));
            }
        }
    }
}
