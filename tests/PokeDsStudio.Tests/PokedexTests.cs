using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Tests;

/// <summary>Pokédex editor: measurement formatting (unit tests) then real ROMs (POKEDS_ROM_DIR).</summary>
public class PokedexTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        string? path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    private static RomProject Reload(RomProject p)
    {
        p.Flush();
        return RomProject.FromRom(p.SourcePath, RomTestTools.Reload(p.Rom));
    }

    public static TheoryData<string> Roms
    {
        get
        {
            return new() { "diamond", "pearl", "platinum", "heartgold", "soulsilver", "black", "white", "black2", "white2" };
        }
    }

    // ------------------------------------------------------------------ Formatting

    [Fact]
    public void FormatsMetricAndImperial()
    {
        Assert.Equal("0,7 m", Pokedex.FormatHeight(7));
        Assert.Equal("6,9 kg", Pokedex.FormatWeight(69));
        Assert.Equal("210,0 kg", Pokedex.FormatWeight(2100));
        Assert.Equal("2'04\"", Pokedex.FormatHeightImperial(7));
        Assert.Equal("28'10\"", Pokedex.FormatHeightImperial(88));
        Assert.Equal("15.2 lbs.", Pokedex.FormatWeightImperial(69));
        Assert.Equal("463.0 lbs.", Pokedex.FormatWeightImperial(2100));
    }

    [Theory]
    // English Gen 4: right-aligned, typographic apostrophes.
    [InlineData("\u2009\u20092’04”", 88, "\u200928’10”")]
    [InlineData("\u200910’06”", 4, "\u2009\u20091’04”")]
    // English Gen 5: no alignment.
    [InlineData("2'04\"", 88, "28'10\"")]
    [InlineData("0,7 m", 88, "8,8 m")]
    [InlineData("0.7 m", 145, "14.5 m")]
    [InlineData("０．７ｍ", 88, "８．８ｍ")]
    public void ReformatsHeightInOriginalStyle(string original, int dm, string expected)
    {
        Assert.Equal(expected, Pokedex.ReformatHeight(original, dm));
        Assert.True(Pokedex.TryParseHeight(expected, out double parsed));
        Assert.InRange(parsed, dm - 0.5, dm + 0.5);
    }

    [Theory]
    [InlineData("\u2009\u200915.2 lbs.", 2100, "\u2009463.0 lbs.")]
    [InlineData("15.2 lbs.", 2100, "463.0 lbs.")]
    [InlineData("6,9 kg", 2100, "210,0 kg")]
    [InlineData("６．９ｋｇ", 60, "６．０ｋｇ")]
    public void ReformatsWeightInOriginalStyle(string original, int hg, string expected)
    {
        Assert.Equal(expected, Pokedex.ReformatWeight(original, hg));
        Assert.True(Pokedex.TryParseWeight(expected, out double parsed));
        Assert.InRange(parsed, hg - 1, hg + 1);
    }

    [Fact]
    public void PaddingIsTakenFromTheWholeBank()
    {
        // Gen 4: "1433.0 lbs." has no leading space but the bank is aligned (width 6).
        string[] gen4 = ["????.? lbs.", "\u2009\u200915.2 lbs.", "1433.0 lbs."];
        Assert.Equal("\u2009\u200913.2 lbs.", Pokedex.ReformatWeight(gen4[2], 60, gen4));
        // Gen 5: never aligned.
        string[] gen5 = ["????.? lbs.", "15.2 lbs.", "1433.0 lbs."];
        Assert.Equal("4.0 lbs.", Pokedex.ReformatWeight(gen5[1], 18, gen5));
        Assert.Equal("1'00\"", Pokedex.ReformatHeight("10'06\"", 3, ["2'04\"", "10'06\""]));
    }

    [Fact]
    public void UnknownFormatIsNotRewritten()
    {
        Assert.Null(Pokedex.ReformatHeight("???’??”", 7));
        Assert.Null(Pokedex.ReformatWeight("????.? lbs.", 69));
    }

    // ------------------------------------------------------------------ Real ROMs

    [Theory]
    [MemberData(nameof(Roms))]
    public void ReadsKnownValues(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        var dex = Pokedex.Load(p);
        Assert.NotNull(dex);
        Assert.Empty(dex.Issues);
        Assert.Equal(GameFiles.SpeciesCount(p.Game) + 1, dex.Entries.Count);

        Assert.Equal((7, 69), (dex.Entries[1].Height, dex.Entries[1].Weight));
        Assert.Equal((4, 60), (dex.Entries[25].Height, dex.Entries[25].Weight));
        Assert.Equal((88, 2100), (dex.Entries[95].Height, dex.Entries[95].Weight));
        Assert.Equal("0,7 m", dex.Entries[1].HeightText);
        Assert.Equal("6,9 kg", dex.Entries[1].WeightText);
        Assert.Contains("Seed", dex.Entries[1].Category);
        Assert.Contains("Mouse", dex.Entries[25].Category);
        Assert.NotEmpty(dex.Entries[25].Description);
        Assert.Contains(@"\n", dex.Entries[25].Description);

        // Displayed texts (English) consistent with the numeric values; Gen 4: aligned with thin spaces.
        Assert.Equal(dex.Generation == 4 ? "\u2009\u20092’04”" : "2'04\"", p.GetText(dex.Banks.Height)[1]);
        Assert.Equal(dex.Generation == 4 ? "\u2009\u200915.2 lbs." : "15.2 lbs.", p.GetText(dex.Banks.Weight)[1]);

        // Description specific to each version.
        string pikachu = dex.Entries[25].Description;
        switch (p.Game.Version)
        {
            case GameVersion.Diamond:
            {
                Assert.StartsWith("It lives in forests", pikachu);
                break;
            }
            case GameVersion.Pearl:
            {
                Assert.StartsWith("If it looses crackling", pikachu);
                break;
            }
            case GameVersion.HeartGold:
            {
                Assert.StartsWith("This intelligent Pokémon roasts", pikachu);
                break;
            }
            case GameVersion.SoulSilver:
            {
                Assert.StartsWith("It raises its tail", pikachu);
                break;
            }
            case GameVersion.Black:
            {
                Assert.StartsWith("It is very intelligent and calm", dex.Entries[495].Description);
                break;
            }
            case GameVersion.White:
            {
                Assert.StartsWith("They photosynthesize", dex.Entries[495].Description);
                break;
            }
        }

        // Second data set (HGSS, Platinum): only Giratina differs.
        Assert.Equal(p.Game.Family is GameFamily.HeartGoldSoulSilver or GameFamily.Platinum, dex.HasVariant);
        if (p.Game.Family == GameFamily.HeartGoldSoulSilver)
        {
            Assert.Equal((69, 6500), (dex.Entries[487].Height, dex.Entries[487].Weight));
            Assert.Equal((45, 7500), (dex.VariantGiratinaHeight, dex.VariantGiratinaWeight));
            Assert.Equal("\u200914’09”", p.GetText(dex.Banks.HeightVariant!.Value)[487]);
        }
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void StructuralSearchFindsTheDefaultBanks(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }
        // Without a default index (the case of Platinum, which has no test ROM), the structure-based search must find
        // the same banks as the known indices.
        var p = RomProject.Open(path);
        PokedexTextBanks expected = Pokedex.Load(p)!.Banks;
        Pokedex searched = Pokedex.Load(p, null)!;
        Assert.Empty(searched.Issues);
        Assert.Equal(expected, searched.Banks);
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void SortListsAreReproducedExactly(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Assert.True(p.Has(GameFile.PokedexData));
        // Re-sorting untouched data must change nothing: the equality rule is the right one.
        if (p.Game.Generation == 4)
        {
            Assert.False(Pokedex.ResortGen4(p.GetNarc(GameFile.PokedexData)));
            if (p.Has(GameFile.PokedexDataVariant))
            {
                Assert.False(Pokedex.ResortGen4(p.GetNarc(GameFile.PokedexDataVariant)));
            }
        }
        else
        {
            Assert.False(Pokedex.ResortGen5(p.GetNarc(GameFile.PokedexData), p.GetNarc(GameFile.PokemonPersonal)));
        }
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void UnchangedSaveIsByteIdentical(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        byte[] before = p.Rom.ContentHash();
        Pokedex dex = Pokedex.Load(p)!;
        dex.Entries[25].Height = dex.Entries[25].Height; // assignment with no change
        dex.Save(p);
        p.Flush();
        Assert.False(p.IsDirty);
        Assert.Equal(before, p.Rom.ContentHash());
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void EditsPersistAndOthersStayUnchanged(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Pokedex dex = Pokedex.Load(p)!;
        var original = dex.Entries.Select(e => (e.Height, e.Weight, e.Category, e.Description)).ToList();
        var heightText = p.GetText(dex.Banks.Height).Lines.ToList();
        var weightText = p.GetText(dex.Banks.Weight).Lines.ToList();
        bool isGen4 = p.Game.Generation == 4;

        PokedexEntry pikachu = dex.Entries[25];
        pikachu.Height = 88;                                   // becomes the tallest after Onix…
        pikachu.Weight = 9999;                                 // … and the heaviest of all
        pikachu.Category = "Test Pokémon";
        pikachu.Description = @"First line\nsecond line.";
        dex.Save(p);

        RomProject q = Reload(p);
        Pokedex reloaded = Pokedex.Load(q)!;
        Assert.Equal(dex.Banks, reloaded.Banks);
        Assert.Empty(reloaded.Issues);
        PokedexEntry e = reloaded.Entries[25];
        Assert.Equal((88, 9999), (e.Height, e.Weight));
        Assert.Equal("Test Pokémon", e.Category);
        Assert.Equal(@"First line\nsecond line.", e.Description);
        for (int i = 0; i < original.Count; i++)
        {
            if (i != 25)
            {
                Assert.Equal(original[i], (reloaded.Entries[i].Height, reloaded.Entries[i].Weight, reloaded.Entries[i].Category, reloaded.Entries[i].Description));
            }
        }

        // Displayed texts rewritten in the original format, the other lines untouched.
        List<string> newHeights = q.GetText(reloaded.Banks.Height).Lines;
        List<string> newWeights = q.GetText(reloaded.Banks.Weight).Lines;
        Assert.Equal(isGen4 ? "\u200928’10”" : "28'10\"", newHeights[25]);
        Assert.Equal("2204.4 lbs.", newWeights[25]);
        Assert.Equal(heightText.Where((_, i) => i != 25), newHeights.Where((_, i) => i != 25));
        Assert.Equal(weightText.Where((_, i) => i != 25), newWeights.Where((_, i) => i != 25));

        // Sort lists up to date: Pikachu is now the heaviest.
        Narc dexNarc = q.GetNarc(GameFile.PokedexData);
        Assert.Equal(25, BitConverter.ToUInt16(dexNarc[isGen4 ? 14 : 8], 0) & 0x3FF);
        if (isGen4)
        {
            Assert.False(Pokedex.ResortGen4(dexNarc));
        }
        else
        {
            Assert.False(Pokedex.ResortGen5(dexNarc, q.GetNarc(GameFile.PokemonPersonal)));
        }

        if (reloaded.HasVariant)
        {
            // Pikachu also modified in the second data set; Giratina keeps its own value there.
            Assert.Equal("\u200928’10”", q.GetText(reloaded.Banks.HeightVariant!.Value)[25]);
            Assert.Equal((dex.VariantGiratinaHeight, dex.VariantGiratinaWeight), (reloaded.VariantGiratinaHeight, reloaded.VariantGiratinaWeight));
            Narc variant = q.GetNarc(GameFile.PokedexDataVariant);
            Assert.Equal(88, BitConverter.ToInt32(variant[0], 25 * 4));
            Assert.False(Pokedex.ResortGen4(variant));
        }
    }

    [Theory]
    [InlineData("heartgold")]
    [InlineData("soulsilver")]
    [InlineData("platinum")]
    public void GiratinaVariantIsIndependent(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Pokedex dex = Pokedex.Load(p)!;
        (int Height, int Weight) main = (dex.Entries[487].Height, dex.Entries[487].Weight);
        dex.VariantGiratinaHeight = 50;
        dex.VariantGiratinaWeight = 8000;
        dex.Save(p);

        RomProject q = Reload(p);
        Pokedex reloaded = Pokedex.Load(q)!;
        Assert.Equal((50, 8000), (reloaded.VariantGiratinaHeight, reloaded.VariantGiratinaWeight));
        Assert.Equal(main, (reloaded.Entries[487].Height, reloaded.Entries[487].Weight));
        Assert.Equal("\u200916’05”", q.GetText(reloaded.Banks.HeightVariant!.Value)[487]);
        Assert.Equal("1763.7 lbs.", q.GetText(reloaded.Banks.WeightVariant!.Value)[487]);
    }
}
