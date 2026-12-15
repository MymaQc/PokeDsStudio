namespace PokeDsStudio.Core.Items;

/// <summary>
/// Classification of a game's items (key items, TM/HM, mail, held items…), used by
/// the editor and the randomizer to never hand out an unusable or blocking item.
/// </summary>
public sealed class ItemCatalog
{
    public const int MasterBall = 1, PokeBall = 4, CherishBall = 16, Potion = 17;
    private const int FirstTm = 328, LastTm92 = 419, FirstHm = 420;

    private readonly int _generation;
    private readonly IReadOnlyList<string> _names;
    private readonly ItemData?[] _data;

    private ItemCatalog(int generation, IReadOnlyList<string> names, ItemData?[] data)
    {
        _generation = generation;
        _names = names;
        _data = data;
    }

    public static ItemCatalog Load(RomProject project)
    {
        var names = project.ItemNames;
        var data = new ItemData?[names.Count];
        try
        {
            var all = project.LoadItemData();
            foreach (var e in project.GetItemIndex())
                if (e.ItemId >= 0 && e.ItemId < data.Length && e.DataIndex >= 0 && e.DataIndex < all.Count && all[e.DataIndex].IsValid)
                    data[e.ItemId] = all[e.DataIndex];
        }
        catch (Exception)
        {
            // Unreadable item data: only the names are used for classification.
        }
        return new ItemCatalog(project.Game.Generation, names, data);
    }

    public int Count => _names.Count;

    public string Name(int item) => item >= 0 && item < _names.Count ? _names[item] : $"Objet #{item}";

    /// <summary>Real item: name present (not "???"), number within bounds.</summary>
    public bool IsValid(int item)
    {
        if (item <= 0 || item >= _names.Count)
            return false;
        var n = _names[item].Trim();
        return n.Length > 0 && n != "???" && !n.StartsWith("---", StringComparison.Ordinal);
    }

    public bool IsTm(int item) => item is >= FirstTm and <= LastTm92 || _generation == 5 && item is >= 618 and <= 620;

    public bool IsHm(int item) => _generation == 4 ? item is >= FirstHm and <= 427 : item is >= FirstHm and <= 425;

    public bool IsMail(int item) => item is >= 137 and <= 148;

    /// <summary>Key item ("Key Items" pocket): never moved or handed out.</summary>
    public bool IsKeyItem(int item) =>
        item > 0 && item < _data.Length && _data[item] is { } d && d.Pocket == (_generation == 4 ? 7 : 4);

    public int Price(int item) => item > 0 && item < _data.Length && _data[item] is { } d ? d.Price : 0;

    /// <summary>Item with an effect when held (Berries included).</summary>
    public bool HasHoldEffect(int item) => item > 0 && item < _data.Length && _data[item] is { } d && d.HoldEffect != 0;

    /// <summary>Ordinary item that can be moved/handed out (not a key item, HM, mail or event item).</summary>
    public bool IsOrdinary(int item) =>
        IsValid(item) && !IsKeyItem(item) && !IsHm(item) && !IsMail(item) && item != CherishBall
        && (Price(item) > 0 || item == MasterBall || IsTm(item));

    /// <summary>Ordinary items (excluding TMs) for items on the ground.</summary>
    public List<int> FieldPool(bool includeTms) =>
        Enumerable.Range(1, Count - 1).Where(i => IsOrdinary(i) && (includeTms || !IsTm(i))).ToList();

    /// <summary>Sellable items: ordinary, with a price, without Master Ball.</summary>
    public List<int> ShopPool() =>
        Enumerable.Range(1, Count - 1).Where(i => IsOrdinary(i) && i != MasterBall && Price(i) > 0 && !IsTm(i)).ToList();

    /// <summary>Items to give to be held (effect when held).</summary>
    public List<int> HeldPool() =>
        Enumerable.Range(1, Count - 1).Where(i => IsOrdinary(i) && HasHoldEffect(i) && !IsTm(i)).ToList();

    public List<int> Tms() => Enumerable.Range(1, Count - 1).Where(i => IsTm(i) && IsValid(i)).ToList();
}
