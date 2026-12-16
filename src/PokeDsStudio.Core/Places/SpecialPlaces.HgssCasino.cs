using System.Globalization;
using System.Text.RegularExpressions;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Maps;
using PokeDsStudio.Core.Scripts;
using PokeDsStudio.Core.Text;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Places;

// HGSS: prizes of the Goldenrod City and Celadon City Game Corners, written in the scripts of the prize exchange
// counter.
public sealed partial class SpecialPlaces
{
    private const ushort CSetVar = 0x29;
    private const ushort CSetVarSpecies = 0x2B;
    private const ushort CCompare = 0x11;
    private const ushort CJumpIf = 0x1C;
    private const ushort CJump = 0x16;
    private const ushort CGivePokemon = 0x89;
    private const ushort CTakeCoins = 0x79;
    private const ushort CBagHasRoom = 0x7F;
    private const ushort CMenu = 0x2EE;
    private const ushort CMenuEntry = 0x2EF;
    private const int CoinVar = 0x8006;
    private const int ChoiceVar = 0x8008;

    /// <summary>The command that takes the coins reads any number from 0x4000 upwards as a variable.</summary>
    private const int MaxPrice = 0x3FFF;

    /// <summary>
    /// The counter shows menus (one text line per prize: name and price written out in full), then each choice
    /// jumps to a block that stores the item or species in a variable. Further on, the price is compared with the
    /// player's coins, then deducted. The script is followed from each block to find all the copies of the item,
    /// species and price; the menu line is rewritten with the new name and price.
    /// </summary>
    private static PlaceTable? HgssCasino(RomProject p)
    {
        if (!p.Has(GameFile.Scripts))
        {
            return null;
        }

        Narc narc = p.GetNarc(GameFile.Scripts);
        var table = ScriptCommandTable.For(p.Game.Family);
        List<MapHeader> headers = MapHeaders.Load(p);
        string[] cities = ["Céladopole", "Doublonville"]; // script order
        var groups = new List<PlaceGroup>();
        for (int f = 0; f < narc.Count; f++)
        {
            var s = ScriptFile.Parse(narc[f], table);
            if (s.IsCodeless || s.Commands.Count(c => c.Opcode == CTakeCoins) < 8 || s.Commands.All(c => c.Opcode != CGivePokemon))
            {
                continue;
            }

            if (headers.FirstOrDefault(h => h.ScriptFile == f) is not { } header)
            {
                continue;
            }

            List<PlaceSection> found = ReadCounter(p, s, f, header.TextBank);
            // Western versions: a third counter, left over from the Japanese version, is no longer linked to any door
            // and its texts are empty.
            if (found.Count == 0 || found.SelectMany(x => x.Rows).Any(r => r.Caption is { } c && !s_menuPattern.IsMatch(p.GetText(c.Bank)[c.Line])))
            {
                continue;
            }

            string place = EncounterLocations.LoadLocationNames(p).ElementAtOrDefault(header.LocationName) ?? "";
            groups.Add(new PlaceGroup(cities[Math.Min(groups.Count, 1)], place, found));
        }

        groups.Reverse();
        return groups.Count is 0 or > 2 ? null : new PlaceTable("Casino",
            "Lots des deux Casinos et leur prix en jetons. Le menu du jeu (nom et prix) est réécrit en même temps. Dans un même Casino, deux Pokémon identiques ne sont pas permis. Doublonville : Abo dans HeartGold, Sabelette dans SoulSilver.",
            PlaceContent.Prizes, groups);
    }

    private static List<PlaceSection> ReadCounter(RomProject p, ScriptFile s, int file, int bank)
    {
        IReadOnlyList<ScriptCommand> c = s.Commands;
        var at = Enumerable.Range(0, c.Count).ToDictionary(i => c[i].Offset);
        int Target(int i)
        {
            return c[i].ParamOffsets[^1] + 4 + s.ReadParam(c[i], c[i].ParamSizes.Length - 1);
        }

        // Menus: choice no. k → text, then "if the choice is k, go to…".
        var lines = new Dictionary<int, (int Line, int Menu)>();
        int menuNumber = 0;
        var menu = new Dictionary<int, int>();
        for (int i = 0; i + 1 < c.Count; i++)
        {
            if (c[i].Opcode == CMenu)
            {
                menu.Clear();
                menuNumber = i;
            }
            else if (c[i].Opcode == CMenuEntry)
            {
                menu[s.ReadParam(c[i], 2)] = s.ReadParam(c[i], 0);
            }
            else if (c[i].Opcode == CCompare && s.ReadParam(c[i], 0) == ChoiceVar && c[i + 1].Opcode == CJumpIf
                && menu.TryGetValue(s.ReadParam(c[i], 1), out int line))
            {
                lines.TryAdd(Target(i + 1), (line, menuNumber));
            }
        }

        var source = PlaceSource.Game(GameFile.Scripts, file);
        var r = new Reader(p, source, s.Data);
        var items = new List<PlaceRow>();
        var held = new List<PlaceRow>();
        var pokemon = new List<PlaceRow>();
        PlaceRow? level = null;
        int firstItemMenu = -1; // the 1st item menu is the TM one, the 2nd is the held items one (whatever the prizes)
        foreach ((int start, (int line, int menuOf)) in lines.OrderBy(l => l.Key))
        {
            if (!at.TryGetValue(start, out int first) || c[first].ParamSizes.Length != 2)
            {
                continue;
            }

            bool isSpecies = c[first].Opcode == CSetVarSpecies;
            if (!isSpecies && !(c[first].Opcode == CSetVar && first + 2 < c.Count && c[first + 2].Opcode == CBagHasRoom))
            {
                continue;
            }

            int variable = s.ReadParam(c[first], 0);
            int value = s.ReadParam(c[first], 1);
            (List<int> copies, List<int> prices, List<int> levels) = Follow(first, variable, value, isSpecies);
            if (prices.Count == 0 || prices.Select(o => U16(s.Data, o)).Distinct().Count() != 1)
            {
                continue;
            }

            copies.AddRange(c.Where(x => x.Opcode == CCompare && s.ReadParam(x, 0) == variable && s.ReadParam(x, 1) == value).Select(x => x.ParamOffsets[1]));
            PlaceField price = r.Number(prices[0], 2, "Jetons", 1, MaxPrice);
            price.Copies = [.. prices.Skip(1)];
            PlaceField what = isSpecies ? r.Species(c[first].ParamOffsets[1]) : r.Item(c[first].ParamOffsets[1]);
            what.Copies = [.. copies.Distinct()];
            if (!isSpecies && firstItemMenu < 0)
            {
                firstItemMenu = menuOf;
            }

            List<PlaceRow> rows = isSpecies ? pokemon : menuOf == firstItemMenu ? items : held;
            if (isSpecies && levels.Count == 1)
            {
                level ??= new PlaceRow("Tous les Pokémon", r.Number(levels[0], 2, "Niveau", 1, 100));
            }

            rows.Add(new PlaceRow($"n°{rows.Count + 1}", what, price) { Caption = new MenuCaption(bank, line) });
        }

        var sections = new List<PlaceSection>();
        if (items.Count > 0)
        {
            sections.Add(new PlaceSection("Capsules techniques", null, items));
        }

        if (held.Count > 0)
        {
            sections.Add(new PlaceSection("Objets à tenir", null, held));
        }

        if (pokemon.Count > 0)
        {
            sections.Add(new PlaceSection("Pokémon", null, pokemon) { HasDistinctSpecies = true });
        }

        if (level is not null)
        {
            sections.Add(new PlaceSection("Niveau des Pokémon", "Le même pour tous les Pokémon de ce comptoir.", [level]));
        }

        return sections;

        // Follows the script from a block, the variable being equal to "value": comparisons with this variable are
        // resolved, the others are explored on both sides. Stops on returning to the menu or when the variable changes.
        (List<int> Copies, List<int> Prices, List<int> Levels) Follow(int first, int variable, int value, bool isSpecies)
        {
            List<int> copies = [];
            List<int> prices = [];
            List<int> levels = [];
            var seen = new HashSet<int>();
            var todo = new Stack<int>([first + 1]);
            while (todo.Count > 0)
            {
                for (int i = todo.Pop(); i < c.Count && seen.Add(i); i++)
                {
                    ScriptCommand x = c[i];
                    if (x.Opcode is CMenu or 0x02 or 0x1B || x.Opcode is CSetVar or CSetVarSpecies && s.ReadParam(x, 0) == variable)
                    {
                        break;
                    }

                    if (x.Opcode == CTakeCoins)
                    {
                        prices.Add(x.ParamOffsets[0]);
                    }
                    else if (x.Opcode == CCompare && s.ReadParam(x, 0) == CoinVar)
                    {
                        prices.Add(x.ParamOffsets[1]);
                    }
                    else if (x.Opcode == CGivePokemon)
                    {
                        levels.Add(x.ParamOffsets[1]);
                    }
                    else if (x.Opcode == CCompare && s.ReadParam(x, 0) == variable && i + 1 < c.Count && c[i + 1].Opcode == CJumpIf)
                    {
                        // 1: jump if equal, 5: jump if different (the only ones used here).
                        bool isEqual = s.ReadParam(x, 1) == value;
                        bool isJumpTaken = s.ReadParam(c[i + 1], 0) == 1 ? isEqual : !isEqual;
                        seen.Add(i + 1);
                        if (!isJumpTaken)
                        {
                            i++;
                            continue;
                        }

                        if (at.TryGetValue(Target(i + 1), out int next))
                        {
                            todo.Push(next);
                        }

                        break;
                    }
                    else if (x.Opcode is CJumpIf or CJump)
                    {
                        if (at.TryGetValue(Target(i), out int next))
                        {
                            todo.Push(next);
                        }

                        if (x.Opcode == CJump)
                        {
                            break;
                        }
                    }
                }
            }

            return (copies, prices, levels);
        }
    }

    private static readonly Regex s_menuPattern = new(@"^(?<name>.*?)(?<gap>\\n|\{0203:[0-9A-Fa-f]+\})(?<price>\d[\d.,  ]*\d|\d)(?<rest>.*)$", RegexOptions.Singleline);

    /// <summary>
    /// Menu line "NAME⏎1,000 Coins" or "NAME{position}200 Coins": replaces the name and the number, keeps everything
    /// else (the word "Coins" in the ROM's language, thousands separator).
    /// </summary>
    internal static string MenuLine(string line, string? name, int? price)
    {
        Match m = s_menuPattern.Match(line);
        if (!m.Success)
        {
            return line;
        }

        string newName = name ?? m.Groups["name"].Value;
        string number = m.Groups["price"].Value;
        string gap = m.Groups["gap"].Value;
        if (name is not null && m.Groups["name"].Value is var old && old.Any(char.IsLetter) && !old.Any(char.IsLower))
        {
            newName = name.ToUpperInvariant();
        }

        if (price is { } value)
        {
            string group = number.FirstOrDefault(ch => !char.IsDigit(ch)) is var sep and not '\0' ? sep.ToString() : ",";
            number = value.ToString("N0", new NumberFormatInfo { NumberGroupSeparator = group, NumberGroupSizes = [3] });
            // Horizontal position of the price: right-aligned, like the original prizes (200 → 0x67, 2,100 → 0x5A).
            if (gap.StartsWith('{'))
            {
                gap = $"{{0203:{(value < 1000 ? 0x67 : value < 10_000 ? 0x5A : 0x54):X4}}}";
            }
        }

        return newName + gap + number + m.Groups["rest"].Value;
    }

    /// <summary>After saving: updates the menu lines with the name and price of the modified prizes.</summary>
    private static void UpdateCaptions(RomProject p, IEnumerable<PlaceRow> rows)
    {
        foreach (PlaceRow row in rows.Where(r => r.Caption is not null && r.IsModified))
        {
            (int bank, int line) = row.Caption!;
            TextBank text = p.GetText(bank);
            if (line >= text.Lines.Count)
            {
                continue;
            }

            PlaceField what = row.Fields[0];
            text.Lines[line] = MenuLine(text.Lines[line], what.IsModified ? PrizeName(p, what) : null, row.Fields[1].IsModified ? row.Fields[1].Value : null);
            p.MarkTextDirty(bank);
        }
    }

    /// <summary>Name shown in the menu: the Pokémon, the item or, for a TM, its move.</summary>
    private static string? PrizeName(RomProject p, PlaceField what)
    {
        return (what.Kind == PlaceFieldKind.Species
            ? p.PokemonNames.ElementAtOrDefault(what.Value)
            : MachineMove(p, what.Value) is { } move ? p.MoveNames.ElementAtOrDefault(move) : p.ItemNames.ElementAtOrDefault(what.Value)) is { Length: > 0 } n
            ? Clean(n) : null;
    }

    private static int? MachineMove(RomProject p, int item)
    {
        return item is >= 328 and <= 427 && p.LoadMachines() is { } m && item - 328 < m.Count ? m.Moves[item - 328] : null;
    }

    /// <summary>HGSS: after a change to the TMs, the Game Corner menus mention the new move of the TMs to
    /// win.</summary>
    internal static void RefreshCasinoMenus(RomProject p)
    {
        if (p.Game.Family != GameFamily.HeartGoldSoulSilver || HgssCasino(p) is not { } casino)
        {
            return;
        }

        foreach (PlaceRow row in casino.Rows.Where(r => r.Caption is not null && MachineMove(p, r.Fields[0].Value) is not null))
        {
            (int bank, int line) = row.Caption!;
            TextBank text = p.GetText(bank);
            if (line >= text.Lines.Count || MenuLine(text.Lines[line], PrizeName(p, row.Fields[0]), null) is var updated && updated == text.Lines[line])
            {
                continue;
            }

            text.Lines[line] = updated;
            p.MarkTextDirty(bank);
        }
    }
}
