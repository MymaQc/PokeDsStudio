using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Maps;
using PokeDsStudio.Core.Projects;

namespace PokeDsStudio.Tests;

/// <summary>Location, weather and battle background of the zones.</summary>
public class ZoneSettingsTests
{
    public static TheoryData<string> AllRoms
    {
        get
        {
            return new() { "diamond", "pearl", "platinum", "heartgold", "soulsilver", "black", "white", "black2", "white2" };
        }
    }

    [Theory]
    [MemberData(nameof(AllRoms))]
    public void Zones_ReadEditAndRestore(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        GameFamily family = p.Game.Family;
        ZoneSettingsTable t = ZoneSettingsTable.Load(p)!;

        // Known location of each family, with its weather or background.
        bool isGen5 = p.Game.Generation == 5;
        string known = family switch { GameFamily.DiamondPearl or GameFamily.Platinum => "Route 217", GameFamily.HeartGoldSoulSilver => "Ilex Forest", _ => "Desert Resort" };
        (int, int) expected = family switch { GameFamily.DiamondPearl or GameFamily.Platinum => (7, 5), GameFamily.HeartGoldSoulSilver => (0, 3), _ => (3, 10) };
        var here = t.Zones.Where(x => t.PlaceName(x.Place) == known).ToList();
        Assert.Contains(here, x => ((int)(x.Calendar?[0] ?? x.Weather), x.Background) == expected);

        // All the game's values have a name: nothing unknown in the proposed lists.
        Assert.All(t.Zones, x => Assert.True(ZoneLabels.Backgrounds(family).ContainsKey(x.Background), $"area {x.Zone} background {x.Background}"));
        Assert.All(t.Zones, x => Assert.True(ZoneLabels.Weathers(family).ContainsKey(x.Weather), $"area {x.Zone} weather {x.Weather}"));
        Assert.All(t.Zones.SelectMany(x => x.Calendar ?? []).Distinct(), w => Assert.True(ZoneLabels.Weathers(family).ContainsKey(w), $"weather {w}"));
        Assert.All(t.Zones, x => Assert.InRange(x.Place, 0, t.Places.Count - 1));
        Assert.Equal(isGen5, t.Zones.Any(x => x.Calendar is not null));

        // One zone changed: its three fields change, nothing else.
        ZoneSettings z = isGen5 ? t.Zones.First(x => x.Calendar is not null) : here[0];
        int zone = z.Zone;
        (int Place, int Weather, int Background) original = (z.Place, z.Weather, z.Background);
        byte[]? calendar = (byte[]?)z.Calendar?.Clone();
        byte[] headers = Headers(p);
        int newPlace = t.Zones.First(x => x.Place != z.Place).Place;
        (z.Place, z.Weather, z.Background) = (newPlace, 2, 4);
        z.Calendar?.AsSpan().Fill(1);
        t.Save(p);
        Assert.False(t.IsModified);
        RomProject q = Reload(p);
        ZoneSettingsTable after = ZoneSettingsTable.Load(q)!;
        Assert.Equal((newPlace, 2, 4), (after.Zones[zone].Place, after.Zones[zone].Weather, after.Zones[zone].Background));
        Assert.All(after.Zones[zone].Calendar ?? [], d => Assert.Equal(1, d));
        var changed = Headers(q).Zip(headers).Select((x, i) => (x, i)).Where(x => x.x.First != x.x.Second).Select(x => x.i).ToList();
        Assert.InRange(changed.Count, 1, 6);
        Assert.InRange(changed[^1] - changed[0], 0, 8); // a single header touched
        DiffGroup group = Assert.Single(RomDiff.Compare(RomProject.Open(path), q));
        Assert.Equal("Zones", group.Name);
        Assert.Single(group.Entries);

        // Put back: the original bytes are found again.
        ZoneSettings back = after.Zones[zone];
        (back.Place, back.Weather, back.Background) = original;
        calendar?.CopyTo(back.Calendar!, 0);
        after.Save(q);
        Assert.Equal(headers, Headers(Reload(q)));
        Assert.Empty(RomDiff.Compare(RomProject.Open(path), q));
    }

    [Theory]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("soulsilver")]
    public void LeagueBackground_FixesTheBattleIntro(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        ZoneSettingsTable t = ZoneSettingsTable.Load(p)!;
        ZoneSettings zone = t.Zones.First(z => z.Background == 6);

        // An ordinary background changes nothing in the code.
        zone.Background = 5;
        t.Save(p);
        Assert.False(BattleIntro.IsFixed(p));

        zone.Background = BattleIntro.FirstUnsafeBackground;
        t.Save(p);
        RomProject q = Reload(p);
        Assert.True(BattleIntro.IsFixed(q));
        BattleIntro.Fix(q);
        Assert.True(BattleIntro.IsFixed(q));
    }

    [Theory]
    [MemberData(nameof(AllRoms))]
    public void Place_CanBeRenamed(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        ZoneSettingsTable t = ZoneSettingsTable.Load(p)!;
        int place = t.Zones[^1].Place;
        t.RenamePlace(place, "Testville");
        Assert.True(t.IsModified);
        t.Save(p);
        Assert.False(t.IsModified);
        ZoneSettingsTable after = ZoneSettingsTable.Load(Reload(p))!;
        Assert.Equal("Testville", after.PlaceName(place));
        Assert.Equal(t.Places, after.Places);
    }

    [Theory]
    [InlineData("black")]
    [InlineData("white")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void Calendar_MonthsCanBeChanged(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        ZoneSettingsTable t = ZoneSettingsTable.Load(p)!;
        ZoneSettings z = t.Zones.First(x => x.Calendar is not null);
        byte[] before = (byte[])z.Calendar!.Clone();
        z.SetMonth(1, 4); // February: 29 days
        z.Reset();
        Assert.False(z.IsModified);
        Assert.Equal(before, z.Calendar);
        z.SetMonth(1, 4);
        t.Save(p);
        ZoneSettingsTable after = ZoneSettingsTable.Load(Reload(p))!;
        Assert.Equal(4, after.Zones[z.Zone].MonthWeather(1));
        Assert.Equal(before[..31], after.Zones[z.Zone].Calendar![..31]);
        Assert.Equal(before[60..], after.Zones[z.Zone].Calendar![60..]);
        // The other calendar zones are intact.
        Assert.All(t.Zones.Zip(after.Zones).Where(x => x.First.Calendar is not null), x => Assert.Equal(x.First.Calendar, x.Second.Calendar));
    }

    private static RomProject Reload(RomProject p)
    {
        p.Flush();
        return RomProject.FromRom(p.SourcePath, RomTestTools.Reload(p.Rom));
    }

    private static byte[] Headers(RomProject p)
    {
        return p.Game.Generation == 5 ? p.Rom.GetFile(p.Paths[GameFile.MapHeaders]) : p.GetArm9View().ToArray();
    }

    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        return TestRoms.Accept(string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, name + ".nds"));
    }
}
