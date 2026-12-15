using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Graphics;
using PokeDsStudio.Core.Places;

namespace PokeDsStudio.App.ViewModels;

/// <summary>"Lieux spéciaux" tab: Headbutt, Safari Zone, Underground… One shared view for all the tables.</summary>
public partial class SpecialPlacesViewModel : ObservableObject
{
    private readonly RomProject _project;
    private readonly SpecialPlaces _places;
    private readonly PokemonSprites _sprites;
    private readonly Dictionary<int, Bitmap?> _spriteCache = [];
    private readonly SpecialPlaces.ValueNames _names;

    [ObservableProperty] private PlaceTableViewModel? _selectedTable;

    public SpecialPlacesViewModel(RomProject project, SpecialPlaces places, PokemonSprites sprites)
    {
        _project = project;
        _places = places;
        _sprites = sprites;
        _names = new SpecialPlaces.ValueNames(project);
        SpeciesNames = [.. project.PokemonNames];
        ItemNames = [.. project.ItemNames.Select((n, i) => i == 0 ? "(aucun)" : n)];
        MoveNames = [.. project.MoveNames.Select((n, i) => i == 0 ? "(aucune)" : n)];
        Tables = [.. places.Tables.Select(t => new PlaceTableViewModel(this, t))];
        SelectedTable = Tables[0];
    }

    public IReadOnlyList<PlaceTableViewModel> Tables { get; }
    public IReadOnlyList<string> SpeciesNames { get; }
    public IReadOnlyList<string> ItemNames { get; }
    public IReadOnlyList<string> MoveNames { get; }

    internal string Text(PlaceField f)
    {
        return _names.Text(f);
    }

    private readonly Dictionary<(PlaceFieldKind, int, int), IReadOnlyList<string>> _ranges = [];

    /// <summary>Names of the allowed values, shared between fields: Berries only for a Berry tree.</summary>
    internal IReadOnlyList<string> Choices(PlaceField f)
    {
        IReadOnlyList<string> all = f.Kind switch
        {
            PlaceFieldKind.Species => SpeciesNames,
            PlaceFieldKind.Item => ItemNames,
            PlaceFieldKind.Move => MoveNames,
            _ => f.Options,
        };
        if (f.Min <= 1 && f.Kind != PlaceFieldKind.Option)
        {
            return all;
        }

        if (!_ranges.TryGetValue((f.Kind, f.Min, f.Max), out IReadOnlyList<string>? range) || f.Kind == PlaceFieldKind.Option)
        {
            _ranges[(f.Kind, f.Min, f.Max)] = range = [.. all.Skip(f.Min).Take(f.Max - f.Min + 1)];
        }

        return range;
    }

    internal Bitmap? GetSprite(int species)
    {
        if (species <= 0 || !_sprites.IsSupported)
        {
            return null;
        }

        if (!_spriteCache.TryGetValue(species, out Bitmap? bmp))
        {
            try
            {
                bmp = Imaging.ToBitmap(_sprites.GetFront(species));
            }
            catch (Exception)
            {
                bmp = null;
            }

            _spriteCache[species] = bmp;
        }

        return bmp;
    }

    public void ApplyChanges()
    {
        if (!_places.IsModified)
        {
            return;
        }

        _places.Save(_project);
        foreach (PlaceTableViewModel t in Tables)
        {
            t.RefreshAll();
        }
    }
}

/// <summary>A table (Headbutt, Game Corner…): list of places and details of the chosen place.</summary>
public partial class PlaceTableViewModel : ObservableObject
{
    private readonly List<PlaceGroupViewModel> _all;

    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private PlaceGroupViewModel? _selected;

    public PlaceTableViewModel(SpecialPlacesViewModel owner, PlaceTable table)
    {
        Owner = owner;
        Table = table;
        _all = [.. table.Groups.Select(g => new PlaceGroupViewModel(this, g))];
        foreach (PlaceGroupViewModel g in _all)
        {
            Groups.Add(g);
        }

        Selected = Groups.FirstOrDefault();
    }

    internal SpecialPlacesViewModel Owner { get; }
    internal PlaceTable Table { get; }

    public string Name
    {
        get
        {
            return Table.Name;
        }
    }

    public string Help
    {
        get
        {
            return Table.Help;
        }
    }

    public ObservableCollection<PlaceGroupViewModel> Groups { get; } = [];

    public bool HasSeveralGroups
    {
        get
        {
            return _all.Count > 1;
        }
    }

    public int ModifiedCount
    {
        get
        {
            return Table.ModifiedCount;
        }
    }

    partial void OnFilterChanged(string value)
    {
        PlaceGroupViewModel? keep = Selected;
        Groups.Clear();
        foreach (PlaceGroupViewModel g in _all.Where(g => g.Matches(value)))
        {
            Groups.Add(g);
        }

        Selected = keep is not null && Groups.Contains(keep) ? keep : Groups.FirstOrDefault();
    }

    /// <summary>A value changed: the percentages of the whole table depend on it.</summary>
    internal void NotifyModified(bool isShared)
    {
        OnPropertyChanged(nameof(ModifiedCount));
        Selected?.Refresh(isShared);
    }

    internal void RefreshAll()
    {
        foreach (PlaceGroupViewModel g in _all)
        {
            g.Refresh(true);
        }

        OnPropertyChanged(nameof(ModifiedCount));
    }
}

/// <summary>A place of the list.</summary>
public partial class PlaceGroupViewModel(PlaceTableViewModel table, PlaceGroup data) : ObservableObject
{
    private List<PlaceSectionViewModel>? _sections;

    internal PlaceTableViewModel Table { get; } = table;

    public string Name
    {
        get
        {
            return data.Name;
        }
    }

    public string Detail
    {
        get
        {
            return data.Detail;
        }
    }

    public bool IsModified
    {
        get
        {
            return data.IsModified;
        }
    }

    /// <summary>First Pokémon of the place, for the list.</summary>
    public string Summary
    {
        get
        {
            return string.Join(", ", data.Rows.Select(r => r.Species).OfType<PlaceField>()
                .Where(f => f.Value > 0).Select(Table.Owner.Text).Distinct().Take(4));
        }
    }

    public bool HasSummary
    {
        get
        {
            return Summary.Length > 0;
        }
    }

    /// <summary>Created on first opening: the Safari Zone has nearly 3,000 rows.</summary>
    public IReadOnlyList<PlaceSectionViewModel> Sections
    {
        get
        {
            return _sections ??= [.. data.Sections.Select(s => new PlaceSectionViewModel(this, s))];
        }
    }

    public bool Matches(string filter)
    {
        filter = filter.Trim();
        bool Has(string s)
        {
            return s.Contains(filter, StringComparison.CurrentCultureIgnoreCase);
        }

        return filter.Length == 0 || Has(Name) || Has(Detail)
            || data.Rows.Any(r => Has(r.Label) || r.Fields.Any(f => f.Kind != PlaceFieldKind.Number && f.Value > 0 && Has(Table.Owner.Text(f))));
    }

    [RelayCommand]
    private void Reset()
    {
        foreach (PlaceRow r in data.Rows)
        {
            r.Reset();
        }

        foreach (PlaceRowViewModel r in Sections.SelectMany(s => s.Rows))
        {
            r.Refresh();
        }

        Table.NotifyModified(true);
    }

    internal void Refresh(bool isShared)
    {
        OnPropertyChanged(nameof(IsModified));
        OnPropertyChanged(nameof(Summary));
        if (isShared && _sections is not null)
        {
            foreach (PlaceRowViewModel r in _sections.SelectMany(s => s.Rows))
            {
                r.Refresh();
            }
        }
    }
}

public sealed class PlaceSectionViewModel(PlaceGroupViewModel group, PlaceSection data)
{
    public string Title
    {
        get
        {
            return data.Title;
        }
    }

    public string? Note
    {
        get
        {
            return data.Note;
        }
    }

    public bool HasNote
    {
        get
        {
            return !string.IsNullOrEmpty(data.Note);
        }
    }

    public bool HasRows
    {
        get
        {
            return data.Rows.Count > 0;
        }
    }

    public IReadOnlyList<PlaceRowViewModel> Rows { get; } = [.. data.Rows.Select(r => new PlaceRowViewModel(group, r))];
}

public partial class PlaceRowViewModel : ObservableObject
{
    private readonly PlaceGroupViewModel _group;
    private readonly PlaceRow _data;

    public PlaceRowViewModel(PlaceGroupViewModel group, PlaceRow data)
    {
        _group = group;
        _data = data;
        Fields = [.. data.Fields.Select(f => new PlaceFieldViewModel(this, f))];
    }

    internal PlaceTableViewModel Table
    {
        get
        {
            return _group.Table;
        }
    }

    public string Label
    {
        get
        {
            return _data.Label;
        }
    }

    public IReadOnlyList<PlaceFieldViewModel> Fields { get; }

    public bool HasSprite
    {
        get
        {
            return _data.Species is not null;
        }
    }

    public Bitmap? Sprite
    {
        get
        {
            return _data.Species is { } f ? Table.Owner.GetSprite(f.Value) : null;
        }
    }

    public bool IsModified
    {
        get
        {
            return _data.IsModified;
        }
    }

    /// <summary>Long rows (Pokéwalker) take the full width, the others sit side by side.</summary>
    public double Width
    {
        get
        {
            return _data.Fields.Count > 4 ? 900 : 440;
        }
    }

    internal void Set(PlaceField field, int value)
    {
        _data.Set(field, value);
        Refresh();
        Table.NotifyModified(field.ShareGroup is not null);
    }

    [RelayCommand]
    private void Reset()
    {
        _data.Reset();
        Refresh();
        Table.NotifyModified(_data.Fields.Any(f => f.ShareGroup is not null));
    }

    internal void Refresh()
    {
        OnPropertyChanged(nameof(IsModified));
        OnPropertyChanged(nameof(Sprite));
        foreach (PlaceFieldViewModel f in Fields)
        {
            f.Refresh();
        }
    }
}

public sealed class PlaceFieldViewModel(PlaceRowViewModel row, PlaceField data) : ObservableObject
{
    public string Label
    {
        get
        {
            return data.Label;
        }
    }

    public bool IsNumber
    {
        get
        {
            return data.Kind == PlaceFieldKind.Number;
        }
    }

    public bool IsChoice
    {
        get
        {
            return !IsNumber;
        }
    }

    public int Min
    {
        get
        {
            return Math.Min(data.Min, data.Original);
        }
    }

    public int Max
    {
        get
        {
            return Math.Max(data.Max, data.Original);
        }
    }

    public double ChoiceWidth
    {
        get
        {
            return data.Kind == PlaceFieldKind.Option ? 110 : data.Kind == PlaceFieldKind.Species ? 140 : 165;
        }
    }

    public double NumberWidth
    {
        get
        {
            return Max > 999 ? 76 : 58;
        }
    }

    private readonly IReadOnlyList<string> _choices = data.Kind == PlaceFieldKind.Number ? [] : row.Table.Owner.Choices(data);

    /// <summary>Value of the first choice: 0 for complete lists.</summary>
    private readonly int _first = data.Min > 1 || data.Kind == PlaceFieldKind.Option ? data.Min : 0;

    public IReadOnlyList<string> Choices
    {
        get
        {
            return _choices;
        }
    }

    public int Index
    {
        get
        {
            return data.Value - _first is var i && i >= 0 && i < _choices.Count ? i : -1;
        }
        set
        {
            // -1: the list is cleared (reload); this is not a user choice.
            if (IsChoice && value >= 0 && value < _choices.Count && value + _first != data.Value)
            {
                row.Set(data, value + _first);
            }
        }
    }

    public int? Number
    {
        get
        {
            return data.Value;
        }
        set
        {
            if (IsNumber && value is { } v && v != data.Value)
            {
                row.Set(data, v);
            }
        }
    }

    public string? Share
    {
        get
        {
            return row.Table.Table.Share(data) is { } s ? $"{s:0.0} %" : null;
        }
    }

    public bool HasShare
    {
        get
        {
            return data.ShareGroup is not null;
        }
    }

    internal void Refresh()
    {
        OnPropertyChanged(nameof(Index));
        OnPropertyChanged(nameof(Number));
        OnPropertyChanged(nameof(Share));
    }
}
