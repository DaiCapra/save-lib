using Newtonsoft.Json.Linq;

namespace Artmann.Saves.Tests;

// The pipeline over the default SlotStore, in a real temp folder.
public class OnDiskTests
{
    private string _root = null!;

    [SetUp]
    public void MakeRoot()
    {
        _root = Path.Combine(Path.GetTempPath(), $"artmann-saves-games-disk-{Guid.NewGuid():N}");
    }

    [TearDown]
    public void RemoveRoot()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class World
    {
        public Dictionary<string, int> State = new();
    }

    [Test]
    public async Task The_Five_Line_Case_Saves_And_Loads()
    {
        var world = new World { State = { ["gold"] = 12 } };

        var saves = SaveGames.Json(_root, () => world.State, state => world.State = state);
        Assert.That(await saves.SaveAsync("slot-1"), Is.True);
        world.State = new Dictionary<string, int>();
        Assert.That(await saves.Load("slot-1"), Is.True);

        Assert.That(world.State["gold"], Is.EqualTo(12));
        Assert.That(File.Exists(Path.Combine(_root, "slot-1", "save.json")), Is.True);
        Assert.That(JObject.Parse(File.ReadAllText(Path.Combine(_root, "slot-1", "metadata.json")))["savedAt"], Is.Not.Null);
    }

    [Test]
    public void Groups_List_Extras_And_Delete_Work_On_Disk()
    {
        var group = "First World";
        var source = new FakeSource { World = "first" };
        var games = new SaveGames<FakeState, FakeMeta>(source, new SaveOptions
        {
            Root = _root,
            Group = () => group,
            Layout = new SlotLayout(FakeSource.File),
            Extras = { new FakeExtra("screenshot.png", _ => Task.FromResult(new byte[] { 1, 2 })) },
        });

        Assert.That(games.Save("a"), Is.True);
        group = "Second World";
        source.World = "second";
        Assert.That(games.SaveAsync("b").Within(), Is.True);

        Assert.That(games.List().Select(save => save.Name), Is.EqualTo(new[] { "b" }));
        Assert.That(games.ListAll().Select(save => save.Name), Is.EquivalentTo(new[] { "a", "b" }));
        var a = games.ListAll().Single(save => save.Name == "a");
        Assert.That(a.Slot, Is.EqualTo(Path.Combine(_root, "First World", "a")));
        Assert.That(a.Metadata.ExpeditionName, Is.EqualTo("fake"));
        Assert.That(games.ReadExtra(a.Slot, "screenshot.png"), Is.EqualTo(new byte[] { 1, 2 }));

        Assert.That(games.LoadFromPath(a.Slot).Within(), Is.True);
        Assert.That(source.World, Is.EqualTo("first"));

        Assert.That(games.Delete(a.Slot), Is.True);
        Assert.That(games.ListAll().Select(save => save.Name), Is.EqualTo(new[] { "b" }));
        Assert.That(games.Load("missing").Within(), Is.False);
    }

    // Occupying the root with a file makes every folder create fail: a stand-in for a full or locked disk.
    [Test]
    public void A_Blocked_Root_Fails_The_Save()
    {
        File.WriteAllText(_root, "blocker");
        try
        {
            var saves = SaveGames.Json(_root, () => 1, _ => { });

            Assert.That(saves.Save("blocked"), Is.False);
            Assert.That(saves.Queue.Failed, Is.EqualTo(1));
        }
        finally
        {
            File.Delete(_root);
        }
    }
}
