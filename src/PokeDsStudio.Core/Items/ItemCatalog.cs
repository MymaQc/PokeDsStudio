namespace PokeDsStudio.Core.Items;

/// <summary>
/// Classification of a game's items (key items, TM/HM, mail, held items…), used by
/// the editor and the randomizer to never hand out an unusable or blocking item.
/// </summary>
public sealed class ItemCatalog
{
    /// <summary>Item number of the Master Ball.</summary>
    public const int MasterBall = 1;

    /// <summary>Item number of the Poké Ball.</summary>
    public const int PokeBall = 4;

    /// <summary>Item number of the Cherish Ball.</summary>
    public const int CherishBall = 16;

    /// <summary>Item number of the Potion.</summary>
    public const int Potion = 17;
    private const int FirstTm = 328;
    private const int LastTm92 = 419;
    private const int FirstHm = 420;

    private readonly int _generation;
    private readonly IReadOnlyList<string> _names;
    private readonly ItemData?[] _data;

    private ItemCatalog(int generation, IReadOnlyList<string> names, ItemData?[] data)
    {
        _generation = generation;
        _names = names;
        _data = data;
    }

    /// <summary>Builds the item catalog of a ROM project from its item names and item data.</summary>
    public static ItemCatalog Load(RomProject project)
    {
        IReadOnlyList<string> names = project.ItemNames;
        var data = new ItemData?[names.Count];
        try
        {
            List<ItemData> all = project.LoadItemData();
            foreach (ItemIndexEntry e in project.GetItemIndex())
            {
                if (e.ItemId >= 0 && e.ItemId < data.Length && e.DataIndex >= 0 && e.DataIndex < all.Count && all[e.DataIndex].IsValid)
                {
                    data[e.ItemId] = all[e.DataIndex];
                }
            }
        }
        catch (Exception)
        {
            // Unreadable item data: only the names are used for classification.
        }

        return new ItemCatalog(project.Game.Generation, names, data);
    }

    /// <summary>Number of items, including item 0.</summary>
    public int Count
    {
        get
        {
            return _names.Count;
        }
    }

    /// <summary>Returns the name of an item, or a placeholder text if the number is out of range.</summary>
    public string Name(int item)
    {
        return item >= 0 && item < _names.Count ? _names[item] : $"Objet #{item}";
    }

    /// <summary>Real item: name present (not "???"), number within bounds.</summary>
    public bool IsValid(int item)
    {
        if (item <= 0 || item >= _names.Count)
        {
            return false;
        }

        string n = _names[item].Trim();
        return n.Length > 0 && n != "???" && !n.StartsWith("---", StringComparison.Ordinal);
    }

    /// <summary>True if the item is a TM.</summary>
    public bool IsTm(int item)
    {
        return item is >= FirstTm and <= LastTm92 || _generation == 5 && item is >= 618 and <= 620;
    }

    /// <summary>True if the item is an HM.</summary>
    public bool IsHm(int item)
    {
        return _generation == 4 ? item is >= FirstHm and <= 427 : item is >= FirstHm and <= 425;
    }

    /// <summary>True if the item is a mail.</summary>
    public bool IsMail(int item)
    {
        return item is >= 137 and <= 148;
    }

    /// <summary>Key item ("Key Items" pocket): never moved or handed out.</summary>
    public bool IsKeyItem(int item)
    {
        return item > 0 && item < _data.Length && _data[item] is { } d && d.Pocket == (_generation == 4 ? 7 : 4);
    }

    /// <summary>Returns the price of an item in Pokémon dollars, or 0 if unknown.</summary>
    public int Price(int item)
    {
        return item > 0 && item < _data.Length && _data[item] is { } d ? d.Price : 0;
    }

    /// <summary>Item with an effect when held (Berries included).</summary>
    public bool HasHoldEffect(int item)
    {
        return item > 0 && item < _data.Length && _data[item] is { } d && d.HoldEffect != 0;
    }

    /// <summary>Ordinary item that can be moved/handed out (not a key item, HM, mail or event item).</summary>
    public bool IsOrdinary(int item)
    {
        return IsValid(item) && !IsKeyItem(item) && !IsHm(item) && !IsMail(item) && item != CherishBall
            && (Price(item) > 0 || item == MasterBall || IsTm(item));
    }

    /// <summary>Ordinary items (excluding TMs) for items on the ground.</summary>
    public List<int> FieldPool(bool includeTms)
    {
        return Enumerable.Range(1, Count - 1).Where(i => IsOrdinary(i) && (includeTms || !IsTm(i))).ToList();
    }

    /// <summary>Sellable items: ordinary, with a price, without Master Ball.</summary>
    public List<int> ShopPool()
    {
        return Enumerable.Range(1, Count - 1).Where(i => IsOrdinary(i) && i != MasterBall && Price(i) > 0 && !IsTm(i)).ToList();
    }

    /// <summary>Items to give to be held (effect when held).</summary>
    public List<int> HeldPool()
    {
        return Enumerable.Range(1, Count - 1).Where(i => IsOrdinary(i) && HasHoldEffect(i) && !IsTm(i)).ToList();
    }

    /// <summary>Returns the item numbers of all valid TMs.</summary>
    public List<int> Tms()
    {
        return Enumerable.Range(1, Count - 1).Where(i => IsTm(i) && IsValid(i)).ToList();
    }
}
