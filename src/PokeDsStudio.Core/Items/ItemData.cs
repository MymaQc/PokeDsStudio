using System.Buffers.Binary;

namespace PokeDsStudio.Core.Items;

/// <summary>
/// Data of an item. Gen 4: 34 bytes, Gen 5: 36 bytes. Common start:
/// [u16 price][held effect][parameter][Pluck effect][Fling effect][Fling power][Natural Gift power]
/// [u16: Natural Gift type (5 bits) | not tossable (1) | registrable on Y (1) | pocket (4) | battle pocket (5)]
/// [use function][battle category]… The rest (healing parameters, etc.) is kept raw.
/// In Gen 5 the price is stored divided by 10.
/// </summary>
public sealed class ItemData
{
    /// <summary>Size in bytes of an item data entry in Gen 4.</summary>
    public const int SizeGen4 = 34;

    /// <summary>Size in bytes of an item data entry in Gen 5.</summary>
    public const int SizeGen5 = 36;

    private readonly byte[] _raw;

    /// <summary>Game generation of the data, 4 or 5.</summary>
    public int Generation { get; }

    /// <summary>Index of the entry in the data archive (≠ item number in Gen 4).</summary>
    public int DataIndex { get; }

    /// <summary>Real price in Pokédollars (multiple of 10 in Gen 5).</summary>
    public int Price { get; set; }

    /// <summary>Held-item effect number.</summary>
    public byte HoldEffect { get; set; }

    /// <summary>Parameter of the held-item effect.</summary>
    public byte HoldEffectParam { get; set; }

    /// <summary>Effect number when the item is eaten through Pluck.</summary>
    public byte PluckEffect { get; set; }

    /// <summary>Effect number when the item is thrown with Fling.</summary>
    public byte FlingEffect { get; set; }

    /// <summary>Power of Fling with this item.</summary>
    public byte FlingPower { get; set; }

    /// <summary>Power of Natural Gift with this Berry.</summary>
    public byte NaturalGiftPower { get; set; }

    /// <summary>Natural Gift type (31 = none).</summary>
    public byte NaturalGiftType { get; set; }

    /// <summary>True if the item cannot be tossed.</summary>
    public bool IsTossPrevented { get; set; }

    /// <summary>True if the item can be registered to the Y button.</summary>
    public bool CanRegister { get; set; }

    /// <summary>Bag pocket number of the item.</summary>
    public byte Pocket { get; set; }

    /// <summary>Battle bag pocket number of the item.</summary>
    public byte BattlePocket { get; set; }

    /// <summary>Number of the function used when the item is used in the field.</summary>
    public byte FieldUseFunction { get; set; }

    /// <summary>Category of the item's use in battle.</summary>
    public byte BattleUseCategory { get; set; }

    private ItemData(int generation, int dataIndex, byte[] raw)
    {
        Generation = generation;
        DataIndex = dataIndex;
        _raw = raw;
    }

    /// <summary>True if the raw data is long enough to be read.</summary>
    public bool IsValid
    {
        get
        {
            return _raw.Length >= 12;
        }
    }

    /// <summary>Parses the data of one item for the given generation, returning it unparsed if too short.</summary>
    public static ItemData Read(int generation, int dataIndex, ReadOnlySpan<byte> d)
    {
        var item = new ItemData(generation, dataIndex, d.ToArray());
        if (!item.IsValid)
        {
            return item;
        }

        int price = BinaryPrimitives.ReadUInt16LittleEndian(d);
        item.Price = generation == 5 ? price * 10 : price;
        item.HoldEffect = d[2];
        item.HoldEffectParam = d[3];
        item.PluckEffect = d[4];
        item.FlingEffect = d[5];
        item.FlingPower = d[6];
        item.NaturalGiftPower = d[7];
        ushort bits = BinaryPrimitives.ReadUInt16LittleEndian(d[8..]);
        item.NaturalGiftType = (byte)(bits & 0x1F);
        item.IsTossPrevented = (bits & 0x20) != 0;
        item.CanRegister = (bits & 0x40) != 0;
        item.Pocket = (byte)((bits >> 7) & 0xF);
        item.BattlePocket = (byte)(bits >> 11);
        item.FieldUseFunction = d[10];
        item.BattleUseCategory = d[11];
        return item;
    }

    /// <summary>Returns the item's data bytes, starting from the original and rewriting the edited fields.</summary>
    public byte[] Write()
    {
        byte[] d = (byte[])_raw.Clone();
        if (!IsValid)
        {
            return d;
        }

        Span<byte> s = d.AsSpan();
        int price = Generation == 5 ? Price / 10 : Price;
        BinaryPrimitives.WriteUInt16LittleEndian(s, (ushort)Math.Clamp(price, 0, ushort.MaxValue));
        s[2] = HoldEffect;
        s[3] = HoldEffectParam;
        s[4] = PluckEffect;
        s[5] = FlingEffect;
        s[6] = FlingPower;
        s[7] = NaturalGiftPower;
        int bits = (NaturalGiftType & 0x1F)
            | (IsTossPrevented ? 0x20 : 0)
            | (CanRegister ? 0x40 : 0)
            | (Pocket & 0xF) << 7
            | (BattlePocket & 0x1F) << 11;
        BinaryPrimitives.WriteUInt16LittleEndian(s[8..], (ushort)bits);
        s[10] = FieldUseFunction;
        s[11] = BattleUseCategory;
        return d;
    }

    /// <summary>Bag pocket names according to the generation.</summary>
    public static string[] PocketNames(int generation)
    {
        return generation == 4
            ? ["Objets", "Soins", "Poké Balls", "CT & CS", "Baies", "Lettres", "Objets de combat", "Objets rares"]
            : ["Objets", "Soins", "CT & CS", "Baies", "Objets rares"];
    }
}

/// <summary>
/// Gen 4: mapping item number → (data index, icon, palette, Gen 3 number),
/// 8-byte-per-item table in the ARM9. In Gen 5, data is indexed directly.
/// </summary>
public sealed record ItemIndexEntry(int ItemId, int DataIndex, int IconIndex, int PaletteIndex, int Gen3Id);
