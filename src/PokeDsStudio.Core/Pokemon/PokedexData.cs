using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Text;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Pokemon;

/// <summary>Pokédex entry of a species (index = National Dex number).</summary>
public sealed class PokedexEntry
{
    internal PokedexEntry(int species, int height, int weight, string category, string description)
    {
        Species = species;
        Height = height;
        Weight = weight;
        Category = category;
        Description = description;
    }

    /// <summary>National Dex number of the species.</summary>
    public int Species { get; }

    /// <summary>Height in decimeters (7 = 0.7 m).</summary>
    public int Height { get; set; }

    /// <summary>Weight in hectograms (69 = 6.9 kg).</summary>
    public int Weight { get; set; }

    /// <summary>Category as stored ("Seed Pokémon" in English, "Samen" in German…).</summary>
    public string Category { get; set; }

    /// <summary>Description, in the line syntax of <see cref="Text.TextBank"/> (line breaks "\n").</summary>
    public string Description { get; set; }

    /// <summary>Height formatted as text.</summary>
    public string HeightText
    {
        get
        {
            return Pokedex.FormatHeight(Height);
        }
    }

    /// <summary>Weight formatted as text.</summary>
    public string WeightText
    {
        get
        {
            return Pokedex.FormatWeight(Weight);
        }
    }

    internal PokedexEntry Clone()
    {
        return new(Species, Height, Weight, Category, Description);
    }
}

/// <summary>
/// Pokédex text banks in <see cref="GameFile.TextSystem"/> for the current version.
/// <see cref="HeightVariant"/>/<see cref="WeightVariant"/>: second set (Platinum/HGSS, Giratina).
/// </summary>
public sealed record PokedexTextBanks(int Description, int Category, int Height, int Weight, int? HeightVariant, int? WeightVariant);

/// <summary>
/// Pokédex editor: height, weight, category and description of each species.
/// <list type="bullet">
/// <item>Gen 4: height/weight in <see cref="GameFile.PokedexData"/> (u32, files 0 and 1). Platinum/HGSS have
/// a second copy (<see cref="GameFile.PokedexDataVariant"/>) that differs only for Giratina.</item>
/// <item>Gen 5: height/weight in the personal data (u16 at 0x24 and 0x26).</item>
/// <item>The values shown by the Pokédex are already formatted texts ("2'04\"", "15.2 lbs." in English):
/// they are rewritten in the same format when the numeric value changes.</item>
/// <item>The Pokédex sorting lists (tallest, heaviest…) are re-sorted when a height or weight changes.</item>
/// </list>
/// Alternate forms (Gen 5, text lines beyond species 649) are not exposed and remain intact.
/// </summary>
public sealed class Pokedex
{
    // Gen 4, PokedexData: sorting lists (u16 species).
    private const int Gen4Heaviest = 14;
    private const int Gen4Lightest = 15;
    private const int Gen4Tallest = 16;
    private const int Gen4Shortest = 17;
    // Gen 5, PokedexData: sorting lists (u16 = species | form << 10).
    private const int Gen5Tallest = 6;
    private const int Gen5Shortest = 7;
    private const int Gen5Heaviest = 8;
    private const int Gen5Lightest = 9;
    private const int Gen5HeightOffset = 0x24;
    private const int Gen5WeightOffset = 0x26;
    private const int Giratina = 487;

    private readonly List<PokedexEntry> _entries;
    private List<PokedexEntry> _saved;
    private (int Height, int Weight) _savedVariant;
    private readonly List<string> _issues;

    /// <summary>Entries of all species, indexed by National Dex number.</summary>
    public IReadOnlyList<PokedexEntry> Entries
    {
        get
        {
            return _entries;
        }
    }

    /// <summary>Number of species (493 or 649); <see cref="Entries"/> additionally contains entry 0 (dummy).</summary>
    public int SpeciesCount { get; }

    /// <summary>Game generation, 4 or 5.</summary>
    public int Generation { get; }

    /// <summary>Text banks that hold the categories and descriptions.</summary>
    public PokedexTextBanks Banks { get; }

    /// <summary>Problems encountered (banks not found, texts in an unknown format…).</summary>
    public IReadOnlyList<string> Issues
    {
        get
        {
            return _issues;
        }
    }

    /// <summary>Platinum/HGSS: there is a second set of heights/weights, which differs only for Giratina.</summary>
    public bool HasVariant { get; }

    /// <summary>Giratina's height in the second data set (HGSS: Altered Forme, 45). 0 without a second set.</summary>
    public int VariantGiratinaHeight { get; set; }

    /// <summary>Giratina's weight in the second data set (HGSS: Altered Forme, 7500). 0 without a second set.</summary>
    public int VariantGiratinaWeight { get; set; }

    private Pokedex(int generation, int species, PokedexTextBanks banks, List<PokedexEntry> entries, bool hasVariant,
        int variantHeight, int variantWeight, List<string> issues)
    {
        Generation = generation;
        SpeciesCount = species;
        Banks = banks;
        _entries = entries;
        _saved = entries.Select(e => e.Clone()).ToList();
        HasVariant = hasVariant;
        VariantGiratinaHeight = variantHeight;
        VariantGiratinaWeight = variantWeight;
        _savedVariant = (variantHeight, variantWeight);
        _issues = issues;
    }

    // ------------------------------------------------------------------ Formatting

    /// <summary>"0,7 m" from a height in decimeters.</summary>
    public static string FormatHeight(int decimetres)
    {
        return $"{decimetres / 10},{decimetres % 10} m";
    }

    /// <summary>"6,9 kg" from a weight in hectograms.</summary>
    public static string FormatWeight(int hectograms)
    {
        return $"{hectograms / 10},{hectograms % 10} kg";
    }

    /// <summary>"2'04\"": conversion used by the English versions (rounded inches).</summary>
    public static string FormatHeightImperial(int decimetres)
    {
        int inches = InchesOf(decimetres);
        return $"{inches / 12}'{inches % 12:00}\"";
    }

    /// <summary>"15.2 lbs.": conversion used by the English versions (rounded tenths of a pound).</summary>
    public static string FormatWeightImperial(int hectograms)
    {
        int tenths = TenthsOfPoundOf(hectograms);
        return $"{tenths / 10}.{tenths % 10} lbs.";
    }

    // Formulas checked against all the species of the English ROMs: heights are exact; a few weights
    // (Mr. Mime, Groudon…) differ by a tenth, since the game converted them by hand from the pounds.
    private static int InchesOf(int dm)
    {
        return (int)Math.Round(dm * 3.937, MidpointRounding.AwayFromZero);
    }

    private static int TenthsOfPoundOf(int hg)
    {
        return (int)Math.Round(hg * 2.20462262, MidpointRounding.AwayFromZero);
    }

    // ------------------------------------------------------------------ Loading

    /// <summary>Reads the ROM's Pokédex, or null if its data cannot be found.</summary>
    public static Pokedex? Load(RomProject p)
    {
        return Load(p, DefaultBanks(p.Game));
    }

    /// <summary>Loading with imposed bank indexes (null: search by structure, as for Platinum).</summary>
    internal static Pokedex? Load(RomProject p, PokedexTextBanks? defaultBanks)
    {
        GameInfo game = p.Game;
        int n = GameFiles.SpeciesCount(game);
        var issues = new List<string>();
        int[] heights = new int[n + 1];
        int[] weights = new int[n + 1];
        bool hasVariant = false;
        int variantHeight = 0;
        int variantWeight = 0;

        if (game.Generation == 4)
        {
            if (!p.Has(GameFile.PokedexData))
            {
                return null;
            }

            Narc narc = p.GetNarc(GameFile.PokedexData);
            if (!IsGen4Measures(narc, n))
            {
                return null;
            }

            for (int i = 0; i <= n; i++)
            {
                heights[i] = (int)ReadU32(narc[0], i);
                weights[i] = (int)ReadU32(narc[1], i);
            }

            if (p.Has(GameFile.PokedexDataVariant))
            {
                Narc variant = p.GetNarc(GameFile.PokedexDataVariant);
                if (IsGen4Measures(variant, n))
                {
                    hasVariant = true;
                    variantHeight = (int)ReadU32(variant[0], Giratina);
                    variantWeight = (int)ReadU32(variant[1], Giratina);
                }
                else
                {
                    issues.Add("Second jeu de données du Pokédex illisible : ignoré.");
                }
            }
        }
        else
        {
            if (!p.Has(GameFile.PokemonPersonal))
            {
                return null;
            }

            Narc personal = p.GetNarc(GameFile.PokemonPersonal);
            if (personal.Count <= n)
            {
                return null;
            }

            for (int i = 0; i <= n; i++)
            {
                byte[] d = personal[i];
                if (d.Length < Gen5WeightOffset + 2)
                {
                    continue;
                }

                heights[i] = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(Gen5HeightOffset));
                weights[i] = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(Gen5WeightOffset));
            }
        }

        PokedexTextBanks banks = ResolveBanks(p, n, heights, weights, hasVariant, issues, defaultBanks);
        TextBank desc = p.GetText(banks.Description);
        TextBank cat = p.GetText(banks.Category);
        var entries = Enumerable.Range(0, n + 1)
            .Select(i => new PokedexEntry(i, heights[i], weights[i], cat[i], desc[i]))
            .ToList();
        return new Pokedex(game.Generation, n, banks, entries, hasVariant, variantHeight, variantWeight, issues);
    }

    private static bool IsGen4Measures(Narc narc, int n)
    {
        return narc.Count >= 2 && narc[0].Length >= (n + 1) * 4 && narc[1].Length >= (n + 1) * 4;
    }

    private static uint ReadU32(byte[] data, int index)
    {
        return BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(index * 4));
    }

    // ------------------------------------------------------------------ Text banks

    /// <summary>Default indexes (Western versions), then validated by their structure.</summary>
    private static PokedexTextBanks? DefaultBanks(GameInfo game)
    {
        return game.Version switch
        {
            // Diamond and Pearl each have their own descriptions (Pikachu: "It lives in forests…" / "If it looses…").
            GameVersion.Diamond => new(615, 621, 620, 619, null, null),
            GameVersion.Pearl => new(616, 621, 620, 619, null, null),
            // HeartGold = the Gold texts, SoulSilver = the Silver texts; 813/815: second set (Giratina).
            GameVersion.HeartGold => new(803, 816, 814, 812, 815, 813),
            GameVersion.SoulSilver => new(804, 816, 814, 812, 815, 813),
            // BW: 235 = White (Snivy: "They photosynthesize…"), 236 = Black ("It is very intelligent…").
            GameVersion.Black => new(236, 260, 245, 268, null, null),
            GameVersion.White => new(235, 260, 245, 268, null, null),
            // Black 2: only 442 is filled (443 contains only spaces). White 2 not verified: if 442 is
            // empty there, the structural search takes the first non-empty descriptions bank.
            GameVersion.Black2 or GameVersion.White2 => new(442, 464, 451, 471, null, null),
            // Platinum: no test ROM, banks searched for by their structure.
            _ => null,
        };
    }

    private static PokedexTextBanks ResolveBanks(RomProject p, int n, int[] heights, int[] weights, bool hasVariant,
        List<string> issues, PokedexTextBanks? defaults)
    {
        GameInfo game = p.Game;
        Narc narc = p.GetNarc(GameFile.TextSystem);
        var cache = new Dictionary<int, IReadOnlyList<string>?>();
        IReadOnlyList<string>? Lines(int bank)
        {
            if (bank < 0 || bank >= narc.Count)
            {
                return null;
            }

            if (!cache.TryGetValue(bank, out IReadOnlyList<string>? lines))
            {
                try
                {
                    lines = p.TextCodec.Decode(narc[bank]).Lines;
                }
                catch (Exception)
                {
                    lines = null;
                }

                cache[bank] = lines;
            }

            return lines;
        }

        bool isGen4 = game.Generation == 4;
        // Gen 4: exactly one line per species (+ 0). Gen 5: the heights/weights/descriptions of B2W2
        // have extra lines for the forms, but the banks of other languages (496 lines) are excluded.
        bool CountOk(IReadOnlyList<string> l)
        {
            return isGen4 ? l.Count == n + 1 : l.Count >= n + 1 && l.Count <= n + 150;
        }

        IEnumerable<int> species = Enumerable.Range(1, n);

        bool IsMeasure(IReadOnlyList<string> l, bool isHeight)
        {
            return CountOk(l) && species.All(i => (isHeight ? TryParseHeight(l[i], out _) : TryParseWeight(l[i], out _)));
        }
        // Outside the default bank, the values must also match the numeric data.
        bool Matches(IReadOnlyList<string> l, bool isHeight)
        {
            return IsMeasure(l, isHeight) && species.Count(i => isHeight
                ? TryParseHeight(l[i], out double dm) && Math.Abs(dm - heights[i]) <= 0.5
                : TryParseWeight(l[i], out double hg) && Math.Abs(hg - weights[i]) <= 1.0) >= n * 9 / 10;
        }

        bool IsBlank(IReadOnlyList<string> l)
        {
            return l.Skip(1).Take(n).All(string.IsNullOrWhiteSpace);
        }

        bool IsDescription(IReadOnlyList<string> l)
        {
            return CountOk(l) && !IsBlank(l) && species.Count(i => l[i].Contains(@"\n")) >= n * 8 / 10
                // No dialogues (wait "\r", new page "\f").
                && species.All(i => !l[i].Contains(@"\r") && !l[i].Contains(@"\f"));
        }

        IReadOnlyList<string>? names = Lines(p.TextBanks.PokemonNames);
        bool IsCategory(IReadOnlyList<string> l)
        {
            return l.Count == n + 1 && !IsBlank(l) && l.All(x => !x.Contains(@"\n"))
                && l.Average(x => x.Length) < 30 && (names is null || !l.Take(n + 1).SequenceEqual(names.Take(n + 1)));
        }

        IEnumerable<int> all = Enumerable.Range(0, narc.Count);

        int Resolve(string role, int? index, Func<IReadOnlyList<string>, bool> valid, Func<IEnumerable<int>> search)
        {
            if (index is { } i && Lines(i) is { } l && valid(l))
            {
                return i;
            }

            int? found = search().Cast<int?>().FirstOrDefault();
            if (found is { } f)
            {
                if (index is not null)
                {
                    issues.Add($"Pokédex : banque des {role} {f} au lieu de {index} (version non testée, à vérifier).");
                }

                return f;
            }

            issues.Add($"Pokédex : banque des {role} introuvable.");
            return index ?? 0;
        }

        // Heights and weights: first banks whose values match the data; the second (if it
        // exists) matches the second data set (Giratina).
        var heightBanks = new Lazy<List<int>>(() => all.Where(i => Lines(i) is { } l && Matches(l, true)).ToList());
        var weightBanks = new Lazy<List<int>>(() => all.Where(i => Lines(i) is { } l && Matches(l, false)).ToList());
        int height = Resolve("tailles", defaults?.Height, l => IsMeasure(l, true), () => heightBanks.Value.Take(1));
        int weight = Resolve("poids", defaults?.Weight, l => IsMeasure(l, false), () => weightBanks.Value.Take(1));
        int? heightVariant = null;
        int? weightVariant = null;
        if (hasVariant)
        {
            heightVariant = Resolve("tailles (2e jeu)", defaults?.HeightVariant, l => IsMeasure(l, true),
                () => heightBanks.Value.Where(i => i != height).Take(1));
            weightVariant = Resolve("poids (2e jeu)", defaults?.WeightVariant, l => IsMeasure(l, false),
                () => weightBanks.Value.Where(i => i != weight).Take(1));
        }

        // Descriptions: the banks of the current version come before those of the other languages.
        int versionIndex = game.Version is GameVersion.Pearl or GameVersion.SoulSilver or GameVersion.Black ? 1 : 0;
        int description = Resolve("descriptions", defaults?.Description, IsDescription,
            () => all.Where(i => Lines(i) is { } l && IsDescription(l)).Skip(versionIndex).Take(1));

        // Categories: in Gen 4, right after the heights; in Gen 5, the candidate closest to the expected index.
        int lastMeasure = Math.Max(heightVariant ?? height, weightVariant ?? weight);
        int category = Resolve("catégories", defaults?.Category, IsCategory,
            () => isGen4
                ? new[] { lastMeasure + 1 }.Where(i => Lines(i) is { } l && IsCategory(l))
                : all.Where(i => Lines(i) is { } l && IsCategory(l)).OrderBy(i => Math.Abs(i - (defaults?.Category ?? i))));

        return new PokedexTextBanks(description, category, height, weight, heightVariant, weightVariant);
    }

    // ------------------------------------------------------------------ Measurement texts

    private static readonly Regex s_imperialHeight = new(@"^(?<pad>\s*)(?<a>\d+)(?<q1>['’])(?<b>\d{1,2})(?<q2>[""”])$");
    private static readonly Regex s_imperialWeight = new(@"^(?<pad>\s*)(?<a>\d+)\.(?<b>\d)(?<suf>\s*lbs\.)$");
    private static readonly Regex s_metricHeight = new(@"^(?<pad>\s*)(?<a>\d+)(?<sep>[.,])(?<b>\d)(?<suf>\s*m)$");
    private static readonly Regex s_metricWeight = new(@"^(?<pad>\s*)(?<a>\d+)(?<sep>[.,])(?<b>\d)(?<suf>\s*kg)$");

    /// <summary>Height read from a Pokédex text (imperial or metric, full-width digits included), in
    /// decimeters.</summary>
    internal static bool TryParseHeight(string text, out double decimetres)
    {
        string s = Narrow(text, out _);
        if (s_imperialHeight.Match(s) is { Success: true } m)
        {
            decimetres = (int.Parse(m.Groups["a"].Value) * 12 + int.Parse(m.Groups["b"].Value)) * 0.254;
            return true;
        }

        if (s_metricHeight.Match(s) is { Success: true } mm)
        {
            decimetres = int.Parse(mm.Groups["a"].Value) * 10 + int.Parse(mm.Groups["b"].Value);
            return true;
        }

        decimetres = 0;
        return false;
    }

    /// <summary>Weight read from a Pokédex text, in hectograms.</summary>
    internal static bool TryParseWeight(string text, out double hectograms)
    {
        string s = Narrow(text, out _);
        if (s_imperialWeight.Match(s) is { Success: true } m)
        {
            hectograms = (int.Parse(m.Groups["a"].Value) + int.Parse(m.Groups["b"].Value) / 10.0) * 4.5359237;
            return true;
        }

        if (s_metricWeight.Match(s) is { Success: true } mm)
        {
            hectograms = int.Parse(mm.Groups["a"].Value) * 10 + int.Parse(mm.Groups["b"].Value);
            return true;
        }

        hectograms = 0;
        return false;
    }

    /// <summary>
    /// Rewrites a height in the exact format of the original text (units, separator, full-width digits), or null.
    /// The right alignment (Gen 4: thin spaces U+2009) is deduced from <paramref name="bank"/> (the whole bank):
    /// a line with no leading space may belong to an aligned bank ("1433.0 lbs.").
    /// </summary>
    internal static string? ReformatHeight(string original, int decimetres, IReadOnlyList<string>? bank = null)
    {
        string s = Narrow(original, out bool isWide);
        string? result = null;
        if (s_imperialHeight.Match(s) is { Success: true } m)
        {
            int inches = InchesOf(decimetres);
            (int width, char pad) = PaddingOf(bank ?? [original], s_imperialHeight, 0);
            result = (inches / 12).ToString(CultureInfo.InvariantCulture).PadLeft(width, pad)
                + m.Groups["q1"].Value + (inches % 12).ToString("00", CultureInfo.InvariantCulture) + m.Groups["q2"].Value;
        }
        else if (s_metricHeight.Match(s) is { Success: true } mm)
        {
            result = Metric(mm, decimetres, PaddingOf(bank ?? [original], s_metricHeight, 2));
        }

        return result is null ? null : isWide ? Widen(result) : result;
    }

    /// <summary>Rewrites a weight in the exact format of the original text, or null (see
    /// <see cref="ReformatHeight"/>).</summary>
    internal static string? ReformatWeight(string original, int hectograms, IReadOnlyList<string>? bank = null)
    {
        string s = Narrow(original, out bool isWide);
        string? result = null;
        if (s_imperialWeight.Match(s) is { Success: true } m)
        {
            int tenths = TenthsOfPoundOf(hectograms);
            (int width, char pad) = PaddingOf(bank ?? [original], s_imperialWeight, 2);
            result = $"{tenths / 10}.{tenths % 10}".PadLeft(width, pad) + m.Groups["suf"].Value;
        }
        else if (s_metricWeight.Match(s) is { Success: true } mm)
        {
            result = Metric(mm, hectograms, PaddingOf(bank ?? [original], s_metricWeight, 2));
        }

        return result is null ? null : isWide ? Widen(result) : result;
    }

    private static string Metric(Match m, int tenths, (int Width, char Pad) padding)
    {
        return $"{tenths / 10}{m.Groups["sep"].Value}{tenths % 10}".PadLeft(padding.Width, padding.Pad) + m.Groups["suf"].Value;
    }

    /// <summary>
    /// Width of the right-aligned number in a bank (0 if no line has a leading space) and the original
    /// alignment character. <paramref name="decimals"/>: characters after the integer part (".2" = 2).
    /// </summary>
    private static (int Width, char Pad) PaddingOf(IEnumerable<string> lines, Regex format, int decimals)
    {
        int width = 0;
        char pad = ' ';
        foreach (string line in lines)
        {
            if (format.Match(Narrow(line, out _)) is { Success: true } m && m.Groups["pad"].Length > 0)
            {
                width = Math.Max(width, m.Groups["pad"].Length + m.Groups["a"].Length + decimals);
                pad = m.Groups["pad"].Value[0];
            }
        }

        return (width, pad);
    }

    // Japanese versions: "０．７ｍ" (full-width).
    private static string Narrow(string s, out bool isWide)
    {
        isWide = s.Any(c => c is >= '！' and <= '～' || c == '　');
        if (!isWide)
        {
            return s;
        }

        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            sb.Append(c is >= '！' and <= '～' ? (char)(c - 0xFEE0) : c == '　' ? ' ' : c);
        }

        return sb.ToString();
    }

    private static string Widen(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            sb.Append(c is >= '!' and <= '~' ? (char)(c + 0xFEE0) : c == ' ' ? '　' : c);
        }

        return sb.ToString();
    }

    // ------------------------------------------------------------------ Saving

    /// <summary>
    /// Writes into the project the heights, weights, categories and descriptions modified since loading (or the
    /// last save). Nothing is touched if nothing changed. Warning: in Gen 5, heights/weights are
    /// written directly into the personal data; a <see cref="PokemonPersonal"/> list loaded
    /// earlier and saved afterwards would overwrite them.
    /// </summary>
    public void Save(RomProject p)
    {
        var heightChanged = new List<int>();
        var weightChanged = new List<int>();
        bool hasTextChanged = false;
        TextBank desc = p.GetText(Banks.Description);
        TextBank cat = p.GetText(Banks.Category);
        for (int i = 0; i < _entries.Count; i++)
        {
            PokedexEntry e = _entries[i];
            PokedexEntry old = _saved[i];
            if (e.Height != old.Height)
            {
                heightChanged.Add(i);
            }

            if (e.Weight != old.Weight)
            {
                weightChanged.Add(i);
            }

            if (e.Description != old.Description && i < desc.Count)
            {
                desc[i] = e.Description;
                p.MarkTextDirty(Banks.Description);
                hasTextChanged = true;
            }

            if (e.Category != old.Category && i < cat.Count)
            {
                cat[i] = e.Category;
                p.MarkTextDirty(Banks.Category);
                hasTextChanged = true;
            }
        }

        bool hasVariantChanged = HasVariant && (VariantGiratinaHeight, VariantGiratinaWeight) != _savedVariant;
        if (heightChanged.Count == 0 && weightChanged.Count == 0 && !hasVariantChanged)
        {
            if (hasTextChanged)
            {
                _saved = _entries.Select(e => e.Clone()).ToList();
            }

            return;
        }

        // Numeric values.
        if (Generation == 4)
        {
            Narc main = p.GetNarc(GameFile.PokedexData);
            Narc? variant = HasVariant ? p.GetNarc(GameFile.PokedexDataVariant) : null;
            foreach (int i in heightChanged)
            {
                WriteU32(main, 0, i, _entries[i].Height);
                if (variant is not null && i != Giratina)
                {
                    WriteU32(variant, 0, i, _entries[i].Height);
                }
            }

            foreach (int i in weightChanged)
            {
                WriteU32(main, 1, i, _entries[i].Weight);
                if (variant is not null && i != Giratina)
                {
                    WriteU32(variant, 1, i, _entries[i].Weight);
                }
            }

            if (variant is not null && hasVariantChanged)
            {
                WriteU32(variant, 0, Giratina, VariantGiratinaHeight);
                WriteU32(variant, 1, Giratina, VariantGiratinaWeight);
            }

            if (heightChanged.Count > 0 || weightChanged.Count > 0)
            {
                ResortGen4(main);
                p.MarkDirty(GameFile.PokedexData);
            }

            if (variant is not null && (hasVariantChanged || heightChanged.Concat(weightChanged).Any(i => i != Giratina)))
            {
                ResortGen4(variant);
                p.MarkDirty(GameFile.PokedexDataVariant);
            }
        }
        else
        {
            Narc personal = p.GetNarc(GameFile.PokemonPersonal);
            foreach (int i in heightChanged.Union(weightChanged))
            {
                byte[] data = (byte[])personal[i].Clone();
                if (data.Length < Gen5WeightOffset + 2)
                {
                    continue;
                }

                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(Gen5HeightOffset), (ushort)Math.Clamp(_entries[i].Height, 0, ushort.MaxValue));
                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(Gen5WeightOffset), (ushort)Math.Clamp(_entries[i].Weight, 0, ushort.MaxValue));
                personal[i] = data;
            }

            p.MarkDirty(GameFile.PokemonPersonal);
            if (p.Has(GameFile.PokedexData))
            {
                Narc dex = p.GetNarc(GameFile.PokedexData);
                if (ResortGen5(dex, personal))
                {
                    p.MarkDirty(GameFile.PokedexData);
                }
            }
        }

        // Displayed texts.
        void Rewrite(int? bank, IEnumerable<int> species, Func<int, int> value, bool isHeight, string role)
        {
            if (bank is not { } b)
            {
                return;
            }

            TextBank text = p.GetText(b);
            foreach (int i in species)
            {
                if (i >= text.Count)
                {
                    continue;
                }

                string? line = (isHeight ? ReformatHeight(text[i], value(i), text.Lines) : ReformatWeight(text[i], value(i), text.Lines))
                    ?? (isHeight ? ReformatHeight(text[1], value(i), text.Lines) : ReformatWeight(text[1], value(i), text.Lines));
                if (line is null)
                {
                    _issues.Add($"Pokédex : texte des {role} de l'espèce {i} au format inconnu, non mis à jour.");
                    continue;
                }

                text[i] = line;
                p.MarkTextDirty(b);
            }
        }

        Rewrite(Banks.Height, heightChanged, i => _entries[i].Height, true, "tailles");
        Rewrite(Banks.Weight, weightChanged, i => _entries[i].Weight, false, "poids");
        if (HasVariant)
        {
            var h = heightChanged.Where(i => i != Giratina).ToList();
            var w = weightChanged.Where(i => i != Giratina).ToList();
            if (hasVariantChanged)
            {
                h.Add(Giratina);
                w.Add(Giratina);
            }

            int Variant(int i, int mainValue, int variantValue)
            {
                return i == Giratina ? variantValue : mainValue;
            }

            Rewrite(Banks.HeightVariant, h, i => Variant(i, _entries[i].Height, VariantGiratinaHeight), true, "tailles");
            Rewrite(Banks.WeightVariant, w, i => Variant(i, _entries[i].Weight, VariantGiratinaWeight), false, "poids");
        }

        _saved = _entries.Select(e => e.Clone()).ToList();
        _savedVariant = (VariantGiratinaHeight, VariantGiratinaWeight);
    }

    private static void WriteU32(Narc narc, int file, int index, int value)
    {
        byte[] data = (byte[])narc[file].Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(index * 4), (uint)Math.Max(0, value));
        narc[file] = data;
    }

    /// <summary>
    /// Re-sorts lists 14 to 17 of a Gen 4 Pokédex file based on its heights/weights (ties: ascending number,
    /// which reproduces the original lists exactly). Returns true if a list changed.
    /// </summary>
    internal static bool ResortGen4(Narc narc)
    {
        if (narc.Count <= Gen4Shortest)
        {
            return false;
        }

        int count = narc[0].Length / 4;
        int H(int s)
        {
            return s < count ? (int)ReadU32(narc[0], s) : 0;
        }

        int W(int s)
        {
            return s < count ? (int)ReadU32(narc[1], s) : 0;
        }

        bool hasChanged = false;
        hasChanged |= Resort(narc, Gen4Heaviest, W, true, s => s);
        hasChanged |= Resort(narc, Gen4Lightest, W, false, s => s);
        hasChanged |= Resort(narc, Gen4Tallest, H, true, s => s);
        hasChanged |= Resort(narc, Gen4Shortest, H, false, s => s);
        return hasChanged;
    }

    /// <summary>
    /// Re-sorts lists 6 to 9 of the Gen 5 Pokédex file ("species | form &lt;&lt; 10" entries) based on the personal
    /// data of each form (ties: ascending species then form, as in the original).
    /// </summary>
    internal static bool ResortGen5(Narc dex, Narc personal)
    {
        if (dex.Count <= Gen5Lightest)
        {
            return false;
        }

        int Field(int v, int offset)
        {
            int species = v & 0x3FF;
            int form = v >> 10;
            if (species >= personal.Count)
            {
                return 0;
            }

            int index = species;
            byte[] baseData = personal[species];
            if (form > 0 && baseData.Length >= 0x1E)
            {
                int formStats = BinaryPrimitives.ReadUInt16LittleEndian(baseData.AsSpan(0x1C));
                if (formStats != 0 && formStats + form - 1 < personal.Count)
                {
                    index = formStats + form - 1;
                }
            }

            byte[] d = personal[index];
            return d.Length >= offset + 2 ? BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(offset)) : 0;
        }

        int H(int v)
        {
            return Field(v, Gen5HeightOffset);
        }

        int W(int v)
        {
            return Field(v, Gen5WeightOffset);
        }

        int TieBreak(int v)
        {
            return (v & 0x3FF) << 6 | v >> 10;
        }

        bool hasChanged = false;
        hasChanged |= Resort(dex, Gen5Tallest, H, true, TieBreak);
        hasChanged |= Resort(dex, Gen5Shortest, H, false, TieBreak);
        hasChanged |= Resort(dex, Gen5Heaviest, W, true, TieBreak);
        hasChanged |= Resort(dex, Gen5Lightest, W, false, TieBreak);
        return hasChanged;
    }

    private static bool Resort(Narc narc, int file, Func<int, int> key, bool isDescending, Func<int, int> tieBreak)
    {
        byte[] data = narc[file];
        var list = Enumerable.Range(0, data.Length / 2)
            .Select(i => (int)BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(i * 2))).ToList();
        var ordered = (isDescending ? list.OrderByDescending(key) : list.OrderBy(key)).ThenBy(tieBreak).ToList();
        if (ordered.SequenceEqual(list))
        {
            return false;
        }

        byte[] result = (byte[])data.Clone();
        for (int i = 0; i < ordered.Count; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(i * 2), (ushort)ordered[i]);
        }

        narc[file] = result;
        return true;
    }
}
