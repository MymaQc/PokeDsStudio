using System.IO.Compression;
using System.Text;
using PokeDsStudio.Core.Randomizer;

namespace PokeDsStudio.Tests;

/// <summary>Compact share codes (only the modified options) and compatibility with the old full codes.</summary>
public class ShareCodeTests
{
    [Fact]
    public void DefaultSettings_GiveShortCode()
    {
        var s = new RandomizerSettings { Seed = 123456789 };
        string code = s.ToShareCode();
        Assert.True(code.Length < 40, code);
        Assert.Equal(s, RandomizerSettings.FromShareCode(code));
    }

    [Fact]
    public void EveryPreset_RoundTrips()
    {
        foreach (RandomizerPreset preset in RandomizerPresets.All)
        {
            RandomizerSettings s = RandomizerPresets.Apply(preset, 42);
            string code = s.ToShareCode();
            Assert.Equal(s, RandomizerSettings.FromShareCode(code));
            Assert.True(code.Length < 600, $"{preset.Name} : {code.Length} characters");
        }
    }

    [Fact]
    public void OldFullCode_StillLoads()
    {
        // Old format: full JSON (all options), compressed the same way.
        var s = new RandomizerSettings { Seed = 99, WildPokemon = WildPokemonMode.AreaOneToOne, HasSmartTrainerAi = true };
        byte[] json = Encoding.UTF8.GetBytes(s.ToJson());
        using (var ms = new MemoryStream())
        {
            using (var z = new DeflateStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
            {
                z.Write(json);
            }

            string code = "PDS1-" + Convert.ToBase64String(ms.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            Assert.Equal(s, RandomizerSettings.FromShareCode(code));
        }
    }
}
