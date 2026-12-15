using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Text;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Trades;

/// <summary>Reading/writing of in-game trades (extension methods of <see cref="RomProject"/>).</summary>
public static class TradeData
{
    /// <summary>Trade archive by game (Western versions).</summary>
    public static string TradePath(GameInfo game)
    {
        return game.Family switch
        {
            GameFamily.DiamondPearl or GameFamily.Platinum => "fielddata/pokemon_trade/fld_trade.narc",
            GameFamily.HeartGoldSoulSilver => "a/1/1/2",
            GameFamily.BlackWhite => "a/1/6/5",
            _ => "a/1/6/3",
        };
    }

    /// <summary>
    /// Text bank of nicknames and trainer names (DP 326, HGSS 200, BW 35, B2W2 37 verified;
    /// Platinum 370 per the documentation, unverified). Checked by the shape of its content.
    /// </summary>
    public static int DefaultTextBank(GameInfo game)
    {
        return game.Family switch
        {
            GameFamily.DiamondPearl => 326,
            GameFamily.Platinum => 370,
            GameFamily.HeartGoldSoulSilver => 200,
            GameFamily.BlackWhite => 35,
            _ => 37,
        };
    }

    /// <summary>True if the trade archive exists and has the expected format.</summary>
    public static bool HasTrades(this RomProject p)
    {
        string path = TradePath(p.Game);
        if (!p.Rom.FileExists(path))
        {
            return false;
        }

        try
        {
            var narc = Narc.Parse(p.Rom.GetFile(path));
            return narc.Count > 0 && narc.Files.All(f => InGameTrade.IsValidSize(p.Game.Generation, f.Length));
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Reads every in-game trade of the ROM, or an empty list if the game has none.</summary>
    public static List<InGameTrade> LoadTrades(this RomProject p)
    {
        if (!p.HasTrades())
        {
            return [];
        }

        var narc = Narc.Parse(p.Rom.GetFile(TradePath(p.Game)));
        var trades = narc.Files.Select((f, i) => InGameTrade.Read(p.Game.Generation, i, f)).ToList();

        // Text lines: Gen 4 = nicknames then trainer names; Gen 5 = numbers within the entry.
        if (p.Game.Generation == 4)
        {
            foreach (InGameTrade t in trades)
            {
                t.NicknameLine = t.Index;
                t.OtNameLine = trades.Count + t.Index;
            }
        }

        int? bank = TextBank(p, trades);
        if (bank is not null)
        {
            List<string> lines = p.GetText(bank.Value).Lines;
            foreach (InGameTrade t in trades)
            {
                t.Nickname = lines.ElementAtOrDefault(t.NicknameLine);
                t.OtName = lines.ElementAtOrDefault(t.OtNameLine);
            }
        }

        return trades;
    }

    /// <summary>Writes the trades (archive rewritten in the in-memory ROM) and their texts.</summary>
    public static void SaveTrades(this RomProject p, IEnumerable<InGameTrade> trades)
    {
        string path = TradePath(p.Game);
        var narc = Narc.Parse(p.Rom.GetFile(path));
        var list = trades.ToList();
        foreach (InGameTrade t in list)
        {
            narc[t.Index] = t.Write();
        }

        p.Rom.SetFile(path, narc.ToBytes());

        int? bank = TextBank(p, LoadRaw(p, narc));
        if (bank is null)
        {
            return;
        }

        TextBank text = p.GetText(bank.Value);
        bool hasChanged = false;
        foreach (InGameTrade t in list)
        {
            hasChanged |= SetLine(text, t.NicknameLine, t.Nickname);
            hasChanged |= SetLine(text, t.OtNameLine, t.OtName);
        }

        if (hasChanged)
        {
            p.MarkTextDirty(bank.Value);
        }
    }

    private static bool SetLine(Text.TextBank text, int line, string? value)
    {
        if (value is null || line < 0 || line >= text.Count || text[line] == value)
        {
            return false;
        }

        text[line] = value;
        return true;
    }

    private static List<InGameTrade> LoadRaw(RomProject p, Narc narc)
    {
        var trades = narc.Files.Select((f, i) => InGameTrade.Read(p.Game.Generation, i, f)).ToList();
        if (p.Game.Generation == 4)
        {
            foreach (InGameTrade t in trades)
            {
                t.NicknameLine = t.Index;
                t.OtNameLine = trades.Count + t.Index;
            }
        }

        return trades;
    }

    /// <summary>Text bank of the trades, if it has the expected shape (otherwise null).</summary>
    private static int? TextBank(RomProject p, List<InGameTrade> trades)
    {
        int bank = DefaultTextBank(p.Game);
        try
        {
            if (!p.Has(GameFile.TextSystem) || bank >= p.GetNarc(GameFile.TextSystem).Count)
            {
                return null;
            }

            List<string> lines = p.GetText(bank).Lines;
            bool isValid = p.Game.Generation == 4
                ? lines.Count == trades.Count * 2
                : trades.All(t => t.NicknameLine < lines.Count && t.OtNameLine < lines.Count);
            // Nicknames are short and contain no text commands.
            isValid &= trades.Take(4).All(t => lines[t.NicknameLine].Length is > 0 and <= 12 && !lines[t.NicknameLine].Contains('{'));
            return isValid ? bank : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Maximum length of a nickname and of a trainer name (characters).</summary>
    public const int MaxNicknameLength = 10;

    /// <summary>Maximum number of characters of an Original trainer name.</summary>
    public const int MaxOtNameLength = 7;
}
