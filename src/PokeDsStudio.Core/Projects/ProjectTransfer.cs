using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Statics;
using PokeDsStudio.Core.Tweaks;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Core.Projects;

/// <summary>
/// Applies the changes of a project to another version of the same game: another language, another revision or the
/// twin version (Diamond → Pearl).
/// <para>
/// The project is compared with its own original ROM, and each difference is carried over by what it is rather than by
/// its position: files by path or role, archive members by number, texts line by line, tweaks by their setting, and the
/// other code changes by the surrounding bytes. Where both versions differ, only the values changed by the user are
/// written. Whatever cannot be placed for sure is left untouched and listed in the report.
/// </para>
/// </summary>
public sealed partial class ProjectTransfer
{
    /// <summary>Up to this share of changed bytes, an edit of an unknown file is merged; beyond, the file was
    /// replaced.</summary>
    private const double MaxMergedShare = 0.25;

    private static readonly Dictionary<GameFile, string> s_labels = new()
    {
        [GameFile.PokemonPersonal] = "Pokémon",
        [GameFile.Evolutions] = "Évolutions",
        [GameFile.Learnsets] = "Attaques apprises",
        [GameFile.Moves] = "Capacités",
        [GameFile.Items] = "Objets",
        [GameFile.TrainerData] = "Dresseurs",
        [GameFile.TrainerPokemon] = "Dresseurs",
        [GameFile.TextSystem] = "Textes",
        [GameFile.TextStory] = "Textes (dialogues)",
        [GameFile.WildEncounters] = "Rencontres",
        [GameFile.Scripts] = "Scripts",
        [GameFile.PokemonSprites] = "Sprites des Pokémon",
        [GameFile.PokemonIcons] = "Icônes des Pokémon",
        [GameFile.ItemIcons] = "Icônes des objets",
        [GameFile.PokedexData] = "Pokédex",
        [GameFile.PokedexDataVariant] = "Pokédex",
        [GameFile.HiddenGrottoes] = "Trouées Cachées",
        [GameFile.FacilityTrainers] = "Installations de combat",
        [GameFile.FacilityPokemon] = "Installations de combat",
        [GameFile.MapEvents] = "Événements des cartes",
        [GameFile.MapMatrices] = "Cartes",
        [GameFile.MapLand] = "Cartes",
        [GameFile.MapHeaders] = "Zones",
    };

    /// <summary>Records without any reference to the rest of the ROM: they can be copied whole even if the target
    /// holds another version of them.</summary>
    private static readonly HashSet<GameFile> s_selfContained =
    [
        GameFile.PokemonPersonal, GameFile.Evolutions, GameFile.Learnsets, GameFile.Moves, GameFile.Items,
        GameFile.TrainerData, GameFile.TrainerPokemon, GameFile.WildEncounters, GameFile.HiddenGrottoes,
        GameFile.FacilityTrainers, GameFile.FacilityPokemon,
    ];

    private readonly RomProject _original;
    private readonly RomProject _source;
    private readonly RomProject _target;
    private readonly bool _shouldTransferTexts;
    private readonly TransferReport _report = new();

    private ProjectTransfer(RomProject original, RomProject source, RomProject target, bool shouldTransferTexts)
    {
        _original = original;
        _source = source;
        _target = target;
        _shouldTransferTexts = shouldTransferTexts;
    }

    /// <summary>True if the changes of a project on <paramref name="source"/> can be applied to
    /// <paramref name="target"/>.</summary>
    public static bool IsCompatible(GameInfo source, GameInfo target)
    {
        return source.Family == target.Family;
    }

    /// <summary>
    /// Applies the changes of <paramref name="source"/> to <paramref name="target"/>.
    /// </summary>
    /// <param name="source">Project to transfer; its original ROM is read again from its source path.</param>
    /// <param name="target">Project on the other version of the game. Its ROM is modified.</param>
    /// <param name="shouldTransferTexts">False to keep all the texts of the target (other language).</param>
    /// <returns>A fresh project on the modified target ROM (the one given must no longer be used) and the
    /// report.</returns>
    /// <exception cref="NotSupportedException">Both ROMs do not belong to the same family of games.</exception>
    public static (RomProject Project, TransferReport Report) Apply(RomProject source, RomProject target, bool shouldTransferTexts = true)
    {
        if (!IsCompatible(source.Game, target.Game))
        {
            throw new NotSupportedException(
                $"Un projet {source.Game.DisplayName} ne peut pas être appliqué à {target.Game.DisplayName} : il faut une autre version du même jeu.");
        }

        source.Flush();
        target.Flush();
        var original = RomProject.FromRom(source.SourcePath, NdsRom.LoadOriginalOf(source.Rom, source.SourcePath));
        var transfer = new ProjectTransfer(original, source, target, shouldTransferTexts);
        transfer.Run();
        return (RomProject.FromRom(target.SourcePath, target.Rom), transfer._report);
    }

    private void Run()
    {
        TransferTweaks();
        _original.Flush();
        _target.Flush();
        TransferCode();
        TransferFiles();
    }

    // ------------------------------------------------------------------ Tweaks

    /// <summary>
    /// Settings that the application knows how to read and write: they are read from the project, then applied to the
    /// target and to the copy of the original. What differs afterwards does not come from them.
    /// </summary>
    private void TransferTweaks()
    {
        Tweak("taux de Pokémon chromatiques", ShinyRate.IsSupported, ShinyRate.GetOdds, (p, v) => ShinyRate.SetOdds(p, v!.Value),
            v => v is { } odds && ShinyRate.SupportedOdds.Contains(odds));
        Tweak("gain d'expérience", ExperienceRate.IsSupported, ExperienceRate.GetPercent, (p, v) => ExperienceRate.SetPercent(p, v!.Value),
            v => v is not null);
        Tweak("texte instantané", InstantText.IsSupported, InstantText.IsEnabled, InstantText.SetEnabled);
        Tweak("CT réutilisables", ReusableTms.IsSupported, ReusableTms.IsEnabled, ReusableTms.SetEnabled);
        Tweak("Pokédex National dès le début", NationalDexAtStart.IsSupported, NationalDexAtStart.IsEnabled, NationalDexAtStart.SetEnabled);
        Tweak("Pokérus fréquent", FrequentPokerus.IsSupported, FrequentPokerus.IsEnabled, FrequentPokerus.SetEnabled);
        Tweak("mode de difficulté", DifficultyMode.IsSupported, DifficultyMode.Get, DifficultyMode.Set);
        Tweak("plafonds de niveau", LevelCaps.IsSupported, p => new ListValue<int>(LevelCaps.GetCaps(p) ?? []),
            (p, v) => LevelCaps.SetCaps(p, v.Items.Count == 0 ? null : [.. v.Items]));
        Tweak("objets de départ", StartingItems.IsSupported, p => new ListValue<StartingItem>(StartingItems.Get(p)),
            (p, v) => StartingItems.Set(p, v.Items));
        Tweak("Pokémon errants", StaticEncounterData.IsSupported, GetRoaming, SetRoaming);
    }

    private static ListValue<(int Species, int Level)> GetRoaming(RomProject p)
    {
        return new([.. p.LoadStaticEncounters().Where(e => e.Kind == StaticKind.Roaming).Select(e => (e.Species, e.Level))]);
    }

    private static void SetRoaming(RomProject p, ListValue<(int Species, int Level)> value)
    {
        List<StaticEncounter> all = p.LoadStaticEncounters();
        foreach ((StaticEncounter encounter, (int species, int level)) in all.Where(e => e.Kind == StaticKind.Roaming).Zip(value.Items))
        {
            encounter.Species = species;
            encounter.Level = level;
        }

        p.SaveStaticEncounters(all);
    }

    private void Tweak<T>(string name, Func<RomProject, bool> isSupported, Func<RomProject, T> get, Action<RomProject, T> set,
        Func<T, bool>? isKnown = null)
    {
        const string Category = "Retouches";
        try
        {
            if (!isSupported(_source) || !isSupported(_original))
            {
                return;
            }

            T value = get(_source);
            if (EqualityComparer<T>.Default.Equals(value, get(_original)) || isKnown?.Invoke(value) == false)
            {
                return;
            }

            set(_original, value);
            if (!isSupported(_target))
            {
                _report.Add(Category, $"{name} (code non reconnu dans cette version)", TransferOutcome.Skipped);
                return;
            }

            set(_target, value);
            _report.Add(Category, name, TransferOutcome.Applied);
        }
        catch (Exception ex)
        {
            _report.Add(Category, $"{name} ({ex.Message})", TransferOutcome.Skipped);
        }
    }

    /// <summary>List compared by content.</summary>
    private readonly record struct ListValue<T>(IReadOnlyList<T> Items)
    {
        public bool Equals(ListValue<T> other)
        {
            return Items.SequenceEqual(other.Items);
        }

        public override int GetHashCode()
        {
            return Items.Count;
        }
    }

    // ------------------------------------------------------------------ Code

    private void TransferCode()
    {
        const string Category = "Code du jeu";
        byte[] before = _original.GetArm9View();
        byte[] after = _source.GetArm9View();
        if (before.Length != after.Length)
        {
            _report.Add(Category, "programme principal (taille différente)", TransferOutcome.Skipped);
        }
        else if (!before.AsSpan().SequenceEqual(after))
        {
            _target.Rom.DecompressArm9();
            byte[] arm9 = (byte[])_target.Rom.Arm9.Clone();
            if (Relocate(Category, "programme principal", before, after, arm9))
            {
                _target.Rom.Arm9 = arm9;
            }
        }

        foreach (OverlayEntry entry in _original.Rom.Arm9Overlays)
        {
            int id = (int)entry.Id;
            byte[] a = _original.Rom.GetFile((int)entry.FileId);
            byte[] c = _source.Rom.GetFile((int)entry.FileId);
            if (ReferenceEquals(a, c) || a.AsSpan().SequenceEqual(c))
            {
                continue;
            }

            TransferOverlay(Category, id, _original.Rom.GetOverlay(id), _source.Rom.GetOverlay(id));
        }
    }

    private void TransferOverlay(string category, int id, byte[] before, byte[] after)
    {
        string name = $"module {id}";
        if (before.AsSpan().SequenceEqual(after))
        {
            return;
        }

        if (_target.Rom.Arm9Overlays.All(o => o.Id != id))
        {
            _report.Add(category, $"{name} (absent de cette version)", TransferOutcome.Skipped);
            return;
        }

        if (before.Length != after.Length)
        {
            _report.Add(category, $"{name} (taille différente)", TransferOutcome.Skipped);
            return;
        }

        byte[] target = (byte[])_target.Rom.GetOverlay(id).Clone();
        if (Relocate(category, name, before, after, target))
        {
            _target.Rom.SetOverlay(id, target);
        }
    }

    /// <summary>Writes each changed range at the corresponding place of the target. Returns true if anything was
    /// written.</summary>
    private bool Relocate(string category, string name, byte[] before, byte[] after, byte[] target)
    {
        var relocator = new CodeRelocator(before, (byte[])target.Clone());
        bool isChanged = false;
        foreach ((int start, int length) in CodeRelocator.Changes(before, after))
        {
            string place = $"{name}, 0x{start:X}";
            int at = relocator.Find(start, length);
            if (at < 0)
            {
                _report.Add(category, $"{place} (emplacement introuvable ou valeur différente dans cette version)", TransferOutcome.Skipped);
            }
            else if (!relocator.IsIdentical && CodeRelocator.HasNewAddress(before, after, start, length))
            {
                _report.Add(category, $"{place} (adresse propre à la version d'origine)", TransferOutcome.Skipped);
            }
            else
            {
                after.AsSpan(start, length).CopyTo(target.AsSpan(at));
                _report.Add(category, place, at == start ? TransferOutcome.Applied : TransferOutcome.Adapted);
                isChanged = true;
            }
        }

        return isChanged;
    }
}
