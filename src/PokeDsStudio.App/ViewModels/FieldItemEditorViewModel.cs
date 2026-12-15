using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Items;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Editor for found items: Poké Balls on the ground and hidden items, with their location.</summary>
public partial class FieldItemEditorViewModel : ObservableObject
{
    public static readonly IReadOnlyList<string> KindFilters = ["Tous les objets", "Poké Balls au sol", "Objets cachés"];

    private readonly RomProject _project;
    private readonly List<FieldItem> _items;
    private readonly List<FieldItemEntryViewModel> _all;
    private readonly Dictionary<int, Bitmap?> _icons = [];

    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private int _kindFilter;
    [ObservableProperty] private FieldItemEntryViewModel? _selected;

    public ObservableCollection<FieldItemEntryViewModel> Entries { get; }
    public IReadOnlyList<string> ItemNames { get; }

    public IReadOnlyList<string> Kinds
    {
        get
        {
            return KindFilters;
        }
    }

    public bool HasIcons { get; }
    public bool IsSupported { get; }
    public string Summary { get; }
    internal ItemCatalog Catalog { get; }

    public FieldItemEditorViewModel(RomProject project)
    {
        _project = project;
        ItemNames = project.ItemNames.ToList();
        Catalog = ItemCatalog.Load(project);
        HasIcons = project.Game.Generation == 4 && project.Has(Core.Games.GameFile.ItemIcons);
        IsSupported = FieldItemData.IsSupported(project);
        _items = IsSupported ? project.LoadFieldItems() : [];
        _all = _items.Select(i => new FieldItemEntryViewModel(this, i)).ToList();
        Entries = new ObservableCollection<FieldItemEntryViewModel>(_all);
        Selected = Entries.FirstOrDefault();
        Summary = IsSupported
            ? $"{_items.Count(i => !i.IsHidden)} Poké Balls au sol, {_items.Count(i => i.IsHidden)} objets cachés"
            : "Objets trouvés introuvables dans cette ROM.";

        _pickup = PickupItems.LoadWithSource(project);
        if (_pickup is not null)
        {
            for (int k = 0; k < _pickup.Common.Length; k++)
            {
                PickupCommon.Add(new PickupSlotViewModel(_pickup.Common, k, $"{k + 1}"));
            }

            for (int k = 0; k < _pickup.Rare.Length; k++)
            {
                PickupRare.Add(new PickupSlotViewModel(_pickup.Rare, k, $"{k + 1}"));
            }
        }
    }

    // --- Pickup (Ability) ---
    private readonly PickupItems? _pickup;

    public bool HasPickup
    {
        get
        {
            return _pickup is not null;
        }
    }

    public ObservableCollection<PickupSlotViewModel> PickupCommon { get; } = [];
    public ObservableCollection<PickupSlotViewModel> PickupRare { get; } = [];

    partial void OnFilterChanged(string value)
    {
        Refresh();
    }

    partial void OnKindFilterChanged(int value)
    {
        Refresh();
    }

    private void Refresh()
    {
        FieldItemEntryViewModel? keep = Selected;
        Entries.Clear();
        foreach (FieldItemEntryViewModel e in _all.Where(e => e.Matches(Filter, KindFilter)))
        {
            Entries.Add(e);
        }

        Selected = keep is not null && Entries.Contains(keep) ? keep : Entries.FirstOrDefault();
    }

    public int ModifiedCount
    {
        get
        {
            return _items.Count(i => i.IsModified);
        }
    }

    internal void NotifyModified()
    {
        OnPropertyChanged(nameof(ModifiedCount));
    }

    internal Bitmap? LoadIcon(int itemId)
    {
        if (!HasIcons)
        {
            return null;
        }

        if (!_icons.TryGetValue(itemId, out Bitmap? icon))
        {
            _icons[itemId] = icon = Imaging.ToBitmap(_project.GetItemIcon(itemId));
        }

        return icon;
    }

    public void ApplyChanges()
    {
        if (IsSupported)
        {
            _project.SaveFieldItems(_items);
        }

        _pickup?.Save(_project);
        OnPropertyChanged(nameof(ModifiedCount));
    }
}

public partial class FieldItemEntryViewModel : ObservableObject
{
    public FieldItemEditorViewModel Owner { get; }
    public FieldItem Data { get; }

    public FieldItemEntryViewModel(FieldItemEditorViewModel owner, FieldItem data)
    {
        Owner = owner;
        Data = data;
    }

    public string Number
    {
        get
        {
            return $"{(Data.IsHidden ? "C" : "V")}{Data.Index:D3}";
        }
    }

    public string KindLabel
    {
        get
        {
            return Data.IsHidden
                ? $"Objet caché n° {Data.Index} (script {8000 + Data.Index})"
                : $"Poké Ball au sol n° {Data.Index} (script {7000 + Data.Index})";
        }
    }

    public string Location
    {
        get
        {
            return Data.Location;
        }
    }

    public string Name
    {
        get
        {
            return Owner.ItemNames.ElementAtOrDefault(Data.Item) is { Length: > 0 } n ? n : $"Objet #{Data.Item}";
        }
    }

    public string ListLabel
    {
        get
        {
            return Data.Quantity > 1 ? $"{Name} ×{Data.Quantity}" : Name;
        }
    }

    public Bitmap? Icon
    {
        get
        {
            return Owner.LoadIcon(Data.Item);
        }
    }

    public int MaxQuantity
    {
        get
        {
            return Data.MaxQuantity;
        }
    }

    /// <summary>Warning shown for items that progression depends on.</summary>
    public string? Warning
    {
        get
        {
            return Owner.Catalog.IsKeyItem(Data.Item) ? "Objet rare : le remplacer peut bloquer la progression de l'aventure."
                : Owner.Catalog.IsHm(Data.Item) ? "CS : la remplacer peut empêcher d'avancer dans l'aventure."
                : !Owner.Catalog.IsValid(Data.Item) ? "Objet inexistant ou inutilisable dans ce jeu."
                : null;
        }
    }

    public bool HasWarning
    {
        get
        {
            return Warning is not null;
        }
    }

    public bool Matches(string filter, int kind)
    {
        if (kind == 1 && Data.IsHidden || kind == 2 && !Data.IsHidden)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(filter))
        {
            return true;
        }

        filter = filter.Trim();
        return Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || Location.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || Number.Equals(filter, StringComparison.OrdinalIgnoreCase)
            || Data.Index.ToString() == filter.TrimStart('#');
    }

    public int Item
    {
        get
        {
            return Data.Item;
        }
        set
        {
            if (value <= 0 || value >= Owner.ItemNames.Count || value == Data.Item)
            {
                return;
            }

            Data.Item = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(ListLabel));
            OnPropertyChanged(nameof(Icon));
            OnPropertyChanged(nameof(Warning));
            OnPropertyChanged(nameof(HasWarning));
            Owner.NotifyModified();
        }
    }

    public int Quantity
    {
        get
        {
            return Data.Quantity;
        }
        set
        {
            int v = Math.Clamp(value, 1, Data.MaxQuantity);
            if (v == Data.Quantity)
            {
                return;
            }

            Data.Quantity = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ListLabel));
            Owner.NotifyModified();
        }
    }
}

/// <summary>A slot of a Pickup list (directly modifies the array of <see cref="PickupItems"/>).</summary>
public partial class PickupSlotViewModel(int[] list, int index, string label) : ObservableObject
{
    public string Label { get; } = label;

    public int Item
    {
        get
        {
            return list[index];
        }
        set
        {
            if (value < 0 || list[index] == value)
            {
                return;
            }

            list[index] = value;
            OnPropertyChanged();
        }
    }
}
