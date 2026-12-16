using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Text;

namespace PokeDsStudio.Tests;

public class CoreTests
{
    private static readonly List<string> s_sampleLines =
    [
        "Bulbizarre",
        @"Salut ! Bienvenue dans le monde des Pokémon !\nJe m’appelle {0100:0000,0001}.",
        @"Ligne 1\rLigne 2\fNouvelle boîte… ♂♀ 100% 《ok》 é à ç Œ",
        "",
        "Code brut : \\x0000 et cœur",
    ];

    [Fact]
    public void Gen4Text_RoundTrip()
    {
        Gen4TextCodec codec = Gen4TextCodec.Instance;
        var bank = new TextBank([.. s_sampleLines]) { Gen4Seed = 0x1234 };
        TextBank decoded = codec.Decode(codec.Encode(bank));
        Assert.Equal(s_sampleLines, decoded.Lines);
    }

    [Fact]
    public void Gen4Text_UsesWesternCharacterCodes()
    {
        ushort[] chars = Gen4TextCodec.Instance.StringToChars("Aa0 !");
        Assert.Equal(new ushort[] { 0x012B, 0x0145, 0x0121, 0x01DE, 0x01AB, 0xFFFF }, chars);
    }

    /// <summary>First and last characters of each block of the font.</summary>
    [Fact]
    public void Gen4Text_UsesJapaneseAndKoreanCharacterCodes()
    {
        ushort[] chars = Gen4TextCodec.Instance.StringToChars("ぁんァンｚ가힝ᄀ쬬");
        Assert.Equal(new ushort[] { 0x0002, 0x0051, 0x0052, 0x00A1, 0x00DF, 0x0400, 0x0D2D, 0x0D31, 0x0D65, 0xFFFF }, chars);
    }

    [Fact]
    public void Gen4Text_KeyboardAliases()
    {
        Gen4TextCodec codec = Gen4TextCodec.Instance;
        TextBank decoded = codec.Decode(codec.Encode(new TextBank(["C'est \"ça\" «ici»"])));
        Assert.Equal("C’est ”ça” 《ici》", decoded[0]);
    }

    [Fact]
    public void Gen4Text_RejectsUnknownCharacters()
    {
        Assert.Throws<FormatException>(() => Gen4TextCodec.Instance.StringToChars("emoji 😀"));
    }

    [Fact]
    public void Gen5Text_RoundTrip()
    {
        Gen5TextCodec codec = Gen5TextCodec.Instance;
        var lines = s_sampleLines.Concat(["Accolades \\{littérales\\} et [crochets]"]).ToList();
        TextBank decoded = codec.Decode(codec.Encode(new TextBank([.. lines])));
        Assert.Equal(lines, decoded.Lines);
    }

    [Theory]
    [InlineData("CPUF", GameVersion.Platinum, GameLanguage.French, 4)]
    [InlineData("IPKE", GameVersion.HeartGold, GameLanguage.English, 4)]
    [InlineData("IPGJ", GameVersion.SoulSilver, GameLanguage.Japanese, 4)]
    [InlineData("ADAD", GameVersion.Diamond, GameLanguage.German, 4)]
    [InlineData("IRBO", GameVersion.Black, GameLanguage.English, 5)]
    [InlineData("IRDF", GameVersion.White2, GameLanguage.French, 5)]
    public void GameDetection(string code, GameVersion version, GameLanguage language, int generation)
    {
        GameInfo game = GameDetector.Detect(code)!;
        Assert.Equal(version, game.Version);
        Assert.Equal(language, game.Language);
        Assert.Equal(generation, game.Generation);
    }

    [Fact]
    public void GameDetection_RejectsOtherGames()
    {
        Assert.Null(GameDetector.Detect("AMCE"));
    }

    [Theory]
    [InlineData(4, PokemonPersonal.SizeGen4)]
    [InlineData(5, PokemonPersonal.SizeBw)]
    [InlineData(5, PokemonPersonal.SizeB2W2)]
    public void Personal_ReadWritePreservesBytes(int generation, int size)
    {
        byte[] raw = CompressionTests.MakeData(size, size);
        var p = PokemonPersonal.Read(generation, 1, raw);
        Assert.Equal(raw, p.Write());

        p.BaseStats[(int)StatIndex.Speed] = 200;
        p.Abilities[0] = 42;
        p.TmCompatibility[5] = !p.TmCompatibility[5];
        var again = PokemonPersonal.Read(generation, 1, p.Write());
        Assert.Equal(200, again.BaseStats[(int)StatIndex.Speed]);
        Assert.Equal(42, again.Abilities[0]);
        Assert.Equal(p.TmCompatibility, again.TmCompatibility);
    }
}
