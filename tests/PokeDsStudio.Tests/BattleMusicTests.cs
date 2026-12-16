using PokeDsStudio.Core;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Core.Sound;

namespace PokeDsStudio.Tests;

/// <summary>Battle music: reading, writing, randomizer.</summary>
public class BattleMusicTests
{
    private static RomProject Reload(RomProject p)
    {
        p.Flush();
        return RomProject.FromRom(p.SourcePath, RomTestTools.Reload(p.Rom));
    }

    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        return TestRoms.Accept(string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, name + ".nds"));
    }

    [Theory]
    // ROM, rows, then a battle and its original music.
    [InlineData("diamond", 31, "Cynthia", "SEQ_BA_CHANP")]
    [InlineData("pearl", 31, "Palkia", "SEQ_BA_DPOKE2")]
    [InlineData("heartgold", 45, "Red", "SEQ_GS_VS_CHAMP")]
    [InlineData("soulsilver", 45, "Lugia", "SEQ_GS_VS_LUGIA")]
    [InlineData("black", 18, "Reshiram", "SEQ_BGM_VS_SHIN")]
    [InlineData("white", 18, "Ghetsis", "SEQ_BGM_VS_G_CIS")]
    [InlineData("black2", 27, "Kyurem Noir", "SEQ_BGM_VS_KYUROMU")]
    public void ReadEditReload(string name, int rows, string label, string music)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        SdatInfo sdat = SdatInfo.Load(p)!;
        BattleMusicTable t = BattleMusicTable.Load(p)!;
        Assert.Equal(rows, t.Entries.Count);
        Assert.Contains(t.Entries, e => e.Label.Contains(label) && sdat.Name(e.Music) == music);
        Assert.Equal(sdat.Name(t.Entries.Single(e => e.Label == "Autres Pokémon sauvages").Music),
            name is "diamond" or "pearl" ? "SEQ_BA_POKE" : p.Game.Generation == 4 ? "SEQ_GS_VS_NORAPOKE" : "SEQ_BGM_VS_NORAPOKE");

        // All tracks set to the same value: the table stays readable (it is located without the music values).
        var before = t.Entries.Select(e => e.Music).ToList();
        foreach (BattleMusicEntry e in t.Entries)
        {
            e.Music = 1110;
        }

        t.Save(p);
        Assert.False(t.IsModified);
        RomProject q = Reload(p);
        BattleMusicTable after = BattleMusicTable.Load(q)!;
        Assert.All(after.Entries, e => Assert.Equal(1110, e.Music));
        DiffGroup group = Assert.Single(RomDiff.Compare(RomProject.Open(path), q));
        Assert.Equal(("Musique de combat", rows), (group.Name, group.Entries.Count));

        foreach ((BattleMusicEntry e, int m) in after.Entries.Zip(before))
        {
            e.Music = m;
        }

        after.Save(q);
        Assert.Empty(RomDiff.Compare(RomProject.Open(path), q));
        after.Entries[0].Music = 5;
        Assert.Throws<InvalidOperationException>(() => after.Save(q));
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void Randomizer_ShufflesBattleMusic(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        List<int> Run(long seed)
        {
            var p = RomProject.Open(path);
            new Randomizer().Run(p, new RandomizerSettings { Seed = seed, ShouldRandomizeBattleMusic = true });
            return [.. BattleMusicTable.Load(p)!.Entries.Select(e => e.Music)];
        }

        var original = BattleMusicTable.Load(RomProject.Open(path))!.Entries.Select(e => e.Music).ToList();
        List<int> a = Run(1);
        Assert.Equal(a, Run(1));
        Assert.NotEqual(original, a);
        Assert.Equal(original.Distinct().Order(), a.Distinct().Order()); // same tracks, shuffled
        // Two battles with the same music keep the same music.
        Assert.Equal(original.Distinct().Count(), original.Zip(a).Distinct().Count());
    }
}
