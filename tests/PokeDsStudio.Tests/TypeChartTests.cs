using PokeDsStudio.Core;
using PokeDsStudio.Core.Battle;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Tests;

/// <summary>Type chart (reading and writing in the game code), on the real ROMs.</summary>
public class TypeChartTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        string? path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    private static RomProject Reload(RomProject p)
    {
        return RomProject.FromRom(p.SourcePath, RomTestTools.Reload(p.Rom));
    }

    private static readonly string[] s_gen5Order =
        ["Normal", "Fighting", "Flying", "Poison", "Ground", "Rock", "Bug", "Ghost", "Steel",
            "Fire", "Water", "Grass", "Electric", "Psychic", "Ice", "Dragon", "Dark"];

    /// <summary>Identifier of a type: in Gen 4, "???" (9) is inserted before Fire.</summary>
    private static int Id(int gen, string name)
    {
        int i = Array.IndexOf(s_gen5Order, name);
        Assert.True(i >= 0, name);
        return gen == 4 && i >= 9 ? i + 1 : i;
    }

    /// <summary>Official Gen 2 to 5 chart (game mechanics, no data copied from the ROM).</summary>
    private static readonly (string Atk, string Def, Effectiveness E)[] s_reference = Parse("""
        Normal: Rock ½, Steel ½, Ghost 0
        Fire: Fire ½, Water ½, Grass 2, Ice 2, Bug 2, Rock ½, Dragon ½, Steel 2
        Water: Fire 2, Water ½, Grass ½, Ground 2, Rock 2, Dragon ½
        Electric: Water 2, Electric ½, Grass ½, Ground 0, Flying 2, Dragon ½
        Grass: Fire ½, Water 2, Grass ½, Poison ½, Ground 2, Flying ½, Bug ½, Rock 2, Dragon ½, Steel ½
        Ice: Fire ½, Water ½, Grass 2, Ice ½, Ground 2, Flying 2, Dragon 2, Steel ½
        Fighting: Normal 2, Ice 2, Poison ½, Flying ½, Psychic ½, Bug ½, Rock 2, Ghost 0, Dark 2, Steel 2
        Poison: Grass 2, Poison ½, Ground ½, Rock ½, Ghost ½, Steel 0
        Ground: Fire 2, Electric 2, Grass ½, Poison 2, Flying 0, Bug ½, Rock 2, Steel 2
        Flying: Electric ½, Grass 2, Fighting 2, Bug 2, Rock ½, Steel ½
        Psychic: Fighting 2, Poison 2, Psychic ½, Dark 0, Steel ½
        Bug: Fire ½, Grass 2, Fighting ½, Poison ½, Flying ½, Psychic 2, Ghost ½, Dark 2, Steel ½
        Rock: Fire 2, Ice 2, Fighting ½, Ground ½, Flying 2, Bug 2, Steel ½
        Ghost: Normal 0, Psychic 2, Ghost 2, Dark ½, Steel ½
        Dragon: Dragon 2, Steel ½
        Dark: Fighting ½, Psychic 2, Ghost 2, Dark ½, Steel ½
        Steel: Fire ½, Water ½, Electric ½, Ice 2, Rock 2, Steel ½
        """);

    private static (string, string, Effectiveness)[] Parse(string text)
    {
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SelectMany(line =>
            {
                string[] parts = line.Split(':');
                return parts[1].Split(',', StringSplitOptions.TrimEntries).Select(x =>
                {
                    string[] kv = x.Split(' ');
                    Effectiveness e = kv[1] switch { "0" => Effectiveness.Immune, "½" => Effectiveness.NotVery, _ => Effectiveness.Super };
                    return (parts[0].Trim(), kv[0], e);
                });
            }).ToArray();
    }

    private static Effectiveness Expected(string atk, string def)
    {
        return s_reference.FirstOrDefault(r => r.Atk == atk && r.Def == def) is { Atk: not null } r ? r.E : Effectiveness.Normal;
    }

    private static Effectiveness[,] Snapshot(TypeChart c)
    {
        int n = c.Types.Max() + 1;
        var m = new Effectiveness[n, n];
        foreach (int a in c.Types)
        {
            foreach (int d in c.Types)
            {
                m[a, d] = c.Get(a, d);
            }
        }

        return m;
    }

    private static byte[] Module(RomProject p, int overlay)
    {
        return overlay < 0 ? EncounterLocations.DecompressedArm9Copy(p.Rom) : p.Rom.GetOverlay(overlay);
    }

    [Theory]
    [InlineData("diamond", 11, 0x30DB8, 2)]
    [InlineData("pearl", 11, 0x30DB8, 2)]
    [InlineData("heartgold", 12, 0x353BC, 1)]
    [InlineData("soulsilver", 12, 0x353BC, 1)]
    [InlineData("black", 93, 0x3A37C, 1)]
    [InlineData("white", 93, 0x3A37C, 1)]
    [InlineData("black2", 167, 0x3DC40, 2)]
    public void Load_FindsTableAndMatchesOfficialChart(string name, int overlay, int offset, int copies)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        var chart = TypeChart.Load(p);
        Assert.NotNull(chart);
        Assert.Equal(p.Game.Generation, chart.Generation);
        Assert.Equal(copies, chart.Locations.Count);
        Assert.Equal(overlay, chart.Locations[0].Overlay);
        Assert.Equal(offset, chart.Locations[0].Offset);
        if (name is "diamond" or "pearl")
        {
            Assert.Equal((-1, 0xF78A4, 330), (chart.Locations[1].Overlay, chart.Locations[1].Offset, chart.Locations[1].Length));
        }

        if (name == "black2")
        {
            Assert.Equal((55, 0x1BD4), (chart.Locations[1].Overlay, chart.Locations[1].Offset));
        }

        int gen = chart.Generation;
        Assert.Equal(17, chart.Types.Count); // neither Fairy (Gen 6+) nor "???"
        Assert.DoesNotContain(TypeChart.Gen4MysteryType, gen == 4 ? chart.Types : []);
        Assert.Equal(s_gen5Order.Select(t => Id(gen, t)), chart.Types);

        Assert.Equal(Effectiveness.Super, chart.Get(Id(gen, "Fire"), Id(gen, "Grass")));
        Assert.Equal(Effectiveness.Immune, chart.Get(Id(gen, "Normal"), Id(gen, "Ghost")));
        Assert.Equal(Effectiveness.Immune, chart.Get(Id(gen, "Ground"), Id(gen, "Flying")));
        Assert.Equal(Effectiveness.Immune, chart.Get(Id(gen, "Electric"), Id(gen, "Ground")));
        Assert.Equal(Effectiveness.NotVery, chart.Get(Id(gen, "Water"), Id(gen, "Water")));
        Assert.Equal(Effectiveness.NotVery, chart.Get(Id(gen, "Steel"), Id(gen, "Steel")));
        Assert.Equal(Effectiveness.Super, chart.Get(Id(gen, "Dark"), Id(gen, "Psychic")));

        // Full chart.
        foreach (string atk in s_gen5Order)
        {
            foreach (string def in s_gen5Order)
            {
                Assert.True(Expected(atk, def) == chart.Get(Id(gen, atk), Id(gen, def)), $"{atk} → {def}");
            }
        }

        Assert.Equal(110, chart.UsedEntries);
        Assert.Equal(gen == 4 ? 110 : 289, chart.Capacity);
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("pearl")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("soulsilver")]
    [InlineData("black")]
    [InlineData("white")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void Save_Unchanged_IsByteIdentical(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        byte[] before = p.Rom.ContentHash();
        TypeChart chart = TypeChart.Load(p)!;
        chart.Save(p);
        Assert.Empty(p.Rom.TouchedFiles);
        Assert.Equal(before, p.Rom.ContentHash());

        // Modifying then restoring a cell changes nothing either (entry order preserved).
        int gen = chart.Generation;
        int n = Id(gen, "Normal");
        int g = Id(gen, "Ghost");
        int f = Id(gen, "Fire");
        int w = Id(gen, "Water");
        chart.Set(n, g, Effectiveness.NotVery);
        chart.Set(f, w, Effectiveness.Normal);
        chart.Set(n, g, Effectiveness.Immune);
        chart.Set(f, w, Effectiveness.NotVery);
        chart.Save(p);
        Assert.Equal(before, p.Rom.ContentHash());
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("pearl")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("soulsilver")]
    [InlineData("black")]
    [InlineData("white")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void Save_ModifiedCell_PersistsAndNothingElseChanges(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        TypeChart chart = TypeChart.Load(p)!;
        int gen = chart.Generation;
        Effectiveness[,] original = Snapshot(chart);
        var modules = chart.Locations.ToDictionary(l => l.Overlay, l => Module(p, l.Overlay));
        int n = Id(gen, "Normal");
        int g = Id(gen, "Ghost");

        chart.Set(n, g, Effectiveness.Normal);
        Assert.Equal(109, chart.UsedEntries);
        chart.Save(p);

        RomProject r = Reload(p);
        TypeChart reloaded = TypeChart.Load(r)!;
        Assert.Equal(chart.Locations, reloaded.Locations);
        Assert.Equal(chart.Capacity, reloaded.Capacity);
        Effectiveness[,] after = Snapshot(reloaded);
        foreach (int a in chart.Types)
        {
            foreach (int d in chart.Types)
            {
                Assert.Equal(a == n && d == g ? Effectiveness.Normal : original[a, d], after[a, d]);
            }
        }
        // Foresight: Fighting against Ghost stays in the ignored-immunities section.
        Assert.Equal(Effectiveness.Immune, reloaded.Get(Id(gen, "Fighting"), g));

        // Only the table's position changes in each module.
        foreach (TypeChartLocation loc in chart.Locations)
        {
            byte[] before = modules[loc.Overlay];
            byte[] now = Module(r, loc.Overlay);
            Assert.Equal(before.Length, now.Length);
            int compEnd = loc.IsArm9 ? p.Rom.FindModuleParamsOffset() + 0x14 : -100; // zeroed by the decompression
            for (int i = 0; i < before.Length; i++)
            {
                if ((i < loc.Offset || i >= loc.Offset + loc.Length) && (i < compEnd || i >= compEnd + 4))
                {
                    Assert.True(before[i] == now[i], $"{loc.Overlay} : byte 0x{i:X} changed");
                }
            }
        }
        // The other files are intact.
        var pristine = RomProject.Open(path);
        var touched = r.Rom.Arm9Overlays.Where(o => !chart.Locations.Any(l => l.Overlay == o.Id)).ToList();
        foreach (OverlayEntry o in touched)
        {
            Assert.Equal(pristine.Rom.GetFile((int)o.FileId), r.Rom.GetFile((int)o.FileId));
        }

        if (gen == 4)
        {
            // Gen 4: the Foresight separator is now followed only by Fighting → Ghost.
            TypeChartLocation loc = reloaded.Locations[0];
            byte[] d = Module(r, loc.Overlay).AsSpan(loc.Offset, loc.Length).ToArray();
            Assert.Equal([0xFE, 0xFE, 0x00, 1, 7, 0, 0xFF, 0xFF, 0x00, 0xFF, 0xFF, 0x00], d[(108 * 3)..]);
        }

        if (name == "black2")
        {
            // Both copies (overlays 167 and 55) are up to date.
            foreach (TypeChartLocation loc in reloaded.Locations)
            {
                Assert.Equal(4, Module(r, loc.Overlay)[loc.Offset + n * 17 + g]);
            }
        }
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    public void Gen4_CapacityIsEnforced(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        TypeChart chart = TypeChart.Load(p)!;
        int dragon = Id(4, "Dragon");
        // Dragon super effective against everything: 15 new entries, beyond the available space.
        foreach (int d in chart.Types)
        {
            chart.Set(dragon, d, Effectiveness.Super);
        }

        Assert.True(chart.UsedEntries > chart.Capacity);
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => chart.Save(p));
        Assert.Contains("place disponible", ex.Message);
        Assert.Empty(p.Rom.TouchedFiles);

        // By freeing that many cells, it fits; the list fills the space exactly.
        int freed = chart.UsedEntries - chart.Capacity;
        var toFree = chart.Types.SelectMany(a => chart.Types.Select(d => (a, d)))
            .Where(x => x.a != dragon && chart.Get(x.a, x.d) == Effectiveness.NotVery).Take(freed).ToList();
        foreach ((int a, int d) in toFree)
        {
            chart.Set(a, d, Effectiveness.Normal);
        }

        Assert.Equal(chart.Capacity, chart.UsedEntries);
        chart.Save(p);
        TypeChart reloaded = TypeChart.Load(Reload(p))!;
        Assert.Equal(chart.Capacity, reloaded.Capacity);
        foreach (int a in chart.Types)
        {
            foreach (int d in chart.Types)
            {
                Assert.Equal(chart.Get(a, d), reloaded.Get(a, d));
            }
        }

        // A shortened list keeps all its space (FF FF 00 padding recognized).
        foreach (int d in chart.Types)
        {
            chart.Set(dragon, d, Effectiveness.Normal);
        }

        chart.Save(p);
        TypeChart shorter = TypeChart.Load(Reload(p))!;
        Assert.Equal(chart.Capacity, shorter.Capacity);
        Assert.Equal(chart.UsedEntries, shorter.UsedEntries);
    }

    [Fact]
    public void Gen4_ArmCopyFollowsBattleList()
    {
        if (Rom("diamond") is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        TypeChart chart = TypeChart.Load(p)!;
        chart.Set(Id(4, "Normal"), Id(4, "Ghost"), Effectiveness.NotVery); // moves to the main section
        chart.Set(Id(4, "Dragon"), Id(4, "Fire"), Effectiveness.Super);   // new entry
        chart.Set(Id(4, "Fire"), Id(4, "Grass"), Effectiveness.Normal);   // entry removed
        chart.Save(p);
        RomProject r = Reload(p);
        TypeChart reloaded = TypeChart.Load(r)!;
        Assert.Equal(Effectiveness.NotVery, reloaded.Get(Id(4, "Normal"), Id(4, "Ghost")));
        Assert.Equal(Effectiveness.Super, reloaded.Get(Id(4, "Dragon"), Id(4, "Fire")));
        Assert.Equal(Effectiveness.Normal, reloaded.Get(Id(4, "Fire"), Id(4, "Grass")));

        // The ARM9 copy describes exactly the same table (0 = ×0, 1 = ×0.5, 2 = ×2, type 0xFF = free slot).
        TypeChartLocation loc = reloaded.Locations[1];
        byte[] arm9 = EncounterLocations.DecompressedArm9Copy(r.Rom);
        var seen = new Dictionary<(int, int), Effectiveness>();
        for (int k = 0; k < loc.Length / 3; k++)
        {
            int o = loc.Offset + k * 3;
            if (arm9[o] == 0xFF)
            {
                continue;
            }

            seen.TryAdd((arm9[o], arm9[o + 1]), arm9[o + 2] switch
            {
                0 => Effectiveness.Immune,
                1 => Effectiveness.NotVery,
                2 => Effectiveness.Super,
                _ => Effectiveness.Normal,
            });
        }

        foreach (int a in reloaded.Types)
        {
            foreach (int d in reloaded.Types)
            {
                Assert.Equal(reloaded.Get(a, d), seen.GetValueOrDefault((a, d), Effectiveness.Normal));
            }
        }
    }
}
