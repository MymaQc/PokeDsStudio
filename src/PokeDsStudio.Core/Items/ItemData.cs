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
    public const int SizeGen4 = 34;
    public const int SizeGen5 = 36;

    private readonly byte[] _raw;

    public int Generation { get; }
    /// <summary>Index of the entry in the data archive (≠ item number in Gen 4).</summary>
    public int DataIndex { get; }

    /// <summary>Real price in Pokédollars (multiple of 10 in Gen 5).</summary>
    public int Price { get; set; }
    public byte HoldEffect { get; set; }
    public byte HoldEffectParam { get; set; }
    public byte PluckEffect { get; set; }
    public byte FlingEffect { get; set; }
    public byte FlingPower { get; set; }
    public byte NaturalGiftPower { get; set; }
    /// <summary>Natural Gift type (31 = none).</summary>
    public byte NaturalGiftType { get; set; }
    public bool PreventToss { get; set; }
    public bool CanRegister { get; set; }
    public byte Pocket { get; set; }
    public byte BattlePocket { get; set; }
    public byte FieldUseFunction { get; set; }
    public byte BattleUseCategory { get; set; }

    private ItemData(int generation, int dataIndex, byte[] raw)
    {
        Generation = generation;
        DataIndex = dataIndex;
        _raw = raw;
    }

    public bool IsValid => _raw.Length >= 12;

    public static ItemData Read(int generation, int dataIndex, ReadOnlySpan<byte> d)
    {
        var item = new ItemData(generation, dataIndex, d.ToArray());
        if (!item.IsValid)
            return item;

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
        item.PreventToss = (bits & 0x20) != 0;
        item.CanRegister = (bits & 0x40) != 0;
        item.Pocket = (byte)((bits >> 7) & 0xF);
        item.BattlePocket = (byte)(bits >> 11);
        item.FieldUseFunction = d[10];
        item.BattleUseCategory = d[11];
        return item;
    }

    public byte[] Write()
    {
        var d = (byte[])_raw.Clone();
        if (!IsValid)
            return d;
        var s = d.AsSpan();
        int price = Generation == 5 ? Price / 10 : Price;
        BinaryPrimitives.WriteUInt16LittleEndian(s, (ushort)Math.Clamp(price, 0, ushort.MaxValue));
        s[2] = HoldEffect;
        s[3] = HoldEffectParam;
        s[4] = PluckEffect;
        s[5] = FlingEffect;
        s[6] = FlingPower;
        s[7] = NaturalGiftPower;
        int bits = (NaturalGiftType & 0x1F)
                   | (PreventToss ? 0x20 : 0)
                   | (CanRegister ? 0x40 : 0)
                   | (Pocket & 0xF) << 7
                   | (BattlePocket & 0x1F) << 11;
        BinaryPrimitives.WriteUInt16LittleEndian(s[8..], (ushort)bits);
        s[10] = FieldUseFunction;
        s[11] = BattleUseCategory;
        return d;
    }

    /// <summary>Bag pocket names according to the generation.</summary>
    public static string[] PocketNames(int generation) => generation == 4
        ? ["Objets", "Soins", "Poké Balls", "CT & CS", "Baies", "Lettres", "Objets de combat", "Objets rares"]
        : ["Objets", "Soins", "CT & CS", "Baies", "Objets rares"];
}

/// <summary>
/// Gen 4: mapping item number → (data index, icon, palette, Gen 3 number),
/// 8-byte-per-item table in the ARM9. In Gen 5, data is indexed directly.
/// </summary>
public sealed record ItemIndexEntry(int ItemId, int DataIndex, int IconIndex, int PaletteIndex, int Gen3Id);
