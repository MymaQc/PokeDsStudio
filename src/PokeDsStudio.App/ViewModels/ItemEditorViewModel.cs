using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Items;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Item editor: filterable list (with icons in Gen 4) and detail record.</summary>
public partial class ItemEditorViewModel : ObservableObject
{
    private readonly RomProject _project;
    private readonly List<ItemEntryViewModel> _all;
    private readonly HashSet<ItemData> _modified = [];

    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private ItemEntryViewModel? _selected;

    public ObservableCollection<ItemEntryViewModel> Entries { get; }
    public IReadOnlyList<string> TypeNames { get; }
    public IReadOnlyList<string> Pockets { get; }

    public int Generation
    {
        get
        {
            return _project.Game.Generation;
        }
    }

    public bool HasIcons { get; }

    public ItemEditorViewModel(RomProject project)
    {
        _project = project;
        TypeNames = project.TypeNames.ToList();
        Pockets = ItemData.PocketNames(project.Game.Generation);
        HasIcons = project.Has(Core.Games.GameFile.ItemIcons);

        List<ItemData> data = project.LoadItemData();
        IReadOnlyList<string> names = project.ItemNames;
        IReadOnlyList<ItemIndexEntry> index = project.GetItemIndex();
        // Several item numbers can share the same data (unused items in Gen 4).
        var shareCount = index.GroupBy(e => e.DataIndex).ToDictionary(g => g.Key, g => g.Count());
        _all = index
            .Where(e => e.ItemId > 0 && e.DataIndex < data.Count && data[e.DataIndex].IsValid)
            .Select(e => new ItemEntryViewModel(this, e, data[e.DataIndex],
                e.ItemId < names.Count ? names[e.ItemId] : $"Objet #{e.ItemId}",
                shareCount[e.DataIndex]))
            .ToList();
        Entries = new ObservableCollection<ItemEntryViewModel>(_all);
        Selected = Entries.FirstOrDefault();
    }

    partial void OnFilterChanged(string value)
    {
        Entries.Clear();
        foreach (ItemEntryViewModel e in _all.Where(e => e.Matches(value)))
        {
            Entries.Add(e);
        }
    }

    public int ModifiedCount
    {
        get
        {
            return _modified.Count;
        }
    }

    internal Bitmap? LoadIcon(int itemId)
    {
        return HasIcons ? Imaging.ToBitmap(_project.GetItemIcon(itemId)) : null;
    }

    internal void NotifyModified(ItemData data)
    {
        _modified.Add(data);
        OnPropertyChanged(nameof(ModifiedCount));
    }

    public void ApplyChanges()
    {
        if (_modified.Count > 0)
        {
            _project.SaveItemData(_modified);
        }
    }
}

public partial class ItemEntryViewModel : ObservableObject
{
    private readonly ItemEditorViewModel _owner;
    private Bitmap? _icon;
    private bool _isIconLoaded;

    public ItemIndexEntry Entry { get; }
    public ItemData Data { get; }
    public string Name { get; }

    public int Index
    {
        get
        {
            return Entry.ItemId;
        }
    }

    public string Number
    {
        get
        {
            return $"#{Entry.ItemId:D3}";
        }
    }

    public string DataInfo { get; }

    public ItemEntryViewModel(ItemEditorViewModel owner, ItemIndexEntry entry, ItemData data, string name, int shared)
    {
        _owner = owner;
        Entry = entry;
        Data = data;
        Name = string.IsNullOrWhiteSpace(name) ? $"#{entry.ItemId}" : name;
        DataInfo = shared > 1
            ? $"Données n° {entry.DataIndex} (partagées avec {shared - 1} autre(s) objet(s))"
            : $"Données n° {entry.DataIndex}";
    }

    public bool Matches(string filter)
    {
        return string.IsNullOrWhiteSpace(filter) ||
            Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase) ||
            Index.ToString() == filter.Trim().TrimStart('#');
    }

    public Bitmap? Icon
    {
        get
        {
            if (!_isIconLoaded)
            {
                _icon = _owner.LoadIcon(Index);
                _isIconLoaded = true;
            }

            return _icon;
        }
    }

    private void Changed(string? property = null)
    {
        OnPropertyChanged(property);
        _owner.NotifyModified(Data);
    }

    private static byte B(int v)
    {
        return (byte)Math.Clamp(v, 0, 255);
    }

    /// <summary>Actual price in Poké Dollars (Gen 5 stores it divided by 10).</summary>
    public int Price
    {
        get
        {
            return Data.Price;
        }
        set
        {
            int max = _owner.Generation == 5 ? 655350 : 65535;
            int v = Math.Clamp(value, 0, max);
            if (_owner.Generation == 5)
            {
                v -= v % 10;
            }

            if (v != Data.Price)
            {
                Data.Price = v;
                Changed();
            }
        }
    }

    public int HoldEffect
    {
        get
        {
            return Data.HoldEffect;
        }
        set
        {
            if (B(value) != Data.HoldEffect)
            {
                Data.HoldEffect = B(value);
                Changed();
            }
        }
    }

    public int HoldEffectParam
    {
        get
        {
            return Data.HoldEffectParam;
        }
        set
        {
            if (B(value) != Data.HoldEffectParam)
            {
                Data.HoldEffectParam = B(value);
                Changed();
            }
        }
    }

    public int PluckEffect
    {
        get
        {
            return Data.PluckEffect;
        }
        set
        {
            if (B(value) != Data.PluckEffect)
            {
                Data.PluckEffect = B(value);
                Changed();
            }
        }
    }

    public int FlingEffect
    {
        get
        {
            return Data.FlingEffect;
        }
        set
        {
            if (B(value) != Data.FlingEffect)
            {
                Data.FlingEffect = B(value);
                Changed();
            }
        }
    }

    public int FlingPower
    {
        get
        {
            return Data.FlingPower;
        }
        set
        {
            if (B(value) != Data.FlingPower)
            {
                Data.FlingPower = B(value);
                Changed();
            }
        }
    }

    public int NaturalGiftPower
    {
        get
        {
            return Data.NaturalGiftPower;
        }
        set
        {
            if (B(value) != Data.NaturalGiftPower)
            {
                Data.NaturalGiftPower = B(value);
                Changed();
            }
        }
    }

    /// <summary>Natural Gift type (31 = none, outside the type list).</summary>
    public int NaturalGiftType
    {
        get
        {
            return Data.NaturalGiftType;
        }
        set
        {
            if (value >= 0 && value <= 31 && value != Data.NaturalGiftType)
            {
                Data.NaturalGiftType = (byte)value;
                Changed();
            }
        }
    }

    public int Pocket
    {
        get
        {
            return Data.Pocket;
        }
        set
        {
            if (value >= 0 && value <= 15 && value != Data.Pocket)
            {
                Data.Pocket = (byte)value;
                Changed();
            }
        }
    }

    public int BattlePocket
    {
        get
        {
            return Data.BattlePocket;
        }
        set
        {
            byte v = (byte)Math.Clamp(value, 0, 31);
            if (v != Data.BattlePocket)
            {
                Data.BattlePocket = v;
                Changed();
            }
        }
    }

    public int FieldUseFunction
    {
        get
        {
            return Data.FieldUseFunction;
        }
        set
        {
            if (B(value) != Data.FieldUseFunction)
            {
                Data.FieldUseFunction = B(value);
                Changed();
            }
        }
    }

    public int BattleUseCategory
    {
        get
        {
            return Data.BattleUseCategory;
        }
        set
        {
            if (B(value) != Data.BattleUseCategory)
            {
                Data.BattleUseCategory = B(value);
                Changed();
            }
        }
    }

    public bool IsTossPrevented
    {
        get
        {
            return Data.IsTossPrevented;
        }
        set
        {
            if (value != Data.IsTossPrevented)
            {
                Data.IsTossPrevented = value;
                Changed();
            }
        }
    }

    public bool CanRegister
    {
        get
        {
            return Data.CanRegister;
        }
        set
        {
            if (value != Data.CanRegister)
            {
                Data.CanRegister = value;
                Changed();
            }
        }
    }
}
