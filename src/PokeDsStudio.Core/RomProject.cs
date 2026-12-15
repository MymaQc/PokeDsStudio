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
    private static readonly string[] PikachuNames = ["Pikachu", "PIKACHU", "ピカチュウ", "피카츄"];

    private readonly Dictionary<GameFile, Narc> _narcs = [];
    private readonly HashSet<GameFile> _dirtyNarcs = [];
    private readonly Dictionary<(GameFile, int), TextBank> _texts = [];
    /// <summary>Contents of the banks as they were read: an unchanged bank is not re-encoded.</summary>
    private readonly Dictionary<(GameFile, int), string[][]> _textOriginals = [];
    private readonly HashSet<(GameFile, int)> _dirtyTexts = [];

    public string SourcePath { get; }
    public NdsRom Rom { get; }
    public GameInfo Game { get; }
    public IReadOnlyDictionary<GameFile, string> Paths { get; }
    public TextBankIndices TextBanks { get; }
    public ITextCodec TextCodec { get; }

    public bool IsDirty => _dirtyNarcs.Count > 0 || _dirtyTexts.Count > 0;

    private RomProject(string path, NdsRom rom, GameInfo game)
    {
        SourcePath = path;
        Rom = rom;
        Game = game;
        Paths = GameFiles.For(game);
        TextCodec = TextCodecs.ForGeneration(game.Generation);
        TextBanks = ResolveTextBanks(GameFiles.TextBanks(game));
    }

    public static RomProject Open(string path) => FromRom(path, NdsRom.Load(path));

    /// <summary>
    /// Project on an already loaded ROM (for example the source ROM that had a history state or a project
    /// file reapplied to it). <paramref name="sourcePath"/> remains the original ROM on disk.
    /// </summary>
    public static RomProject FromRom(string sourcePath, NdsRom rom)
    {
        var path = sourcePath;
        var game = GameDetector.Detect(rom.Header.GameCode, rom.Header.RomVersion)
            ?? throw new NotSupportedException(
                $"Jeu non reconnu ({rom.Header.Title}, code {rom.Header.GameCode}). " +
                "Seuls les jeux Pokémon DS de 4e et 5e génération sont pris en charge.");
        return new RomProject(path, rom, game);
    }

    /// <summary>Roles whose expected path does not exist in this ROM (to be fixed in GameFiles).</summary>
    public IEnumerable<(GameFile File, string Path)> MissingFiles() =>
        Paths.Where(kv => !Rom.FileExists(kv.Value)).Select(kv => (kv.Key, kv.Value));

    public bool Has(GameFile file) => Paths.TryGetValue(file, out var p) && Rom.FileExists(p);

    // ------------------------------------------------------------------ Archives

    public Narc GetNarc(GameFile file)
    {
        if (_narcs.TryGetValue(file, out var narc))
            return narc;
        if (!Paths.TryGetValue(file, out var path))
            throw new NotSupportedException($"« {file} » n'existe pas dans {Game.DisplayName}.");
        narc = Narc.Parse(Rom.GetFile(path));
        _narcs[file] = narc;
        return narc;
    }

    /// <summary>Flags that an archive obtained through <see cref="GetNarc"/> has been modified.</summary>
    public void MarkDirty(GameFile file) => _dirtyNarcs.Add(file);

    // ------------------------------------------------------------------ Text

    public TextBank GetText(int bank, GameFile file = GameFile.TextSystem)
    {
        if (_texts.TryGetValue((file, bank), out var text))
            return text;
        text = TextCodec.Decode(GetNarc(file)[bank]);
        _texts[(file, bank)] = text;
        _textOriginals[(file, bank)] = ContentOf(text);
        return text;
    }

    public void MarkTextDirty(int bank, GameFile file = GameFile.TextSystem) => _dirtyTexts.Add((file, bank));

    public IReadOnlyList<string> PokemonNames => GetText(TextBanks.PokemonNames).Lines;
    public IReadOnlyList<string> MoveNames => GetText(TextBanks.MoveNames).Lines;
    public IReadOnlyList<string> ItemNames => GetText(TextBanks.ItemNames).Lines;
    public IReadOnlyList<string> AbilityNames => GetText(TextBanks.AbilityNames).Lines;
    public IReadOnlyList<string> TypeNames => GetText(TextBanks.TypeNames).Lines;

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
                return defaults;
            var narc = Narc.Parse(Rom.GetFile(Paths[GameFile.TextSystem]));
            var cache = new Dictionary<int, IReadOnlyList<string>?>();
            IReadOnlyList<string>? Lines(int bank)
            {
                if (bank < 0 || bank >= narc.Count)
                    return null;
                if (!cache.TryGetValue(bank, out var lines))
                {
                    try { lines = TextCodec.Decode(narc[bank]).Lines; }
                    catch (Exception) { lines = null; }
                    cache[bank] = lines;
                }
                return lines;
            }

            bool gen4 = Game.Generation == 4;
            int species = GameFiles.SpeciesCount(Game);
            int? trainerCount = Has(GameFile.TrainerData) ? Narc.Parse(Rom.GetFile(Paths[GameFile.TrainerData])).Count : null;

            // A bank of names (and not of descriptions, which often have the same line count):
            // short lines, no line breaks, in every language.
            static bool LooksLikeNames(IReadOnlyList<string> l) =>
                l.Count > 0 && l.All(x => !x.Contains(@"\n")) && l.Average(x => x.Length) < 16;

            // Some banks exist twice, in UPPERCASE ("TACKLE"), for other screens.
            static bool AllUpper(IReadOnlyList<string> l) => l.All(x => !x.Any(char.IsLower));

            int Resolve(string role, int index, Func<IReadOnlyList<string>, bool> valid,
                Func<IReadOnlyList<string>, bool>? strict = null, bool preferMixedCase = false)
            {
                if (Lines(index) is { } l && valid(l))
                    return index;
                var baseStrict = strict;
                strict = c => LooksLikeNames(c) && (baseStrict is null || baseStrict(c));
                // Searches for the valid candidate closest to the expected index.
                var candidates = Enumerable.Range(0, narc.Count)
                    .Where(i => Lines(i) is { } c && valid(c) && (strict is null || strict(c)))
                    .OrderBy(i => preferMixedCase && AllUpper(Lines(i)!) ? 1 : 0)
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
                    l => PikachuNames.Contains(l[25])),
                MoveNames: Resolve("capacités", defaults.MoveNames, l => l.Count == (gen4 ? 468 : 560), preferMixedCase: true),
                ItemNames: Resolve("objets", defaults.ItemNames, l => gen4 ? l.Count is >= 440 and < 600 : l.Count is >= 600 and < 700, preferMixedCase: true),
                AbilityNames: Resolve("talents", defaults.AbilityNames, l => l.Count == (gen4 ? 124 : 165), preferMixedCase: true),
                TypeNames: Resolve("types", defaults.TypeNames, l => l.Count == (gen4 ? 18 : 17)),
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

    public List<PokemonPersonal> LoadPersonal()
    {
        var narc = GetNarc(GameFile.PokemonPersonal);
        return narc.Files.Select((f, i) => PokemonPersonal.Read(Game.Generation, i, f)).ToList();
    }

    public void SavePersonal(IEnumerable<PokemonPersonal> entries)
    {
        var narc = GetNarc(GameFile.PokemonPersonal);
        foreach (var p in entries)
            narc[p.Index] = p.Write();
        MarkDirty(GameFile.PokemonPersonal);
    }

    // ------------------------------------------------------------------ Saving

    /// <summary>Writes the changes back into the ROM, then writes the .nds file.</summary>
    /// <summary>Writes the modified archives and text banks into <see cref="Rom"/> (without saving anything to
    /// disk).</summary>
    public void Flush()
    {
        foreach (var (file, bank) in _dirtyTexts)
        {
            if (!_texts.TryGetValue((file, bank), out var text))
                continue; // flagged as modified without having been read: nothing to rewrite
            var content = ContentOf(text);
            if (_textOriginals.TryGetValue((file, bank), out var original) && SameContent(original, content))
                continue; // re-encoding identical text would change padding bytes for nothing
            GetNarc(file)[bank] = TextCodec.Encode(text);
            _textOriginals[(file, bank)] = content;
            _dirtyNarcs.Add(file);
        }
        foreach (var file in _dirtyNarcs)
            Rom.SetFile(Paths[file], _narcs[file].ToBytes());
        _dirtyTexts.Clear();
        _dirtyNarcs.Clear();
    }

    private static string[][] ContentOf(TextBank t) =>
        [[.. t.Lines], .. t.ExtraSections.Select(x => x.ToArray()), [.. t.EntryFlags.Select(f => f.ToString())]];

    private static bool SameContent(string[][] a, string[][] b) =>
        a.Length == b.Length && a.Zip(b).All(x => x.First.AsSpan().SequenceEqual(x.Second));

    public void Save(string outputPath)
    {
        Flush();
        Rom.Save(outputPath);
    }
}
