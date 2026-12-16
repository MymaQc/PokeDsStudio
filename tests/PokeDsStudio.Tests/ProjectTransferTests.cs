using PokeDsStudio.Core;
using PokeDsStudio.Core.Battle;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Core.Tweaks;

namespace PokeDsStudio.Tests;

/// <summary>
/// Projects applied to another version of the game. No ROM in another language is available: the twin versions, whose
/// code and data differ in the same way, are used instead.
/// </summary>
public class ProjectTransferTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        string? path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    /// <summary>A project where nearly everything was changed.</summary>
    private static RomProject ChangeEverything(string path)
    {
        var p = RomProject.Open(path);
        RandomizerSettings settings = RandomizerPresets.Apply(RandomizerPresets.All.First(x => x.Name == "Chaos total"), 7) with
        {
            HasInstantText = true,
            HasReusableTms = true,
            HasNationalDexAtStart = true,
            HasLevelCaps = true,
            HasFrequentPokerus = true,
            StartingItems = [1, 50],
            MapMusic = MusicMode.Random,
            ShouldRandomizeBattleMusic = true,
            ShouldRandomizePickupItems = true,
            HasTrainerDoubleBattles = true,
            HasSmartTrainerAi = true,
        };
        new Randomizer().Run(p, settings);
        TypeChart chart = TypeChart.Load(p)!;
        chart.Set(chart.Types[10], chart.Types[11], Effectiveness.Immune);
        chart.Save(p);
        p.GetText(p.TextBanks.PokemonNames).Lines[25] = "Zappy";
        p.MarkTextDirty(p.TextBanks.PokemonNames);
        p.Flush();
        return p;
    }

    private static HashSet<string> Differences(RomProject a, RomProject b)
    {
        return [.. RomDiff.Compare(a, b).SelectMany(g => g.Entries.Select(e => $"{g.Name} / {e.Title}"))];
    }

    [Theory]
    [InlineData("diamond", "pearl")]
    [InlineData("heartgold", "soulsilver")]
    [InlineData("black", "white")]
    [InlineData("black2", "white2")]
    public void Twin_ReceivesEveryChange(string name, string twin)
    {
        if (Rom(name) is not { } path || Path.Combine(Path.GetDirectoryName(path)!, twin + ".nds") is not { } twinPath || !File.Exists(twinPath))
        {
            return;
        }

        RomProject source = ChangeEverything(path);
        (RomProject result, TransferReport report) = ProjectTransfer.Apply(source, RomProject.Open(twinPath));

        Assert.DoesNotContain(report.Lines, l => l.Outcome == TransferOutcome.Skipped);
        Assert.Equal(ShinyRate.GetOdds(source), ShinyRate.GetOdds(result));
        Assert.Equal(InstantText.IsEnabled(source), InstantText.IsEnabled(result));
        Assert.Equal(ReusableTms.IsEnabled(source), ReusableTms.IsEnabled(result));
        Assert.Equal(NationalDexAtStart.IsEnabled(source), NationalDexAtStart.IsEnabled(result));
        Assert.Equal(FrequentPokerus.IsEnabled(source), FrequentPokerus.IsEnabled(result));
        Assert.Equal(LevelCaps.GetCaps(source), LevelCaps.GetCaps(result));
        Assert.Equal(StartingItems.Get(source), StartingItems.Get(result));
        Assert.Equal(Starters.Load(source), Starters.Load(result));
        Assert.Equal("Zappy", result.PokemonNames[25]);

        // Both projects only differ where both games already did.
        var original = RomProject.Open(path);
        IEnumerable<string> left = Differences(source, result).Select(t => t.Replace("Zappy", original.PokemonNames[25]));
        Assert.Empty(left.Except(Differences(original, RomProject.Open(twinPath))));
    }

    [Fact]
    public void SameVersion_GivesTheSameRom()
    {
        if (Rom("diamond") is not { } path)
        {
            return;
        }

        RomProject source = ChangeEverything(path);
        (RomProject result, TransferReport report) = ProjectTransfer.Apply(source, RomProject.Open(path));

        Assert.Equal(0, report.SkippedCount);
        Assert.DoesNotContain(report.Lines, l => l.Outcome == TransferOutcome.Adapted);
        Assert.Equal(source.GetArm9View(), result.GetArm9View());
        Assert.Empty(Differences(source, result));
    }

    [Fact]
    public void TextsCanBeKept_AndOtherGamesAreRefused()
    {
        if (Rom("diamond") is not { } path)
        {
            return;
        }

        var source = RomProject.Open(path);
        source.GetText(source.TextBanks.PokemonNames).Lines[25] = "Zappy";
        source.MarkTextDirty(source.TextBanks.PokemonNames);
        List<PokemonPersonal> personal = source.LoadPersonal();
        personal[25].BaseStats[0] = 123;
        source.SavePersonal([personal[25]]);

        var target = RomProject.Open(path);
        string original = target.PokemonNames[25];
        (RomProject result, TransferReport report) = ProjectTransfer.Apply(source, target, shouldTransferTexts: false);
        Assert.Equal(original, result.PokemonNames[25]);
        Assert.Equal(123, result.LoadPersonal()[25].BaseStats[0]);
        Assert.Equal("Pokémon", Assert.Single(report.Lines).Category);

        if (Rom("platinum") is { } platinum)
        {
            Assert.Throws<NotSupportedException>(() => ProjectTransfer.Apply(source, RomProject.Open(platinum)));
        }
    }

    /// <summary>A project opened again must show the same data as before it was closed.</summary>
    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    public void ReopenedProject_ShowsTheSameData(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        RomProject project = ChangeEverything(path);
        var original = RomProject.Open(path);
        static List<string> Describe(RomProject a, RomProject b)
        {
            return [.. RomDiff.Compare(a, b).SelectMany(g => g.Entries.Select(e => $"{g.Name} / {e.Title} : {string.Join(" ; ", e.Changes)}"))];
        }

        List<string> before = Describe(original, project);
        List<string> after = Describe(original, RomProject.FromRom(path, project.Rom));
        Assert.Contains(before, l => l.StartsWith("Starters /", StringComparison.Ordinal));
        Assert.Contains(before, l => l.StartsWith("Boutiques /", StringComparison.Ordinal));
        Assert.Equal(before, after);
    }

    // ------------------------------------------------------------------ Without a ROM

    private static byte[] Noise(int length, int seed)
    {
        byte[] data = new byte[length];
        new Random(seed).NextBytes(data);
        return data;
    }

    [Fact]
    public void Relocator_FindsMovedCode()
    {
        byte[] from = Noise(4096, 1);
        byte[] to = [.. Noise(100, 2), .. from[..2000], .. Noise(36, 3), .. from[2000..]];
        var relocator = new CodeRelocator(from, to);
        Assert.Equal(1100, relocator.Find(1000, 4));
        Assert.Equal(3136, relocator.Find(3000, 2));
        Assert.Equal(1998 + 100, relocator.Find(1998, 2));
    }

    [Fact]
    public void Relocator_HandlesAddressesNearby_ButNotAnotherValue()
    {
        byte[] from = Noise(4096, 1);
        byte[] to = [.. Noise(64, 2), .. from];
        for (int i = 0; i < 4; i++)
        {
            to[64 + 996 + i] ^= 0xFF; // another address just before the place
            to[64 + 1004 + i] ^= 0xFF; // and just after
        }

        Assert.Equal(1064, new CodeRelocator(from, to).Find(1000, 4));
        to[1064] ^= 0xFF;
        Assert.Equal(-1, new CodeRelocator(from, to).Find(1000, 4));
    }

    [Fact]
    public void Relocator_RefusesAmbiguousPlaces()
    {
        byte[] table = new byte[1024];
        byte[] from = [.. Noise(8, 1), .. table];
        byte[] to = [.. Noise(16, 2), .. table];
        Assert.Equal(-1, new CodeRelocator(from, to).Find(500, 2));
    }

    [Fact]
    public void Changes_AreGroupedAndAligned()
    {
        byte[] before = new byte[64];
        byte[] after = new byte[64];
        after[3] = 1;
        after[6] = 1;
        after[40] = 1;
        Assert.Equal([(2, 6), (40, 2)], CodeRelocator.Changes(before, after));
        Assert.Empty(CodeRelocator.Changes(before, before));
    }

    [Fact]
    public void NewAddresses_AreDetected()
    {
        byte[] before = new byte[16];
        byte[] pointer = [0, 0, 0, 0, 0x34, 0x12, 0x05, 0x02, 0, 0, 0, 0, 0, 0, 0, 0];
        byte[] call = [0, 0, 0, 0, 0x01, 0xF0, 0x02, 0xF8, 0, 0, 0, 0, 0, 0, 0, 0];
        byte[] species = [0, 0, 0, 0, 25, 0, 0x00, 0x02, 0, 0, 0, 0, 0, 0, 0, 0];
        Assert.True(CodeRelocator.HasNewAddress(before, pointer, 4, 4));
        Assert.True(CodeRelocator.HasNewAddress(before, call, 4, 4));
        Assert.False(CodeRelocator.HasNewAddress(before, species, 4, 4));
        Assert.False(CodeRelocator.HasNewAddress(pointer, pointer, 4, 4));
    }

    [Fact]
    public void TextBanks_AreAlignedWhenSomeAreMissing()
    {
        Assert.Equal([0, 1, 3, 4], ProjectTransfer.Align([10, 20, 30, 40], [10, 20, 99, 30, 40]));
        Assert.Equal([0, -1, 1, 2], ProjectTransfer.Align([10, 20, 30, 40], [10, 30, 40]));
    }
}
