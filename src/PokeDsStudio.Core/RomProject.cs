using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Text;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Core;

/// <summary>
/// Entry point of the Pokémon layer: an open ROM, its detected game and a cache of the modified
/// archives. Changes are only written to the ROM when <see cref="Save"/> is called.
/// </summary>
public sealed class RomProject
{
    private static readonly string[] s_pikachuNames = ["Pikachu", "PIKACHU", "ピカチュウ", "피카츄"];

    private readonly Dictionary<GameFile, Narc> _narcs = [];
    private readonly HashSet<GameFile> _dirtyNarcs = [];
    private readonly Dictionary<(GameFile, int), TextBank> _texts = [];

    /// <summary>Contents of the banks as they were read: an unchanged bank is not re-encoded.</summary>
    private readonly Dictionary<(GameFile, int), string[][]> _textOriginals = [];
    private readonly HashSet<(GameFile, int)> _dirtyTexts = [];

    /// <summary>Path of the ROM file the project was opened from.</summary>
    public string SourcePath { get; }

    /// <summary>The underlying Nintendo DS ROM.</summary>
    public NdsRom Rom { get; }

    /// <summary>Detected game information.</summary>
    public GameInfo Game { get; }

    /// <summary>Path inside the ROM of each known game file.</summary>
    public IReadOnlyDictionary<GameFile, string> Paths { get; }

    /// <summary>Indices of the text banks of the detected game.</summary>
    public TextBankIndices TextBanks { get; }

    /// <summary>Codec used to decode and encode the game's text.</summary>
    public ITextCodec TextCodec { get; }

    /// <summary>True if archives or text banks were modified and not yet saved.</summary>
    public bool IsDirty
    {
        get
        {
            return _dirtyNarcs.Count > 0 || _dirtyTexts.Count > 0;
        }
    }

    private RomProject(string path, NdsRom rom, GameInfo game)
    {
        SourcePath = path;
        Rom = rom;
        Game = game;
        Paths = GameFiles.For(game);
        TextCodec = TextCodecs.ForGeneration(game.Generation);
        TextBanks = ResolveTextBanks(GameFiles.TextBanks(game));
    }

    /// <summary>Opens the ROM at the given path and detects its game.</summary>
    public static RomProject Open(string path)
    {
        return FromRom(path, NdsRom.Load(path));
    }

    /// <summary>
    /// Project on an already loaded ROM (for example the source ROM that had a history state or a project
    /// file reapplied to it). <paramref name="sourcePath"/> remains the original ROM on disk.
    /// </summary>
    public static RomProject FromRom(string sourcePath, NdsRom rom)
    {
        string path = sourcePath;
        GameInfo game = GameDetector.Detect(rom.Header.GameCode, rom.Header.RomVersion)
            ?? throw new NotSupportedException(
                $"Jeu non reconnu ({rom.Header.Title}, code {rom.Header.GameCode}). " +
                "Seuls les jeux Pokémon DS de 4e et 5e génération sont pris en charge.");
        return new RomProject(path, rom, game);
    }

    /// <summary>Roles whose expected path does not exist in this ROM (to be fixed in GameFiles).</summary>
    public IEnumerable<(GameFile File, string Path)> MissingFiles()
    {
        return Paths.Where(kv => !Rom.FileExists(kv.Value)).Select(kv => (kv.Key, kv.Value));
    }

    /// <summary>Returns true if the game has the given file in its ROM.</summary>
    public bool Has(GameFile file)
    {
        return Paths.TryGetValue(file, out string? p) && Rom.FileExists(p);
    }

    // ------------------------------------------------------------------ Archives

    /// <summary>
    /// Returns the cached archive of the given game file, loading it on first use; throws if the game lacks it.
    /// </summary>
    public Narc GetNarc(GameFile file)
    {
        if (_narcs.TryGetValue(file, out Narc? narc))
        {
            return narc;
        }

        if (!Paths.TryGetValue(file, out string? path))
        {
            throw new NotSupportedException($"« {file} » n'existe pas dans {Game.DisplayName}.");
        }

        narc = Narc.Parse(Rom.GetFile(path));
        _narcs[file] = narc;
        return narc;
    }

    /// <summary>Flags that an archive obtained through <see cref="GetNarc"/> has been modified.</summary>
    public void MarkDirty(GameFile file)
    {
        _dirtyNarcs.Add(file);
    }

    // ------------------------------------------------------------------ Text

    /// <summary>Returns the decoded text bank from the given file, loading and caching it on first use.</summary>
    public TextBank GetText(int bank, GameFile file = GameFile.TextSystem)
    {
        if (_texts.TryGetValue((file, bank), out TextBank? text))
        {
            return text;
        }

        text = TextCodec.Decode(GetNarc(file)[bank]);
        _texts[(file, bank)] = text;
        _textOriginals[(file, bank)] = ContentOf(text);
        return text;
    }

    /// <summary>Marks a text bank as modified so that it is rewritten on save.</summary>
    public void MarkTextDirty(int bank, GameFile file = GameFile.TextSystem)
    {
        _dirtyTexts.Add((file, bank));
    }

    /// <summary>Names of all Pokémon, indexed by species number.</summary>
    public IReadOnlyList<string> PokemonNames
    {
        get
        {
            return GetText(TextBanks.PokemonNames).Lines;
        }
    }

    /// <summary>Names of all moves, indexed by move number.</summary>
    public IReadOnlyList<string> MoveNames
    {
        get
        {
            return GetText(TextBanks.MoveNames).Lines;
        }
    }

    /// <summary>Names of all items, indexed by item number.</summary>
    public IReadOnlyList<string> ItemNames
    {
        get
        {
            return GetText(TextBanks.ItemNames).Lines;
        }
    }

    /// <summary>Names of all Abilities, indexed by Ability number.</summary>
    public IReadOnlyList<string> AbilityNames
    {
        get
        {
            return GetText(TextBanks.AbilityNames).Lines;
        }
    }

    /// <summary>Names of all types, indexed by type number.</summary>
    public IReadOnlyList<string> TypeNames
    {
        get
        {
            return GetText(TextBanks.TypeNames).Lines;
        }
    }

    /// <summary>Problems met while locating the text banks (shown on the home page).</summary>
    public List<string> TextBankIssues { get; } = [];

    /// <summary>
    /// Validates each known text bank by its structure (line count), regardless of language:
    /// the Western versions of a game share the same numbering, but a Japanese, Korean or unexpected
    /// version may differ. An invalid bank is then searched for in the archive (valid candidate
    /// closest to the expected index). The content is never required for the default bank:
    /// renaming Pikachu must not change the bank chosen on reload.
    /// </summary>
    private TextBankIndices ResolveTextBanks(TextBankIndices defaults)
    {
        try
        {
            if (!Has(GameFile.TextSystem))
            {
                return defaults;
            }

            var narc = Narc.Parse(Rom.GetFile(Paths[GameFile.TextSystem]));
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
                        lines = TextCodec.Decode(narc[bank]).Lines;
                    }
                    catch (Exception)
                    {
                        lines = null;
                    }

                    cache[bank] = lines;
                }

                return lines;
            }

            bool isGen4 = Game.Generation == 4;
            int species = GameFiles.SpeciesCount(Game);
            int? trainerCount = Has(GameFile.TrainerData) ? Narc.Parse(Rom.GetFile(Paths[GameFile.TrainerData])).Count : null;

            // A bank of names (and not of descriptions, which often have the same line count):
            // short lines, no line breaks, in every language.
            static bool LooksLikeNames(IReadOnlyList<string> l)
            {
                return l.Count > 0 && l.All(x => !x.Contains(@"\n")) && l.Average(x => x.Length) < 16;
            }

            // Some banks exist twice, in UPPERCASE ("TACKLE"), for other screens.
            static bool AllUpper(IReadOnlyList<string> l)
            {
                return l.All(x => !x.Any(char.IsLower));
            }

            int Resolve(string role, int index, Func<IReadOnlyList<string>, bool> valid,
                Func<IReadOnlyList<string>, bool>? strict = null, bool shouldPreferMixedCase = false)
            {
                if (Lines(index) is { } l && valid(l))
                {
                    return index;
                }

                Func<IReadOnlyList<string>, bool>? baseStrict = strict;
                strict = c => LooksLikeNames(c) && (baseStrict is null || baseStrict(c));
                // Searches for the valid candidate closest to the expected index.
                var candidates = Enumerable.Range(0, narc.Count)
                    .Where(i => Lines(i) is { } c && valid(c) && (strict is null || strict(c)))
                    .OrderBy(i => shouldPreferMixedCase && AllUpper(Lines(i)!) ? 1 : 0)
                    .ThenBy(i => Math.Abs(i - index))
                    .ToList();
                if (candidates.Count == 0)
                {
                    TextBankIssues.Add($"Banque des {role} introuvable (index {index} conservé).");
                    return index;
                }

                TextBankIssues.Add($"Banque des {role} : {candidates[0]} au lieu de {index} (version non testée, à vérifier).");
                return candidates[0];
            }

            return new TextBankIndices(
                PokemonNames: Resolve("noms de Pokémon", defaults.PokemonNames,
                    l => l.Count >= species + 1 && l.Count <= species + 120,
                    l => s_pikachuNames.Contains(l[25])),
                MoveNames: Resolve("capacités", defaults.MoveNames, l => l.Count == (isGen4 ? 468 : 560), shouldPreferMixedCase: true),
                ItemNames: Resolve("objets", defaults.ItemNames, l => isGen4 ? l.Count is >= 440 and < 600 : l.Count is >= 600 and < 700, shouldPreferMixedCase: true),
                AbilityNames: Resolve("talents", defaults.AbilityNames, l => l.Count == (isGen4 ? 124 : 165), shouldPreferMixedCase: true),
                TypeNames: Resolve("types", defaults.TypeNames, l => l.Count == (isGen4 ? 18 : 17)),
                TrainerNames: Resolve("noms de dresseurs", defaults.TrainerNames,
                    l => trainerCount is not { } n || l.Count == n),
                TrainerClasses: Resolve("classes de dresseurs", defaults.TrainerClasses, l => l.Count is >= 60 and <= 300));
        }
        catch (Exception ex)
        {
            TextBankIssues.Add($"Détection des banques de texte impossible : {ex.Message}");
            return defaults;
        }
    }

    // ------------------------------------------------------------------ Pokémon

    /// <summary>Reads the personal data of every species and form from the ROM.</summary>
    public List<PokemonPersonal> LoadPersonal()
    {
        Narc narc = GetNarc(GameFile.PokemonPersonal);
        return narc.Files.Select((f, i) => PokemonPersonal.Read(Game.Generation, i, f)).ToList();
    }

    /// <summary>Writes the given personal data entries back into the cached archive and marks it modified.</summary>
    public void SavePersonal(IEnumerable<PokemonPersonal> entries)
    {
        Narc narc = GetNarc(GameFile.PokemonPersonal);
        foreach (PokemonPersonal p in entries)
        {
            narc[p.Index] = p.Write();
        }

        MarkDirty(GameFile.PokemonPersonal);
    }

    // ------------------------------------------------------------------ Saving

    /// <summary>Writes the changes back into the ROM, then writes the .nds file.</summary>
    /// <summary>Writes the modified archives and text banks into <see cref="Rom"/> (without saving anything to
    /// disk).</summary>
    public void Flush()
    {
        foreach ((GameFile file, int bank) in _dirtyTexts)
        {
            if (!_texts.TryGetValue((file, bank), out TextBank? text))
            {
                continue; // flagged as modified without having been read: nothing to rewrite
            }

            string[][] content = ContentOf(text);
            if (_textOriginals.TryGetValue((file, bank), out string[][]? original) && SameContent(original, content))
            {
                continue; // re-encoding identical text would change padding bytes for nothing
            }

            GetNarc(file)[bank] = TextCodec.Encode(text);
            _textOriginals[(file, bank)] = content;
            _dirtyNarcs.Add(file);
        }

        foreach (GameFile file in _dirtyNarcs)
        {
            Rom.SetFile(Paths[file], _narcs[file].ToBytes());
        }

        _dirtyTexts.Clear();
        _dirtyNarcs.Clear();
    }

    private static string[][] ContentOf(TextBank t)
    {
        return [[.. t.Lines], .. t.ExtraSections.Select(x => x.ToArray()), [.. t.EntryFlags.Select(f => f.ToString())]];
    }

    private static bool SameContent(string[][] a, string[][] b)
    {
        return a.Length == b.Length && a.Zip(b).All(x => x.First.AsSpan().SequenceEqual(x.Second));
    }

    /// <summary>Writes pending changes and saves the ROM to the given output path.</summary>
    public void Save(string outputPath)
    {
        Flush();
        Rom.Save(outputPath);
    }
}
