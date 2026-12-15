using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Graphics;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Wild encounter editor: one zone per encounter file, sections as cards.</summary>
public partial class EncounterEditorViewModel : ObservableObject
{
    private readonly RomProject _project;
    private readonly List<EncounterZoneViewModel> _all;
    private readonly Dictionary<int, Bitmap?> _spriteCache = [];

    /// <summary>B2W2: Hidden Grottoes, added at the end of the list.</summary>
    private readonly HiddenGrottoes? _grottoes;

    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private EncounterZoneViewModel? _selected;
    [ObservableProperty] private int _selectedSeasonIndex;
    [ObservableProperty] private bool _showEmptySections;

    public ObservableCollection<EncounterZoneViewModel> Zones { get; }

    /// <summary>Sections of the selected zone and season.</summary>
    public ObservableCollection<EncounterSectionViewModel> Sections { get; } = [];
    public ObservableCollection<string> Seasons { get; } = [];
    public IReadOnlyList<string> SpeciesNames { get; }
    public PokemonSprites Sprites { get; }

    public int Generation
    {
        get
        {
            return _project.Game.Generation;
        }
    }

    /// <summary>Gen 5 encodes a form together with the species.</summary>
    public bool HasForms
    {
        get
        {
            return Generation == 5;
        }
    }

    public bool HasSeasons
    {
        get
        {
            return Seasons.Count > 1;
        }
    }

    public string SeasonLabel
    {
        get
        {
            return Selected?.GrottoIndex is not null ? "Version" : "Saison";
        }
    }

    public bool HasSelection
    {
        get
        {
            return Selected is not null;
        }
    }

    public bool HasNoVisibleSection
    {
        get
        {
            return Selected is not null && Sections.Count == 0;
        }
    }

    public EncounterEditorViewModel(RomProject project, PokemonSprites sprites)
    {
        _project = project;
        Sprites = sprites;
        SpeciesNames = project.PokemonNames.ToList();

        _all = project.LoadEncounters().Select(z => new EncounterZoneViewModel(this, z)).ToList();
        _grottoes = HiddenGrottoes.Load(project);
        if (_grottoes is not null)
        {
            for (int g = 0; g < _grottoes.Grottoes.Count; g++)
            {
                _all.Add(new EncounterZoneViewModel(this, _grottoes.ToZone(g, project.Game), g));
            }
        }

        Zones = new ObservableCollection<EncounterZoneViewModel>(_all);
        Selected = Zones.FirstOrDefault(z => z.HasEncounters) ?? Zones.FirstOrDefault();
    }

    internal string SpeciesName(int species)
    {
        return species >= 0 && species < _project.PokemonNames.Count ? _project.PokemonNames[species] : $"#{species}";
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
        EncounterZoneViewModel? keep = Selected;
        Zones.Clear();
        foreach (EncounterZoneViewModel z in _all.Where(z => z.Matches(value)))
        {
            Zones.Add(z);
        }

        if (keep is not null && Zones.Contains(keep))
        {
            Selected = keep;
        }
    }

    partial void OnSelectedChanged(EncounterZoneViewModel? value)
    {
        int season = SelectedSeasonIndex;
        Seasons.Clear();
        if (value is not null)
        {
            foreach (EncounterTable t in value.Zone.Tables)
            {
                Seasons.Add(t.Name);
            }
        }

        OnPropertyChanged(nameof(HasSeasons));
        OnPropertyChanged(nameof(SeasonLabel));
        OnPropertyChanged(nameof(HasSelection));
        // Keeps the chosen season from one zone to the next if possible.
        SelectedSeasonIndex = Seasons.Count > 1 ? Math.Clamp(season, 0, Seasons.Count - 1) : 0;
        RebuildSections();
    }

    partial void OnSelectedSeasonIndexChanged(int value)
    {
        RebuildSections();
    }

    partial void OnShowEmptySectionsChanged(bool value)
    {
        RebuildSections();
    }

    private void RebuildSections()
    {
        Sections.Clear();
        EncounterZoneViewModel? zone = Selected;
        if (zone is not null && zone.Zone.Tables.Count > 0)
        {
            int t = Math.Clamp(SelectedSeasonIndex, 0, zone.Zone.Tables.Count - 1);
            foreach (EncounterSectionViewModel s in zone.SectionsOf(t))
            {
                if (ShowEmptySections || !s.Section.IsEmpty)
                {
                    Sections.Add(s);
                }
            }
        }

        OnPropertyChanged(nameof(HasNoVisibleSection));
    }

    public int ModifiedCount
    {
        get
        {
            return _all.Count(z => z.IsModified);
        }
    }

    internal void NotifyModified()
    {
        OnPropertyChanged(nameof(ModifiedCount));
    }

    /// <summary>Writes the modified zones into the project (the ROM is only written on save).</summary>
    public void ApplyChanges()
    {
        var modified = _all.Where(z => z.IsModified && z.GrottoIndex is null).Select(z => z.Zone).ToList();
        if (modified.Count > 0)
        {
            _project.SaveEncounters(modified);
        }

        var grottoes = _all.Where(z => z.IsModified && z.GrottoIndex is not null).ToList();
        if (_grottoes is not null && grottoes.Count > 0)
        {
            foreach (EncounterZoneViewModel z in grottoes)
            {
                _grottoes.ReadZone(z.GrottoIndex!.Value, z.Zone);
            }

            _grottoes.Save(_project);
        }
    }
}

public partial class EncounterZoneViewModel : ObservableObject
{
    private readonly EncounterEditorViewModel _owner;
    private readonly Dictionary<int, List<EncounterSectionViewModel>> _sections = [];

    public EncounterZone Zone { get; }
    public string Name { get; }

    /// <summary>Hidden Grotto index (B2W2), null for an ordinary zone.</summary>
    public int? GrottoIndex { get; }

    public string Number
    {
        get
        {
            return GrottoIndex is null ? $"n°{Zone.Index}" : "N2/B2";
        }
    }

    public bool HasEncounters { get; }

    /// <summary>Summary shown in the list: main species of the first table.</summary>
    public string Summary { get; }

    public double ListOpacity
    {
        get
        {
            return HasEncounters ? 1.0 : 0.5;
        }
    }

    [ObservableProperty] private bool _isModified;

    public EncounterZoneViewModel(EncounterEditorViewModel owner, EncounterZone zone, int? grottoIndex = null)
    {
        _owner = owner;
        Zone = zone;
        GrottoIndex = grottoIndex;
        Name = zone.LocationNames.Count > 0 ? string.Join(", ", zone.LocationNames) : $"Zone n°{zone.Index}";
        HasEncounters = zone.HasEncounters;
        List<string> species = zone.Tables.FirstOrDefault()?.Sections
            .SelectMany(s => s.Slots).Select(s => s.Species).Where(s => s > 0).Distinct().Take(4)
            .Select(owner.SpeciesName).ToList() ?? [];
        Summary = species.Count > 0 ? string.Join(", ", species) : "Aucune rencontre";
    }

    public bool Matches(string filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return true;
        }

        filter = filter.Trim();
        if (Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase) || Zone.Index.ToString() == filter.TrimStart('n', '°', '#'))
        {
            return true;
        }

        return Zone.AllSlots.Any(s => s.Species > 0 &&
            _owner.SpeciesName(s.Species).Contains(filter, StringComparison.CurrentCultureIgnoreCase));
    }

    internal IReadOnlyList<EncounterSectionViewModel> SectionsOf(int table)
    {
        if (!_sections.TryGetValue(table, out List<EncounterSectionViewModel>? list))
        {
            list = Zone.Tables[table].Sections.Select(s => new EncounterSectionViewModel(_owner, this, s)).ToList();
            _sections[table] = list;
        }

        return list;
    }

    internal void MarkModified()
    {
        IsModified = true;
        _owner.NotifyModified();
    }
}

public partial class EncounterSectionViewModel : ObservableObject
{
    private readonly EncounterZoneViewModel _zone;

    public EncounterSection Section { get; }

    public string Name
    {
        get
        {
            return Section.Name;
        }
    }

    public string? Note
    {
        get
        {
            return Section.Note;
        }
    }

    public bool HasNote
    {
        get
        {
            return !string.IsNullOrEmpty(Section.Note);
        }
    }

    public bool HasRate
    {
        get
        {
            return Section.Rate is not null;
        }
    }

    public List<EncounterSlotViewModel> Slots { get; }

    public EncounterSectionViewModel(EncounterEditorViewModel owner, EncounterZoneViewModel zone, EncounterSection section)
    {
        _zone = zone;
        Section = section;
        Slots = section.Slots.Select((s, i) => new EncounterSlotViewModel(owner, zone, s, i + 1)).ToList();
    }

    /// <summary>Encounter rate of the method (0 = disabled).</summary>
    public int Rate
    {
        get
        {
            return Section.Rate ?? 0;
        }
        set
        {
            value = Math.Clamp(value, 0, 255);
            if (Section.Rate is null || Section.Rate == value)
            {
                return;
            }

            Section.Rate = value;
            OnPropertyChanged();
            _zone.MarkModified();
        }
    }
}

public partial class EncounterSlotViewModel : ObservableObject
{
    private readonly EncounterEditorViewModel _owner;
    private readonly EncounterZoneViewModel _zone;

    public EncounterSlot Slot { get; }
    public string Number { get; }

    public bool HasLevels
    {
        get
        {
            return Slot.HasLevels;
        }
    }

    public bool HasLevelRange
    {
        get
        {
            return Slot.HasLevels && Slot.HasLevelRange;
        }
    }

    public bool HasForm
    {
        get
        {
            return _owner.HasForms;
        }
    }

    public string PercentText
    {
        get
        {
            return Slot.Percent > 0 ? $"{Slot.Percent} %" : "—";
        }
    }

    public string LevelLabel
    {
        get
        {
            return HasLevelRange ? "Niv. min" : "Niveau";
        }
    }

    public EncounterSlotViewModel(EncounterEditorViewModel owner, EncounterZoneViewModel zone, EncounterSlot slot, int number)
    {
        _owner = owner;
        _zone = zone;
        Slot = slot;
        Number = $"#{number}";
    }

    public Bitmap? Sprite
    {
        get
        {
            return _owner.GetSprite(Slot.Species);
        }
    }

    /// <summary>Index in the species list (bound to the ComboBox SelectedIndex).</summary>
    public int SpeciesIndex
    {
        get
        {
            return Slot.Species < _owner.SpeciesNames.Count ? Slot.Species : -1;
        }
        set
        {
            // -1: the ComboBox is cleared (list reloaded); this is not a user choice.
            if (value < 0 || value == Slot.Species)
            {
                return;
            }

            Slot.Species = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Sprite));
            _zone.MarkModified();
        }
    }

    public int Form
    {
        get
        {
            return Slot.Form;
        }
        set
        {
            value = Math.Clamp(value, 0, 31);
            if (value == Slot.Form)
            {
                return;
            }

            Slot.Form = value;
            OnPropertyChanged();
            _zone.MarkModified();
        }
    }

    public int MinLevel
    {
        get
        {
            return Slot.MinLevel;
        }
        set
        {
            value = Math.Clamp(value, 0, 100);
            if (value == Slot.MinLevel)
            {
                return;
            }

            Slot.MinLevel = value;
            // Single level: min and max stay equal.
            if (!Slot.HasLevelRange)
            {
                Slot.MaxLevel = value;
            }

            OnPropertyChanged();
            _zone.MarkModified();
        }
    }

    public int MaxLevel
    {
        get
        {
            return Slot.MaxLevel;
        }
        set
        {
            value = Math.Clamp(value, 0, 100);
            if (value == Slot.MaxLevel)
            {
                return;
            }

            Slot.MaxLevel = value;
            OnPropertyChanged();
            _zone.MarkModified();
        }
    }
}
