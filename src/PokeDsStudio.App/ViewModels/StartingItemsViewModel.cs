using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Items;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Editable starting item list (Tweaks tab and randomizer).</summary>
public partial class StartingItemsViewModel : ObservableObject
{
    private const int RareCandy = 50;

    public StartingItemsViewModel(RomProject project, bool isSupported)
    {
        IsSupported = isSupported;
        ItemNames = isSupported ? [.. project.ItemNames] : [];
        Entries.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsEmpty));
            AddCommand.NotifyCanExecuteChanged();
        };
    }

    public bool IsSupported { get; }
    public IReadOnlyList<string> ItemNames { get; }
    public ObservableCollection<StartingItemEntry> Entries { get; } = [];

    public bool IsEmpty
    {
        get
        {
            return Entries.Count == 0;
        }
    }

    public static decimal MaxQuantity
    {
        get
        {
            return StartingItems.MaxQuantity;
        }
    }

    /// <summary>Items actually given: rows with no item chosen are ignored.</summary>
    public List<StartingItem> Items
    {
        get
        {
            return [.. Entries.Where(e => e.Item > 0).Select(e => new StartingItem(e.Item, Math.Clamp(e.Quantity, 1, StartingItems.MaxQuantity)))];
        }
    }

    public void Load(IEnumerable<StartingItem> items)
    {
        Entries.Clear();
        foreach (StartingItem i in items.Take(StartingItems.MaxEntries))
        {
            Entries.Add(new StartingItemEntry(this, i.Item, i.Quantity));
        }
    }

    private bool CanAdd()
    {
        return Entries.Count < StartingItems.MaxEntries;
    }

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void Add()
    {
        Entries.Add(Entries.Count == 0 ? new StartingItemEntry(this, RareCandy, 99) : new StartingItemEntry(this, 4, 10));
    }
}

/// <summary>A starting item: item number and quantity.</summary>
public partial class StartingItemEntry(StartingItemsViewModel owner, int item, int quantity) : ObservableObject
{
    public IReadOnlyList<string> ItemNames
    {
        get
        {
            return owner.ItemNames;
        }
    }

    [ObservableProperty] private int _item = item;
    [ObservableProperty] private int _quantity = quantity;

    [RelayCommand]
    private void Remove()
    {
        owner.Entries.Remove(this);
    }
}
