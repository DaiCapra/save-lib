namespace Artmann.Saves.Tests;

// The first empty slot, else the oldest: writes cycle 1, 2 .. N, 1 and never land on the newest save.
public class RotatingSlotsTests
{
    private const string Prefix = "quicksave-";

    [Test]
    public void The_First_Empty_Slot_Is_Picked()
    {
        var slots = Over(("quicksave-1", Date(5)), ("quicksave-3", Date(1)));

        Assert.That(slots.Next(Prefix, 3), Is.EqualTo("quicksave-2"));
    }

    [Test]
    public void No_Saves_Picks_Slot_One()
    {
        Assert.That(Over().Next(Prefix, 3), Is.EqualTo("quicksave-1"));
    }

    [Test]
    public void The_Oldest_Slot_Is_Picked_When_All_Are_Full()
    {
        var slots = Over(("quicksave-1", Date(3)), ("quicksave-2", Date(1)), ("quicksave-3", Date(2)));

        Assert.That(slots.Next(Prefix, 3), Is.EqualTo("quicksave-2"));
    }

    // Hand-made folders like "quicksave-01" are the same slot as "quicksave-1"; the first listed wins.
    [Test]
    public void A_Leading_Zero_Counts_As_The_Same_Slot()
    {
        Assert.That(Over(("quicksave-01", Date(1))).Next(Prefix, 2), Is.EqualTo("quicksave-2"));

        var slots = Over(("quicksave-01", Date(9)), ("quicksave-1", Date(1)), ("quicksave-2", Date(5)));
        Assert.That(slots.Next(Prefix, 2), Is.EqualTo("quicksave-2"));
    }

    [Test]
    public void A_Broken_Or_Missing_Date_Counts_As_The_Oldest()
    {
        var slots = Over(("quicksave-1", Date(1)), ("quicksave-2", "not a date"), ("quicksave-3", Date(2)));
        Assert.That(slots.Next(Prefix, 3), Is.EqualTo("quicksave-2"));

        slots = Over(("quicksave-1", Date(1)), ("quicksave-2", Date(2)), ("quicksave-3", null));
        Assert.That(slots.Next(Prefix, 3), Is.EqualTo("quicksave-3"));
    }

    [Test]
    public void Slots_Outside_The_Count_And_Other_Names_Are_Ignored()
    {
        var slots = Over(("quicksave-4", Date(1)), ("quicksave-0", Date(1)), ("autosave-1", Date(1)), ("quicksave", Date(1)));

        Assert.That(slots.Next(Prefix, 3), Is.EqualTo("quicksave-1"));
    }

    [TestCase("quicksave-1", 3, true, 1)]
    [TestCase("quicksave-3", 3, true, 3)]
    [TestCase("quicksave-01", 3, true, 1)]
    [TestCase("quicksave-4", 3, false, 0)]
    [TestCase("quicksave-0", 3, false, 0)]
    [TestCase("quicksave--1", 3, false, 0)]
    [TestCase("quicksave- 1", 3, false, 0)]
    [TestCase("quicksave-x", 3, false, 0)]
    [TestCase("quicksave", 3, false, 0)]
    [TestCase("", 3, false, 0)]
    [TestCase(null, 3, false, 0)]
    [TestCase("Quicksave-1", 3, false, 0)]
    public void TryParseSlot_Reads_The_Slot_Number(string? name, int count, bool parsed, int slot)
    {
        Assert.That(RotatingSlots.TryParseSlot(name!, Prefix, count, out var result), Is.EqualTo(parsed));
        if (parsed)
        {
            Assert.That(result, Is.EqualTo(slot));
        }
    }

    [Test]
    public void ParseDate_Reads_A_Round_Trip_Date()
    {
        var date = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.FromHours(1));

        Assert.That(RotatingSlots.ParseDate(date.ToString("o")), Is.EqualTo(date));
        Assert.That(RotatingSlots.ParseDate("garbage"), Is.EqualTo(DateTimeOffset.MinValue));
        Assert.That(RotatingSlots.ParseDate(null!), Is.EqualTo(DateTimeOffset.MinValue));
    }

    [Test]
    public void Made_From_SaveGames_It_Rotates_Through_The_Current_Group()
    {
        var harness = new Harness();
        var slots = new RotatingSlots(harness.Games);
        var written = new List<string>();

        for (var i = 0; i < 4; i++)
        {
            var name = slots.Next(Prefix, 3);
            written.Add(name);
            harness.Games.Save(name);
        }

        Assert.That(written, Is.EqualTo(new[] { "quicksave-1", "quicksave-2", "quicksave-3", "quicksave-1" }));
        harness.Group = "another world";
        Assert.That(slots.Next(Prefix, 3), Is.EqualTo("quicksave-1"));
    }

    private static RotatingSlots Over(params (string Name, string? SavedAt)[] saves)
    {
        return new RotatingSlots(() => saves.Select(save => (save.Name, save.SavedAt!)));
    }

    private static string Date(int hour)
    {
        return new DateTime(2026, 1, 1, hour, 0, 0).ToString("o");
    }
}
