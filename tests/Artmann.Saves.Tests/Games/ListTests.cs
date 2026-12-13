using System.Text;

namespace Artmann.Saves.Tests;

// Slots sit at Root / group / name; listing reads their metadata and hides test saves outside tests.
public class ListTests
{
    [Test]
    public void List_Is_Empty_Without_Saves()
    {
        var harness = new Harness();

        Assert.That(harness.Games.List(), Is.Empty);
        Assert.That(harness.Games.ListAll(), Is.Empty);
    }

    [Test]
    public void Overwriting_A_Save_Keeps_A_Single_Entry()
    {
        var harness = new Harness();

        harness.Games.Save("slot");
        harness.Games.Save("slot");

        Assert.That(harness.Games.List(), Has.Count.EqualTo(1));
    }

    [Test]
    public void Multiple_Saves_Are_Listed()
    {
        var harness = new Harness();

        harness.Games.Save("slot-1");
        harness.Games.Save("slot-2");

        Assert.That(harness.Names(), Is.EquivalentTo(new[] { "slot-1", "slot-2" }));
        Assert.That(harness.Games.List().Select(save => save.Slot), Is.All.StartsWith(Path.Combine(harness.Root, "world")));
    }

    [Test]
    public void ListAll_Returns_Saves_Across_Groups()
    {
        var harness = new Harness();
        harness.Games.Save("save-a");
        harness.Group = "other world";
        harness.Games.Save("save-b");

        Assert.That(harness.Names(), Is.EqualTo(new[] { "save-b" }));
        Assert.That(harness.Games.ListAll().Select(save => save.Name), Is.EquivalentTo(new[] { "save-a", "save-b" }));
    }

    [Test]
    public void The_Slot_Path_Is_Root_Group_And_Name()
    {
        var harness = new Harness();

        Assert.That(harness.Games.SlotPath("slot"), Is.EqualTo(Path.Combine(harness.Root, "world", "slot")));
    }

    [Test]
    public void Without_A_Group_Slots_Sit_Under_The_Root()
    {
        var harness = new Harness(options => options.Group = null);

        harness.Games.Save("slot");

        Assert.That(harness.Games.SlotPath("slot"), Is.EqualTo(Path.Combine(harness.Root, "slot")));
        Assert.That(harness.Names(), Is.EqualTo(new[] { "slot" }));
        Assert.That(harness.Games.ListAll().Select(save => save.Name), Is.EqualTo(new[] { "slot" }));
    }

    [TestCase("")]
    [TestCase(null)]
    public void An_Empty_Group_Name_Becomes_Unknown(string? group)
    {
        var harness = new Harness { Group = group! };

        Assert.That(harness.Games.SlotPath("slot"), Is.EqualTo(Path.Combine(harness.Root, "unknown", "slot")));
    }

    [Test]
    public void Group_And_Name_Are_Sanitized()
    {
        var harness = new Harness { Group = "a/b" };

        Assert.That(harness.Games.SlotPath("c/d."), Is.EqualTo(Path.Combine(harness.Root, "a-b", "c-d")));
    }

    // ".." survives the invalid-char filter and Path.Combine doesn't normalize: the save would land beside the
    // group's folder, invisible to List.
    [Test]
    public void A_Dot_Dot_Name_Stays_A_Listable_Slot()
    {
        var harness = new Harness();

        harness.Games.Save("..");

        Assert.That(harness.Games.List(), Has.Count.EqualTo(1));
    }

    [Test]
    public void Test_Saves_Are_Hidden_And_Refused_Outside_Tests()
    {
        var harness = new Harness { IsTest = true };
        harness.Games.Save("test-save");
        var slot = harness.Games.SlotPath("test-save");
        harness.IsTest = false;

        Assert.That(harness.Games.List(), Is.Empty);
        Assert.That(harness.Games.ListAll(), Is.Empty);
        Assert.That(harness.Games.ListDates(), Is.Empty);
        Assert.That(harness.Games.LoadFromPath(slot).Within(), Is.False);
        Assert.That(harness.Source.Restores, Is.Zero);
        Assert.That(harness.Warnings, Has.Some.Contains("test save"));
    }

    [Test]
    public void Test_Saves_Are_Listed_And_Loaded_In_Tests()
    {
        var harness = new Harness { IsTest = true };

        harness.Games.Save("test-save");

        Assert.That(harness.Names(), Is.EqualTo(new[] { "test-save" }));
        Assert.That(harness.Games.Load("test-save").Within(), Is.True);
    }

    // metadata.json as Erdenstone writes it today.
    [Test]
    public void Existing_Metadata_Files_Still_Read()
    {
        var harness = new Harness();
        var slot = harness.Games.SlotPath("old");
        harness.Store.Put(slot, FakeSource.File, Encoding.UTF8.GetBytes("old world"));
        harness.Store.PutExtra(slot, "metadata.json", Encoding.UTF8.GetBytes(
            "﻿{\"expeditionName\":\"Hollow\",\"savedAt\":\"2026-03-04T05:06:07.0000000+01:00\",\"version\":\"0.9\"," +
            "\"playtime\":42.5,\"daysElapsed\":0,\"isTest\":false,\"mods\":[{\"id\":\"base\",\"version\":\"1\"}]}"));

        var metadata = harness.Games.List().Single().Metadata;

        Assert.That(metadata.ExpeditionName, Is.EqualTo("Hollow"));
        Assert.That(metadata.SavedAt, Is.EqualTo("2026-03-04T05:06:07.0000000+01:00"));
        Assert.That(metadata.Version, Is.EqualTo("0.9"));
        Assert.That(metadata.Playtime, Is.EqualTo(42.5f));
        Assert.That(metadata.IsTest, Is.False);
    }

    [Test]
    public void Unreadable_Metadata_Lists_Without_It()
    {
        var harness = new Harness();
        harness.Games.Save("slot");
        harness.Store.PutExtra(harness.Games.SlotPath("slot"), "metadata.json", Encoding.UTF8.GetBytes("{ not json"));

        var save = harness.Games.List().Single();

        Assert.That(save.Name, Is.EqualTo("slot"));
        Assert.That(save.Metadata, Is.Null);
        Assert.That(harness.Games.ReadMetadata(save.Slot), Is.Null);
    }

    [Test]
    public void ListDates_Gives_Name_And_SavedAt()
    {
        var harness = new Harness();

        harness.Games.Save("slot");

        Assert.That(harness.Games.ListDates(), Is.EqualTo(new[] { ("slot", new DateTime(2026, 1, 1, 12, 1, 0).ToString("o")) }));
    }

    [Test]
    public void Delete_Removes_The_Slot()
    {
        var harness = new Harness();
        harness.Games.Save("slot");

        Assert.That(harness.Games.Delete(harness.Games.ListAll().Single().Slot), Is.True);

        Assert.That(harness.Games.ListAll(), Is.Empty);
    }

    [Test]
    public void Root_Can_Be_Moved_And_Reset()
    {
        var harness = new Harness();
        var elsewhere = Path.Combine(harness.Root, "elsewhere");

        harness.Games.Root = elsewhere;
        harness.Games.Save("slot");

        Assert.That(harness.Games.List().Single().Slot, Is.EqualTo(Path.Combine(elsewhere, "world", "slot")));
        harness.Games.Root = null!;
        Assert.That(harness.Games.Root, Is.EqualTo(harness.Root));
        Assert.That(harness.Games.List(), Is.Empty);
    }

    [Test]
    public void ReadExtra_Gives_An_Extra_File()
    {
        var harness = new Harness(options =>
            options.Extras.Add(new FakeExtra("screenshot.png", _ => Task.FromResult(new byte[] { 9 }))));

        harness.Games.Save("slot");

        Assert.That(harness.Games.ReadExtra(harness.Games.SlotPath("slot"), "screenshot.png"), Is.EqualTo(new byte[] { 9 }));
        Assert.That(harness.Games.ReadExtra(harness.Games.SlotPath("slot"), "missing.png"), Is.Null);
    }

    [TestCase("plain", "plain")]
    [TestCase("..", "unknown")]
    [TestCase(".", "unknown")]
    [TestCase("", "unknown")]
    [TestCase(null, "unknown")]
    [TestCase("name. .", "name")]
    [TestCase("a/b", "a-b")]
    [TestCase(".hidden", ".hidden")]
    public void Sanitize_Makes_One_Safe_Folder_Name(string? name, string expected)
    {
        Assert.That(SlotNames.Sanitize(name!), Is.EqualTo(expected));
    }
}
