using System.Buffers.Binary;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Randomizer;

namespace PokeDsStudio.Tests;

/// <summary>Shiny Pokémon rate (ARM9 code tweak), on the real ROMs.</summary>
public class ShinyRateTests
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

    /// <summary>
    /// Executes the test instruction (cmp or lsrs) and the branch that follows it, as the processor would,
    /// and returns true if the game considers the value (ID ^ secret ID ^ PID high ^ PID low) shiny.
    /// </summary>
    private static bool IsShinyFor(byte[] arm9, ShinyRate.Site site, int value)
    {
        int op = BinaryPrimitives.ReadUInt16LittleEndian(arm9.AsSpan(site.Offset));
        int branch = BinaryPrimitives.ReadUInt16LittleEndian(arm9.AsSpan(site.Offset + 2));
        int cond = (branch >> 8) & 0xF;
        bool isTaken;
        if ((op & 0xF800) == 0x2800)
        {
            bool isCarrySet = (uint)value >= (uint)(op & 0xFF); // cmp: C = no borrow
            isTaken = cond switch { 2 => isCarrySet, 3 => !isCarrySet, _ => throw new InvalidOperationException() };
        }
        else
        {
            Assert.Equal(0x0800, op & 0xF800);
            bool isZero = (value >> ((op >> 6) & 0x1F)) == 0; // lsrs: Z = zero result
            isTaken = cond switch { 0 => isZero, 1 => !isZero, _ => throw new InvalidOperationException() };
        }

        return site.IsShinyBranch ? isTaken : !isTaken;
    }

    [Theory]
    [InlineData("diamond", 2)]
    [InlineData("pearl", 2)]
    [InlineData("heartgold", 2)]
    [InlineData("soulsilver", 2)]
    [InlineData("black", 1)]
    [InlineData("white", 1)]
    [InlineData("black2", 1)]
    public void Original_HasExpectedSitesAndOdds(string name, int expectedSites)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        IReadOnlyList<ShinyRate.Site> sites = ShinyRate.FindSites(EncounterLocations.DecompressedArm9Copy(p.Rom));
        Assert.Equal(expectedSites, sites.Count);
        Assert.All(sites, s => Assert.Equal(8, s.Threshold));
        // The test function ("not shiny" branch); in Gen 4, plus the Pokémon creation loop.
        Assert.Single(sites, s => !s.IsShinyBranch);
        Assert.Equal(ShinyRate.OriginalOdds, ShinyRate.GetOdds(p));
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("black")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void SetOdds_PatchedCodeBehavesExactly(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        byte[] original = EncounterLocations.DecompressedArm9Copy(p.Rom);

        foreach (int odds in ShinyRate.SupportedOdds.Reverse())
        {
            ShinyRate.SetOdds(p, odds);
            RomProject reloaded = Reload(p);
            Assert.Equal(odds, ShinyRate.GetOdds(reloaded));

            byte[] arm9 = EncounterLocations.DecompressedArm9Copy(reloaded.Rom);
            int threshold = 65536 / odds;
            foreach (ShinyRate.Site site in ShinyRate.FindSites(arm9))
            {
                for (int v = 0; v < 65536; v += v < 300 ? 1 : 97)
                {
                    Assert.Equal(v < threshold, IsShinyFor(arm9, site, v));
                }
            }
            // Only the test instructions change.
            int compEnd = p.Rom.FindModuleParamsOffset() + 0x14; // zeroed by the ARM9 decompression
            int diff = Enumerable.Range(0, original.Length).Count(i => (i < compEnd || i >= compEnd + 4) && original[i] != arm9[i]);
            Assert.InRange(diff, 0, 4 * ShinyRate.FindSites(arm9).Count);
        }

        // Back to the original rate: the code is identical to the original again.
        ShinyRate.SetOdds(p, ShinyRate.OriginalOdds);
        byte[] restored = EncounterLocations.DecompressedArm9Copy(p.Rom);
        foreach (ShinyRate.Site site in ShinyRate.FindSites(original))
        {
            Assert.True(original.AsSpan(site.Offset, 4).SequenceEqual(restored.AsSpan(site.Offset, 4)));
        }
    }

    [Fact]
    public void Randomizer_AppliesShinyOdds()
    {
        if (Rom("black2") is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        var settings = new RandomizerSettings { Seed = 1, ShinyOdds = 64 };
        RandomizerResult result = new Randomizer().Run(p, settings);
        Assert.Equal(64, ShinyRate.GetOdds(Reload(p)));
        Assert.Contains("1 sur 64", result.Log.ToString());
    }
}
