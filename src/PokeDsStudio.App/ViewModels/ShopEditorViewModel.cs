using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Items;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Shop editor: Gen 4 (common shop + specialized ones) and Black/White.</summary>
public partial class ShopEditorViewModel : ObservableObject
{
    private readonly RomProject _project;
    private readonly ShopSet? _shops;
    private readonly Dictionary<int, Bitmap?> _icons = [];
    private bool _isModified;

    [ObservableProperty] private ShopViewModel? _selected;

    public ObservableCollection<ShopViewModel> Shops { get; } = [];
    public IReadOnlyList<string> ItemNames { get; }
    public bool HasIcons { get; }

    public bool IsSupported
    {
        get
        {
            return _shops is not null;
        }
    }

    public string? Message { get; }
    internal ItemCatalog Catalog { get; }

    public ShopEditorViewModel(RomProject project)
    {
        _project = project;
        ItemNames = project.ItemNames.ToList();
        Catalog = ItemCatalog.Load(project);
        HasIcons = project.Game.Generation == 4 && project.Has(Core.Games.GameFile.ItemIcons);
        Message = ShopSet.UnsupportedReason(project);
        if (Message is null)
        {
            try
            {
                _shops = project.LoadShops();
            }
            catch (Exception ex)
            {
                Message = $"Lecture des boutiques impossible : {ex.Message}";
            }

            if (_shops is null)
            {
                Message ??= "Boutiques introuvables dans cette ROM.";
            }
        }

        if (_shops is not null)
        {
            foreach (Shop shop in _shops.Shops)
            {
                Shops.Add(new ShopViewModel(this, shop));
            }

            Message = project.Game.Family switch
            {
                Core.Games.GameFamily.BlackWhite =>
                    "En Noir/Blanc, la taille de chaque boutique est fixée par le jeu : on remplace les objets, sans en ajouter ni en retirer.",
                Core.Games.GameFamily.Black2White2 =>
                    "En Noir 2/Blanc 2, chaque boutique peut contenir de 1 à 19 objets (la plus grande boutique d'origine en compte 19).",
                _ => "Les listes sont modifiées sur place : une boutique peut être raccourcie, pas allongée au-delà de sa taille d'origine.",
            };
        }

        Selected = Shops.FirstOrDefault();
    }

    public bool IsModified
    {
        get
        {
            return _isModified;
        }
    }

    internal void NotifyModified()
    {
        _isModified = true;
        OnPropertyChanged(nameof(IsModified));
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
        if (_shops is null || !_isModified)
        {
            return;
        }

        _project.SaveShops(_shops);
        _isModified = false;
        OnPropertyChanged(nameof(IsModified));
    }
}

public partial class ShopViewModel : ObservableObject
{
    public ShopEditorViewModel Owner { get; }
    public Shop Data { get; }
    public ObservableCollection<ShopEntryViewModel> Entries { get; } = [];

    public ShopViewModel(ShopEditorViewModel owner, Shop data)
    {
        Owner = owner;
        Data = data;
        foreach (ShopEntry e in data.Entries)
        {
            Entries.Add(new ShopEntryViewModel(this, e));
        }
    }

    public string Name
    {
        get
        {
            return Data.Name;
        }
    }

    public bool HasBadges
    {
        get
        {
            return Data.HasBadges;
        }
    }

    public string SizeInfo
    {
        get
        {
            return Data.MinCount == Data.MaxCount
                ? $"{Entries.Count} objets (taille fixe)"
                : $"{Entries.Count} / {Data.MaxCount} objets";
        }
    }

    public bool CanAdd
    {
        get
        {
            return Entries.Count < Data.MaxCount;
        }
    }

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void Add()
    {
        var entry = new ShopEntry { Item = ItemCatalog.PokeBall, Badges = Data.HasBadges ? 0 : null };
        Data.Entries.Add(entry);
        Entries.Add(new ShopEntryViewModel(this, entry));
        Changed();
    }

    internal bool CanRemove
    {
        get
        {
            return Entries.Count > Data.MinCount;
        }
    }

    internal void Remove(ShopEntryViewModel entry)
    {
        if (!CanRemove)
        {
            return;
        }

        Data.Entries.Remove(entry.Data);
        Entries.Remove(entry);
        Changed();
    }

    internal void Changed()
    {
        OnPropertyChanged(nameof(SizeInfo));
        OnPropertyChanged(nameof(CanAdd));
        AddCommand.NotifyCanExecuteChanged();
        foreach (ShopEntryViewModel e in Entries)
        {
            e.RefreshRemove();
        }

        Owner.NotifyModified();
    }
}

public partial class ShopEntryViewModel : ObservableObject
{
    public ShopViewModel Shop { get; }
    public ShopEntry Data { get; }

    public ShopEntryViewModel(ShopViewModel shop, ShopEntry data)
    {
        Shop = shop;
        Data = data;
    }

    public IReadOnlyList<string> ItemNames
    {
        get
        {
            return Shop.Owner.ItemNames;
        }
    }

    public bool HasBadges
    {
        get
        {
            return Shop.HasBadges;
        }
    }

    public bool HasIcons
    {
        get
        {
            return Shop.Owner.HasIcons;
        }
    }

    public Bitmap? Icon
    {
        get
        {
            return Shop.Owner.LoadIcon(Data.Item);
        }
    }

    public string Price
    {
        get
        {
            return Shop.Owner.Catalog.Price(Data.Item) is var p and > 0 ? $"{p} ₽" : "—";
        }
    }

    public string? Warning
    {
        get
        {
            return Shop.Owner.Catalog.IsKeyItem(Data.Item) ? "Objet rare"
                : Data.Item == ItemCatalog.MasterBall ? "Master Ball illimitées"
                : !Shop.Owner.Catalog.IsValid(Data.Item) ? "Objet inutilisable"
                : Shop.Owner.Catalog.Price(Data.Item) == 0 ? "Prix nul"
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

    public bool CanRemove
    {
        get
        {
            return Shop.CanRemove;
        }
    }

    public int Item
    {
        get
        {
            return Data.Item;
        }
        set
        {
            if (value <= 0 || value >= ItemNames.Count || value == Data.Item)
            {
                return;
            }

            Data.Item = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Icon));
            OnPropertyChanged(nameof(Price));
            OnPropertyChanged(nameof(Warning));
            OnPropertyChanged(nameof(HasWarning));
            Shop.Owner.NotifyModified();
        }
    }

    public int Badges
    {
        get
        {
            return Data.Badges ?? 0;
        }
        set
        {
            int v = Math.Clamp(value, 0, 8);
            if (Data.Badges is null || v == Data.Badges)
            {
                return;
            }

            Data.Badges = v;
            OnPropertyChanged();
            Shop.Owner.NotifyModified();
        }
    }

    [RelayCommand]
    private void Remove()
    {
        Shop.Remove(this);
    }

    internal void RefreshRemove()
    {
        OnPropertyChanged(nameof(CanRemove));
    }
}
