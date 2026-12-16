using System.Buffers.Binary;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Core.Scripts;
using PokeDsStudio.Core.Statics;
using PokeDsStudio.Core.Trainers;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Tests;

/// <summary>Scripts, static Pokémon, Gen 5 starters and rivals (on real ROMs, via POKEDS_ROM_DIR).</summary>
public class StaticTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        if (string.IsNullOrEmpty(dir))
        {
            return null;
        }

        string path = Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    private static RomProject SaveAndReload(RomProject project, string tag, out string output)
    {
        output = Path.Combine(Path.GetTempPath(), $"pokeds_static_{tag}_{Guid.NewGuid():N}.nds");
        project.Save(output);
        return RomProject.Open(output);
    }

    // ------------------------------------------------------------------ Without ROM

    [Fact]
    public void ScriptParser_FollowsJumpsAndWritesInPlace()
    {
        // Table: 1 script at offset 6; Jump +2 → skips an "unknown" command 0xFFFF; SetVar; End.
        var data = new List<byte>();
        data.AddRange(BitConverter.GetBytes(2u));             // entry → 4 + 2 = 6
        data.AddRange(BitConverter.GetBytes((ushort)0xFD13));
        data.AddRange([0x16, 0x00]);
        data.AddRange(BitConverter.GetBytes(2)); // Jump +2 (6..11)
        data.AddRange([0xFF, 0xFF]);                          // never executed (12..13)
        data.AddRange([0x28, 0x00, 0x04, 0x80, 0x83, 0x01]);  // SetVar 0x8004 = 387 (14..19)
        data.AddRange([0x02, 0x00]);                          // End
        byte[] bytes = data.ToArray();
        byte[] original = bytes.ToArray();

        var script = ScriptFile.Parse(bytes, ScriptCommandTable.For(GameFamily.DiamondPearl));
        Assert.Equal(0, script.Errors);
        Assert.Equal([0x16, 0x28, 0x02], script.Commands.Select(c => (int)c.Opcode));
        ScriptCommand setVar = script.Commands[1];
        Assert.Equal(0x8004, script.ReadParam(setVar, 0));
        Assert.Equal(387, script.ReadParam(setVar, 1));

        script.WriteParam(setVar, 1, 25);
        Assert.Equal(25, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(18)));
        // Only the parameter changed.
        Assert.Equal(original.Length, bytes.Length);
        Assert.Equal([18, 19], Enumerable.Range(0, bytes.Length).Where(i => original[i] != bytes[i]));
    }

    [Theory]
    [InlineData(GameFamily.DiamondPearl)]
    [InlineData(GameFamily.Platinum)]
    [InlineData(GameFamily.HeartGoldSoulSilver)]
    [InlineData(GameFamily.BlackWhite)]
    [InlineData(GameFamily.Black2White2)]
    public void CommandTables_Load(GameFamily family)
    {
        var table = ScriptCommandTable.For(family);
        // End, still with no parameter.
        Assert.Equal([], table.ParameterSizes(0x02, new byte[4], 2)!);
        Assert.Equal(ScriptFlow.End, table.FlowOf(0x02).Flow);
    }

    // ------------------------------------------------------------------ Scripts (real ROMs)

    public static TheoryData<string, int> AllRoms
    {
        get
        {
            return new()
            {
                // ROM, maximum number of files whose decoding partly fails
                { "diamond", 2 }, { "pearl", 2 }, { "platinum", 5 }, { "heartgold", 2 }, { "soulsilver", 2 },
                { "black", 60 }, { "white", 60 }, { "black2", 140 }, { "white2", 140 },
            };
        }
    }

    [Theory]
    [MemberData(nameof(AllRoms))]
    public void Scripts_ParseWithoutChangingAnything(string rom, int maxErrorFiles)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        var table = ScriptCommandTable.For(project.Game.Family);
        byte[] raw = project.Rom.GetFile(project.Paths[GameFile.Scripts]);
        var narc = Narc.Parse(raw);
        var copies = narc.Files.Select(f => f.ToArray()).ToList();

        int withCode = 0;
        int errorFiles = 0;
        int commands = 0;
        for (int i = 0; i < narc.Count; i++)
        {
            var s = ScriptFile.Parse(narc[i], table);
            if (s.IsCodeless)
            {
                continue;
            }

            withCode++;
            commands += s.Commands.Count;
            if (s.Errors > 0)
            {
                errorFiles++;
            }

            Assert.Equal(copies[i], narc[i]);
        }

        Assert.True(withCode > 300, $"{withCode} script files");
        Assert.True(commands > 20000, $"{commands} commandes");
        Assert.True(errorFiles <= maxErrorFiles, $"{errorFiles} files with errors");
        // Archive round trip.
        Assert.Equal(raw, narc.ToBytes());
    }

    [Theory]
    [MemberData(nameof(AllRoms))]
    public void Statics_SaveWithoutChangeKeepsScriptsIdentical(string rom, int _)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        byte[] before = project.Rom.GetFile(project.Paths[GameFile.Scripts]).ToArray();
        List<StaticEncounter> statics = project.LoadStaticEncounters();
        Assert.NotEmpty(statics);
        project.SaveStaticEncounters(statics);
        Assert.False(project.IsDirty);
        Assert.Equal(before, project.GetNarc(GameFile.Scripts).ToBytes());
    }

    // ------------------------------------------------------------------ Known values

    public static TheoryData<string, StaticKind, int, int, string> KnownStatics
    {
        get
        {
            return new()
            {
                // ROM, kind, species, level (0 = egg), location (start)
                { "diamond", StaticKind.Battle, 483, 47, "Spear Pillar" },     // Dialga (variable chosen according to the version)
                { "pearl", StaticKind.Battle, 484, 47, "Spear Pillar" },       // Palkia
                { "diamond", StaticKind.Battle, 487, 70, "Turnback Cave" },
                { "diamond", StaticKind.Battle, 479, 15, "Old Chateau" },      // Rotom
                { "diamond", StaticKind.Gift, 133, 5, "Hearthome City" },      // Eevee
                { "diamond", StaticKind.Egg, 447, 0, "Iron Island" },          // Riolu Egg
                { "heartgold", StaticKind.Battle, 150, 70, "Cerulean Cave" },
                { "heartgold", StaticKind.Battle, 250, 45, "Bell Tower" },     // Ho-Oh: level in a variable
                { "heartgold", StaticKind.Battle, 101, 23, "Team Rocket HQ" }, // Electrode (trap)
                { "heartgold", StaticKind.Gift, 147, 15, "Dragon" },           // Dratini
                { "heartgold", StaticKind.Gift, 252, 5, "Saffron City" },      // Treecko (choice by variable)
                { "heartgold", StaticKind.Egg, 179, 0, "Violet City" },        // Mareep Egg
                { "diamond", StaticKind.Battle, 396, 2, "Lake Verity" },       // Starly, first battle
                { "diamond", StaticKind.Roaming, 481, 50, "Sinnoh" },          // Mesprit
                { "diamond", StaticKind.Roaming, 488, 50, "Sinnoh" },          // Cresselia
                { "pearl", StaticKind.Roaming, 488, 50, "Sinnoh" },
                { "heartgold", StaticKind.Gift, 1, 5, "Pallet" },              // Kanto starters (shared subroutine)
                { "heartgold", StaticKind.Gift, 7, 5, "Pallet" },
                { "heartgold", StaticKind.Roaming, 243, 40, "Johto" },         // Raikou
                { "heartgold", StaticKind.Roaming, 381, 35, "Kanto" },         // Latios
                { "soulsilver", StaticKind.Roaming, 380, 35, "Kanto" },
                { "heartgold", StaticKind.Egg, 175, 0, "Œuf Mystère" },        // Togepi
                { "black", StaticKind.Roaming, 642, 40, "Unys" },              // Thundurus
                { "white", StaticKind.Roaming, 641, 40, "Unys" },              // Tornadus
                { "black", StaticKind.Gift, 566, 25, "Fossile" },              // Archen
                { "black2", StaticKind.Gift, 566, 25, "Fossile" },
                { "black2", StaticKind.Gift, 570, 25, "Driftveil" },           // N's Zorua
                { "black2", StaticKind.Battle, 612, 60, "Nature Preserve" },   // Shiny Haxorus
                { "black2", StaticKind.Battle, 646, 55, "Giant Chasm" },       // Black and White Kyurem
                { "black", StaticKind.Battle, 494, 15, "Liberty Garden" },     // Victini
                { "black", StaticKind.Battle, 571, 25, "Lostlorn Forest" },    // Zoroark
                { "black", StaticKind.Battle, 643, 50, "N's Castle" },         // Reshiram
                { "black", StaticKind.Gift, 570, 10, "Castelia City" },        // Zorua
                { "black", StaticKind.Egg, 636, 0, "Route 18" },               // Larvesta Egg
                { "black2", StaticKind.Battle, 646, 70, "Giant Chasm" },       // Kyurem
                { "black2", StaticKind.Battle, 377, 65, "Rock Peak Chamber" }, // Regirock
                { "black2", StaticKind.Gift, 133, 10, "Castelia City" },       // Eevee
                { "black2", StaticKind.Egg, 440, 0, "Nacrene" },               // Happiny Egg
            };
        }
    }

    [Theory]
    [MemberData(nameof(KnownStatics))]
    public void Statics_KnownValues(string rom, StaticKind kind, int species, int level, string location)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        List<StaticEncounter> statics = RomProject.Open(path).LoadStaticEncounters();
        Assert.Contains(statics, s => s.Kind == kind && s.Species == species && s.Level == level
            && s.Location.StartsWith(location, StringComparison.Ordinal));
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
    public void Statics_ExcludeStarterGiftsAndHaveValidValues(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        int[] starters = Starters.Originals(project.Game.Family);
        int max = GameFiles.SpeciesCount(project.Game);
        foreach (StaticEncounter s in project.LoadStaticEncounters())
        {
            Assert.InRange(s.Species, 1, max);
            Assert.True(s.Occurrences >= 1 || s.CodeSlot >= 0);
            if (s.Kind == StaticKind.Egg)
            {
                Assert.False(s.HasLevel);
            }
            else if (s.HasLevel)
            {
                Assert.InRange(s.Level, 1, 100);
            }

            if (s.Kind != StaticKind.Battle)
            {
                Assert.DoesNotContain(s.Species, starters);
            }
        }
    }

    // ------------------------------------------------------------------ Modification

    [Theory]
    [InlineData("diamond", 483, 47)]   // species via SetVar (two variables: Dialga/Palkia)
    [InlineData("heartgold", 250, 45)] // species and level via SetVar (Ho-Oh 45 or 70)
    [InlineData("heartgold", 150, 70)] // hardcoded values
    [InlineData("black", 494, 15)]
    [InlineData("black2", 646, 70)]
    public void Statics_ModifySaveReload(string rom, int species, int level)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        List<StaticEncounter> statics = project.LoadStaticEncounters();
        StaticEncounter target = statics.First(s => s.Species == species && s.Level == level);
        int otherCount = statics.Count;
        int levelRefs = target.HasLevel ? 1 : 0;
        target.Species = 25;
        target.Level = level - 5;
        project.SaveStaticEncounters(statics);
        Assert.True(project.IsDirty);

        RomProject reloaded = SaveAndReload(project, rom, out string? output);
        try
        {
            List<StaticEncounter> after = reloaded.LoadStaticEncounters();
            Assert.Equal(otherCount, after.Count);
            StaticEncounter changed = after.Single(s => s.ScriptFile == target.ScriptFile && s.Kind == target.Kind && s.Species == 25);
            Assert.Equal(level - 5, changed.Level);
            Assert.Equal(target.Occurrences, changed.Occurrences);
            Assert.DoesNotContain(after, s => s.ScriptFile == target.ScriptFile && s.Species == species && s.Level == level);
            Assert.True(levelRefs == 0 || changed.HasLevel);
        }
        finally
        {
            File.Delete(output);
        }
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("pearl")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("soulsilver")]
    [InlineData("black")]
    [InlineData("white")]
    public void Roamers_AndMysteryEgg_EditReload(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        List<StaticEncounter> statics = project.LoadStaticEncounters();
        var roamers = statics.Where(s => s.Kind == StaticKind.Roaming).ToList();
        bool isShared = project.Game.Generation == 5; // a single level for both roamers
        int[] species = [300, 151, 493, 25, 143];
        for (int i = 0; i < roamers.Count; i++)
        {
            roamers[i].Species = species[i];
            roamers[i].Level = isShared ? 33 : 60 + i;
        }

        StaticEncounter? egg = statics.FirstOrDefault(s => s.Location == "Œuf Mystère");
        if (egg is not null)
        {
            egg.Species = 133;
        }

        project.SaveStaticEncounters(statics);
        RomProject reloaded = SaveAndReload(project, rom, out string? output);
        try
        {
            List<StaticEncounter> after = reloaded.LoadStaticEncounters();
            Assert.Equal(statics.Count, after.Count);
            Assert.Equal(roamers.Select(r => (r.Species, r.Level)), after.Where(s => s.Kind == StaticKind.Roaming).Select(r => (r.Species, r.Level)));
            if (egg is not null)
            {
                Assert.Equal(133, after.Single(s => s.Location == "Œuf Mystère").Species);
            }
            // The rewritten form of the code can still be modified.
            StaticEncounter first = after.First(s => s.Kind == StaticKind.Roaming);
            first.Species = 649 > GameFiles.SpeciesCount(reloaded.Game) ? 487 : 649;
            reloaded.SaveStaticEncounters(after);
            Assert.Contains(reloaded.LoadStaticEncounters(), s => s.Kind == StaticKind.Roaming && s.Species == first.Species);
            // Two identical roamers: rejected.
            first.Species = after.Last(s => s.Kind == StaticKind.Roaming).Species;
            Assert.Throws<InvalidOperationException>(() => reloaded.SaveStaticEncounters(after));
            // The comparison finds every change, without inventing any.
            List<DiffGroup> diff = PokeDsStudio.Core.Projects.RomDiff.Compare(RomProject.Open(path), reloaded);
            DiffGroup group = diff.Single(g => g.Name == "Pokémon fixes");
            Assert.Equal(roamers.Count + (egg is null ? 0 : 1), group.Entries.Count);
        }
        finally
        {
            File.Delete(output);
        }
    }

    [Fact]
    public void KantoStarter_ComparisonsFollowTheSpecies()
    {
        if (Rom("heartgold") is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        List<StaticEncounter> statics = project.LoadStaticEncounters();
        StaticEncounter bulbasaur = statics.Single(s => s.Kind == StaticKind.Gift && s.Species == 1);
        bulbasaur.Species = 152;
        project.SaveStaticEncounters([bulbasaur]);
        var script = ScriptFile.Parse(project.GetNarc(GameFile.Scripts)[740], ScriptCommandTable.For(GameFamily.HeartGoldSoulSilver));
        // SetVar 0x8004; comparisons (correct Poké Ball removed from the table); cry and image.
        Assert.DoesNotContain(script.Commands, c => c.Opcode is 0x29 or 0x11 && script.ReadParam(c, 0) == 0x8004 && script.ReadParam(c, 1) == 1);
        Assert.True(script.Commands.Count(c => c.Opcode == 0x11 && script.ReadParam(c, 0) == 0x8004 && script.ReadParam(c, 1) == 152) >= 2);
        Assert.Contains(script.Commands, c => c.Opcode == 0x4C && script.ReadParam(c, 0) == 152);
        Assert.Contains(script.Commands, c => c.Opcode == 0x1C4 && script.ReadParam(c, 0) == 152);
    }

    [Fact]
    public void Statics_VariableLevelsKeepTheirDifference()
    {
        // Ho-Oh (HG): SetVar level = 45 or 70 depending on progress; +10 → 55 and 80.
        if (Rom("heartgold") is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        List<StaticEncounter> statics = project.LoadStaticEncounters();
        StaticEncounter hooh = statics.First(s => s.Species == 250);
        hooh.Level += 10;
        project.SaveStaticEncounters(statics);
        RomProject reloaded = SaveAndReload(project, "levels", out string? output);
        try
        {
            Assert.Contains(reloaded.LoadStaticEncounters(), s => s.Species == 250 && s.Level == 55);
            byte[] data = reloaded.GetNarc(GameFile.Scripts)[hooh.ScriptFile];
            var script = ScriptFile.Parse(data, ScriptCommandTable.For(GameFamily.HeartGoldSoulSilver));
            var values = script.Commands.Where(c => c.Opcode == 0x29 && c.ParamSizes.Length == 2)
                .Select(c => script.ReadParam(c, 1)).ToList();
            Assert.Contains(55, values);
            Assert.Contains(80, values);
        }
        finally
        {
            File.Delete(output);
        }
    }

    // ------------------------------------------------------------------ Gen 5 starters

    [Theory]
    [InlineData("black")]
    [InlineData("white")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void Gen5Starters_AreWrittenEverywhere(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        Assert.True(Starters.IsSupported(project));
        Assert.Equal([495, 498, 501], Starters.Load(project)!);
        IReadOnlyList<StarterLocation> locations = Starters.FindLocations(project);
        Assert.Contains(locations, l => l.IsTrio && l.Overlay is not null && l.Size == 2);
        Assert.True(locations.Count(l => l.Script is not null) >= 9, $"{locations.Count} emplacements");
        // The three starters appear in the scripts.
        Assert.Equal([0, 1, 2], locations.Where(l => !l.IsTrio).Select(l => l.Slot).Distinct().Order());

        int[] chosen = [25, 133, 147];
        Starters.Save(project, chosen);
        RomProject reloaded = SaveAndReload(project, rom, out string? output);
        try
        {
            Narc scripts = reloaded.GetNarc(GameFile.Scripts);
            foreach (StarterLocation loc in locations)
            {
                byte[] data = loc.Script is { } f ? scripts[f] : reloaded.Rom.GetOverlay(loc.Overlay!.Value);
                if (loc.IsTrio)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        Assert.Equal(chosen[i], BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(loc.Offset + i * 2)));
                    }
                }
                else
                {
                    Assert.Equal(chosen[loc.Slot], BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(loc.Offset)));
                }
            }
            // No original "starter gift" is recognized anymore.
            Assert.False(Starters.IsSupported(reloaded));
        }
        finally
        {
            File.Delete(output);
        }
    }

    // ------------------------------------------------------------------ Rivals and randomizer

    [Theory]
    [InlineData("diamond", 24)]
    [InlineData("heartgold", 24)]
    [InlineData("black", 24)]
    [InlineData("black2", 30)]
    public void Rivals_AreFound(string rom, int mainRivalBattles)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        IReadOnlyList<RivalGroup> groups = RivalBattles.Find(RomProject.Open(path));
        Assert.Contains(groups, g => g.Trainers.Count == mainRivalBattles
            && g.Slots.Select(s => s.StarterIndex).Distinct().Count() == 3);
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void Randomizer_StaticsAndRivalStarters(string rom)
    {
        if (Rom(rom) is not { } path)
        {
            return;
        }

        var project = RomProject.Open(path);
        List<StaticEncounter> originalStatics = project.LoadStaticEncounters();
        var settings = new RandomizerSettings
        {
            Seed = 42,
            Starters = StartersMode.Custom,
            CustomStarters = [1, 4, 7], // Bulbasaur, Charmander, Squirtle: known lines
            TrainerPokemon = TrainerPokemonMode.Random,
        };
        var randomizer = new Randomizer(
        [
            new StaticPokemonStep(new StaticPokemonOptions(StaticPokemonMode.LegendaryForLegendary, 110)),
            new RivalStartersStep(true),
        ]);
        RandomizerResult result = randomizer.Run(project, settings);
        Assert.Empty(result.Log.Warnings);

        RomProject reloaded = SaveAndReload(project, "rando_" + rom, out string? output);
        try
        {
            // Static Pokémon: legendaries replaced by legendaries, the others by non-legendaries.
            // (One-to-one comparison only if no grouping changed: two Pokémon of the same
            // script that became identical are merged on reload.)
            List<StaticEncounter> after = reloaded.LoadStaticEncounters();
            Assert.True(after.Count >= originalStatics.Count - 3, $"{after.Count} / {originalStatics.Count}");
            if (after.Count == originalStatics.Count)
            {
                for (int i = 0; i < after.Count; i++)
                {
                    Assert.Equal(originalStatics[i].ScriptFile, after[i].ScriptFile);
                    Assert.Equal(RandomizerContext.IsLegendary(originalStatics[i].Species), RandomizerContext.IsLegendary(after[i].Species));
                    if (originalStatics[i].HasLevel)
                    {
                        Assert.Equal(Math.Clamp((int)Math.Round(originalStatics[i].Level * 1.1), 1, 100), after[i].Level);
                    }
                }
            }

            // Rivals: each Pokémon of a starter line became the matching stage of the new line.
            var trainers = reloaded.LoadTrainers().ToDictionary(t => t.Index);
            int[][] lines = [[1, 2, 3], [4, 5, 6], [7, 8, 9]];
            foreach (RivalSlot slot in RivalBattles.Find(project).SelectMany(g => g.Slots))
            {
                Assert.Equal(lines[slot.StarterIndex][slot.Stage], trainers[slot.Trainer].Team[slot.Slot].Species);
            }
        }
        finally
        {
            File.Delete(output);
        }
    }
}
