using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Graphics;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Statics;

namespace PokeDsStudio.App.ViewModels;

/// <summary>
/// Editor for "Pokémon fixes": the 3 starters, then the legendaries, gifts and Eggs found in the
/// event scripts. Changes are written to the project by <see cref="ApplyChanges"/>.
/// </summary>
public partial class StaticEncounterEditorViewModel : ObservableObject
{
    private readonly RomProject _project;
    private readonly List<StaticEncounterItemViewModel> _all;
    private readonly Dictionary<int, Bitmap?> _spriteCache = [];
    private int[]? _savedStarters;

    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private int _kindFilter;

    public IReadOnlyList<string> SpeciesNames { get; }
    public PokemonSprites Sprites { get; }
    public ObservableCollection<StaticEncounterItemViewModel> Items { get; }
    public ObservableCollection<StarterSlotViewModel> StarterSlots { get; } = [];
    public static IReadOnlyList<string> KindFilters { get; } = ["Tous", "Combats", "Dons", "Œufs", "Errants"];

    public bool HasStarters
    {
        get
        {
            return StarterSlots.Count > 0;
        }
    }

    public bool HasItems
    {
        get
        {
            return _all.Count > 0;
        }
    }

    public bool HasNoItems
    {
        get
        {
            return _all.Count == 0;
        }
    }

    public string Summary { get; }

    public StaticEncounterEditorViewModel(RomProject project, PokemonSprites sprites)
    {
        _project = project;
        Sprites = sprites;
        SpeciesNames = project.PokemonNames.ToList();

        if (Starters.IsSupported(project) && Starters.Load(project) is { } starters)
        {
            _savedStarters = starters;
            for (int i = 0; i < 3; i++)
            {
                StarterSlots.Add(new StarterSlotViewModel(this, i, starters[i]));
            }
        }

        List<StaticEncounter> statics;
        try
        {
            statics = project.LoadStaticEncounters();
        }
        catch (Exception)
        {
            statics = [];
        }

        _all = statics.Select(s => new StaticEncounterItemViewModel(this, s)).ToList();
        Items = new ObservableCollection<StaticEncounterItemViewModel>(_all);

        int battles = statics.Count(s => s.Kind == StaticKind.Battle);
        int gifts = statics.Count(s => s.Kind == StaticKind.Gift);
        int eggs = statics.Count(s => s.Kind == StaticKind.Egg);
        Summary = $"{battles} combat(s), {gifts} don(s), {eggs} œuf(s)"
            + (statics.Count(s => s.Kind == StaticKind.Roaming) is > 0 and var n ? $", {n} Pokémon errant(s)" : "") + " trouvés dans le jeu";
    }

    internal string SpeciesName(int species)
    {
        return species >= 0 && species < SpeciesNames.Count ? SpeciesNames[species] : $"#{species}";
    }

    internal Bitmap? GetSprite(int species)
    {
        if (species <= 0 || !Sprites.IsSupported)
        {
            return null;
        }

        if (!_spriteCache.TryGetValue(species, out Bitmap? bmp))
        {
            try
            {
                bmp = Imaging.ToBitmap(Sprites.GetFront(species));
            }
            catch (Exception)
            {
                bmp = null;
            }

            _spriteCache[species] = bmp;
        }

        return bmp;
    }

    partial void OnFilterChanged(string value)
    {
        Refilter();
    }

    partial void OnKindFilterChanged(int value)
    {
        Refilter();
    }

    private void Refilter()
    {
        Items.Clear();
        foreach (StaticEncounterItemViewModel item in _all.Where(i => i.Matches(Filter, KindFilter)))
        {
            Items.Add(item);
        }
    }

    public int ModifiedCount
    {
        get
        {
            return _all.Count(i => i.Encounter.IsModified) + (AreStartersModified ? 1 : 0);
        }
    }

    private bool AreStartersModified
    {
        get
        {
            return _savedStarters is not null
                && StarterSlots.Select(s => s.Species).SequenceEqual(_savedStarters) is false;
        }
    }

    internal void NotifyModified()
    {
        OnPropertyChanged(nameof(ModifiedCount));
    }

    /// <summary>Writes the modified starters and static encounters into the project.</summary>
    public void ApplyChanges()
    {
        if (AreStartersModified && _savedStarters is { } previous)
        {
            int[] chosen = [.. StarterSlots.Select(s => s.Species)];
            Starters.Save(_project, chosen);
            // Introduction texts ("TURTWIG, le Pokémon Plante…"): best-effort.
            try
            {
                Starters.UpdateTexts(_project, previous, chosen, _project.LoadPersonal());
            }
            catch (Exception) { }

            _savedStarters = chosen;
            NotifyModified();
        }

        var modified = _all.Select(i => i.Encounter).Where(e => e.IsModified).ToList();
        if (modified.Count > 0)
        {
            _project.SaveStaticEncounters(modified);
        }
    }
}

/// <summary>One of the 3 starters.</summary>
public partial class StarterSlotViewModel : ObservableObject
{
    private readonly StaticEncounterEditorViewModel _owner;

    public string Label { get; }
    public int Species { get; private set; }

    public Bitmap? Sprite
    {
        get
        {
            return _owner.GetSprite(Species);
        }
    }

    public StarterSlotViewModel(StaticEncounterEditorViewModel owner, int index, int species)
    {
        _owner = owner;
        Label = $"Starter {index + 1}";
        Species = species;
    }

    public int SpeciesIndex
    {
        get
        {
            return Species < _owner.SpeciesNames.Count ? Species : -1;
        }
        set
        {
            if (value <= 0 || value == Species)
            {
                return;
            }

            Species = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Sprite));
            _owner.NotifyModified();
        }
    }
}

/// <summary>A static encounter (battle, gift or Egg).</summary>
public partial class StaticEncounterItemViewModel : ObservableObject
{
    private readonly StaticEncounterEditorViewModel _owner;

    public StaticEncounter Encounter { get; }

    public string KindLabel
    {
        get
        {
            return Encounter.Kind.Label();
        }
    }

    public string Location
    {
        get
        {
            return Encounter.Location.Length > 0 ? Encounter.Location : $"Script n°{Encounter.ScriptFile}";
        }
    }

    public string Origin
    {
        get
        {
            return $"À l'origine : {_owner.SpeciesName(Encounter.OriginalSpecies)}"
                + (Encounter.HasLevel ? $" N{Encounter.OriginalLevel}" : "");
        }
    }

    public string? OccurrencesHint
    {
        get
        {
            return Encounter.MaxSpecies < 649
                ? $"Seuls les Pokémon n° 1 à {Encounter.MaxSpecies} sont possibles ici."
                : Encounter.Kind == StaticKind.Roaming ? "Chaque errant doit être d'une espèce différente."
                : Encounter.Occurrences > 1
                ? $"Écrit à {Encounter.Occurrences} endroits (variantes, statues identiques…) : tous sont modifiés."
                : null;
        }
    }

    public bool HasOccurrences
    {
        get
        {
            return OccurrencesHint is not null;
        }
    }

    public bool HasLevel
    {
        get
        {
            return Encounter.HasLevel;
        }
    }

    public bool HasForm
    {
        get
        {
            return Encounter.HasForm;
        }
    }

    public bool IsModified
    {
        get
        {
            return Encounter.IsModified;
        }
    }

    public Bitmap? Sprite
    {
        get
        {
            return _owner.GetSprite(Encounter.Species);
        }
    }

    public StaticEncounterItemViewModel(StaticEncounterEditorViewModel owner, StaticEncounter encounter)
    {
        _owner = owner;
        Encounter = encounter;
    }

    public bool Matches(string filter, int kind)
    {
        if (kind > 0 && (int)Encounter.Kind != kind - 1)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(filter))
        {
            return true;
        }

        string f = filter.Trim();
        return Location.Contains(f, StringComparison.OrdinalIgnoreCase)
            || _owner.SpeciesName(Encounter.Species).Contains(f, StringComparison.OrdinalIgnoreCase)
            || _owner.SpeciesName(Encounter.OriginalSpecies).Contains(f, StringComparison.OrdinalIgnoreCase);
    }

    private void Changed(string? property = null)
    {
        if (property is not null)
        {
            OnPropertyChanged(property);
        }

        OnPropertyChanged(nameof(IsModified));
        _owner.NotifyModified();
    }

    public int SpeciesIndex
    {
        get
        {
            return Encounter.Species < _owner.SpeciesNames.Count ? Encounter.Species : -1;
        }
        set
        {
            if (value <= 0 || value == Encounter.Species)
            {
                return;
            }

            if (value > Encounter.MaxSpecies)
            {
                OnPropertyChanged(); // species not possible here: the list goes back to the old one
                return;
            }

            Encounter.Species = value;
            OnPropertyChanged(nameof(Sprite));
            Changed(nameof(SpeciesIndex));
        }
    }

    public int Level
    {
        get
        {
            return Encounter.Level;
        }
        set
        {
            value = Math.Clamp(value, 1, 100);
            if (value == Encounter.Level)
            {
                return;
            }

            Encounter.Level = value;
            Changed(nameof(Level));
        }
    }

    public int Form
    {
        get
        {
            return Encounter.Form;
        }
        set
        {
            value = Math.Clamp(value, 0, 31);
            if (value == Encounter.Form)
            {
                return;
            }

            Encounter.Form = value;
            Changed(nameof(Form));
        }
    }
}
