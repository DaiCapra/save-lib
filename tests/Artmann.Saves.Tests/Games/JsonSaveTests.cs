namespace Artmann.Saves.Tests;

// The simple case from the plan: a folder and two functions.
public class JsonSaveTests
{
    private sealed class World
    {
        public State State = new();
    }

    private sealed class State
    {
        public int Gold;
        public List<string> Names = new();
    }

    [Test]
    public async Task The_Five_Line_Case_Saves_And_Loads()
    {
        var world = new World { State = { Gold = 12, Names = { "Ada" } } };
        var options = new SaveOptions { Store = new InMemorySlotStore() };

        var saves = SaveGames.Json("saves", () => world.State, state => world.State = state, options);
        Assert.That(await saves.SaveAsync("slot-1"), Is.True);
        world.State = new State();
        Assert.That(await saves.Load("slot-1"), Is.True);

        Assert.That(world.State.Gold, Is.EqualTo(12));
        Assert.That(world.State.Names, Is.EqualTo(new[] { "Ada" }));
    }

    [Test]
    public void Json_Writes_One_Save_File_And_Metadata()
    {
        var store = new InMemorySlotStore();
        var saves = SaveGames.Json("saves", () => new State { Gold = 3 }, _ => { }, new SaveOptions { Store = store, Version = "2" });

        saves.Save("slot");

        var write = store.Writes.Single();
        Assert.That(write.Files.Keys, Is.EqualTo(new[] { JsonSaveSource<State>.File }));
        Assert.That(store.Text(write.Slot, "save.json"), Does.Contain("\"Gold\":3"));
        Assert.That(saves.List().Single().Metadata.Version, Is.EqualTo("2"));
    }

    [Test]
    public void Json_Does_Not_Change_The_Options_It_Was_Given()
    {
        var options = new SaveOptions { Root = "other", Store = new InMemorySlotStore() };

        var saves = SaveGames.Json("saves", () => 1, _ => { }, options);

        Assert.That(saves.Root, Is.EqualTo("saves"));
        Assert.That(options.Root, Is.EqualTo("other"));
        Assert.That(options.Layout, Is.Null);
    }

    [Test]
    public void Json_Loads_A_Value_Type_State()
    {
        var value = 5;
        var saves = SaveGames.Json("saves", () => value, state => value = state, new SaveOptions { Store = new InMemorySlotStore() });

        saves.Save("slot");
        value = 0;

        Assert.That(saves.Load("slot").Within(), Is.True);
        Assert.That(value, Is.EqualTo(5));
    }

    [Test]
    public void Json_Refuses_A_Broken_File()
    {
        var store = new InMemorySlotStore();
        var state = new State { Gold = 1 };
        var saves = SaveGames.Json("saves", () => state, loaded => state = loaded, new SaveOptions { Store = store });
        saves.Save("slot");
        store.Put(saves.SlotPath("slot"), "save.json", "{\"Gold\": "u8.ToArray());

        Assert.That(saves.Load("slot").Within(), Is.False);
        Assert.That(state.Gold, Is.EqualTo(1));
    }

    [Test]
    public void SaveGames_Needs_A_Root_And_A_Layout_Or_Store()
    {
        var source = new FakeSource();

        Assert.Throws<ArgumentException>(() => new SaveGames<FakeState, FakeMeta>(source, new SaveOptions { Store = new InMemorySlotStore() }));
        Assert.Throws<ArgumentException>(() => new SaveGames<FakeState, FakeMeta>(source, new SaveOptions { Root = "saves" }));
    }
}
