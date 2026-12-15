using System.Buffers.Binary;

namespace PokeDsStudio.Core.Pokemon;

public enum StatIndex { Hp, Attack, Defense, Speed, SpAttack, SpDefense }

/// <summary>
/// "Personal" data of a species (or form): base stats, types, Abilities,
/// held items, TM/HM compatibility… Uninterpreted bytes are kept.
/// Sizes: Gen 4 = 0x2C, BW = 0x3C, B2W2 = 0x4C.
/// </summary>
public sealed class PokemonPersonal
{
    public const int SizeGen4 = 0x2C;
    public const int SizeBw = 0x3C;
    public const int SizeB2W2 = 0x4C;

    private readonly byte[] _raw;

    public int Generation { get; }
    public int Index { get; }

    public byte[] BaseStats { get; } = new byte[6];
    public byte Type1 { get; set; }
    public byte Type2 { get; set; }
    public byte CatchRate { get; set; }
    public ushort BaseExp { get; set; }
    /// <summary>EVs given (0 to 3) in the order HP, Atk, Def, Speed, Sp. Atk, Sp. Def.</summary>
    public byte[] EvYield { get; } = new byte[6];
    /// <summary>Held items (the 3rd exists only in Gen 5).</summary>
    public ushort[] HeldItems { get; } = new ushort[3];
    public byte GenderRatio { get; set; }
    public byte EggCycles { get; set; }
    public byte BaseFriendship { get; set; }
    public byte GrowthRate { get; set; }
    public byte EggGroup1 { get; set; }
    public byte EggGroup2 { get; set; }
    /// <summary>Abilities (the 3rd = Hidden Ability, Gen 5 only).</summary>
    public byte[] Abilities { get; } = new byte[3];
    public byte EscapeRate { get; set; }
    public byte Color { get; set; }
    /// <summary>TM then HM compatibility (bit by bit, 128 entries).</summary>
    public bool[] TmCompatibility { get; } = new bool[128];

    // Gen 5 only
    public byte EvolutionStage { get; set; }
    public ushort FormStatsIndex { get; set; }
    public ushort FormSpriteIndex { get; set; }
    public byte FormCount { get; set; }
    public ushort Height { get; set; }
    public ushort Weight { get; set; }

    public int BaseStatTotal => BaseStats.Sum(b => b);

    private PokemonPersonal(int generation, int index, byte[] raw)
    {
        Generation = generation;
        Index = index;
        _raw = raw;
    }

    public static PokemonPersonal Read(int generation, int index, ReadOnlySpan<byte> data)
    {
        var p = new PokemonPersonal(generation, index, data.ToArray());
        if (data.Length < (generation == 4 ? SizeGen4 : SizeBw))
            return p;   // empty/dummy entry: kept as is

        data[..6].CopyTo(p.BaseStats);
        p.Type1 = data[6];
        p.Type2 = data[7];
        p.CatchRate = data[8];

        if (generation == 4)
        {
            p.BaseExp = data[9];
            ReadEvs(p, BinaryPrimitives.ReadUInt16LittleEndian(data[0x0A..]));
            p.HeldItems[0] = BinaryPrimitives.ReadUInt16LittleEndian(data[0x0C..]);
            p.HeldItems[1] = BinaryPrimitives.ReadUInt16LittleEndian(data[0x0E..]);
            p.GenderRatio = data[0x10];
            p.EggCycles = data[0x11];
            p.BaseFriendship = data[0x12];
            p.GrowthRate = data[0x13];
            p.EggGroup1 = data[0x14];
            p.EggGroup2 = data[0x15];
            p.Abilities[0] = data[0x16];
            p.Abilities[1] = data[0x17];
            p.EscapeRate = data[0x18];
            p.Color = data[0x19];
            ReadBits(data.Slice(0x1C, 16), p.TmCompatibility);
        }
        else
        {
            p.EvolutionStage = data[9];
            ReadEvs(p, BinaryPrimitives.ReadUInt16LittleEndian(data[0x0A..]));
            p.HeldItems[0] = BinaryPrimitives.ReadUInt16LittleEndian(data[0x0C..]);
            p.HeldItems[1] = BinaryPrimitives.ReadUInt16LittleEndian(data[0x0E..]);
            p.HeldItems[2] = BinaryPrimitives.ReadUInt16LittleEndian(data[0x10..]);
            p.GenderRatio = data[0x12];
            p.EggCycles = data[0x13];
            p.BaseFriendship = data[0x14];
            p.GrowthRate = data[0x15];
            p.EggGroup1 = data[0x16];
            p.EggGroup2 = data[0x17];
            p.Abilities[0] = data[0x18];
            p.Abilities[1] = data[0x19];
            p.Abilities[2] = data[0x1A];
            p.EscapeRate = data[0x1B];
            p.FormStatsIndex = BinaryPrimitives.ReadUInt16LittleEndian(data[0x1C..]);
            p.FormSpriteIndex = BinaryPrimitives.ReadUInt16LittleEndian(data[0x1E..]);
            p.FormCount = data[0x20];
            p.Color = data[0x21];
            p.BaseExp = BinaryPrimitives.ReadUInt16LittleEndian(data[0x22..]);
            p.Height = BinaryPrimitives.ReadUInt16LittleEndian(data[0x24..]);
            p.Weight = BinaryPrimitives.ReadUInt16LittleEndian(data[0x26..]);
            ReadBits(data.Slice(0x28, 16), p.TmCompatibility);
        }
        return p;
    }

    public byte[] Write()
    {
        var data = (byte[])_raw.Clone();
        if (data.Length < (Generation == 4 ? SizeGen4 : SizeBw))
            return data;

        var s = data.AsSpan();
        BaseStats.CopyTo(s);
        s[6] = Type1;
        s[7] = Type2;
        s[8] = CatchRate;

        if (Generation == 4)
        {
            s[9] = (byte)Math.Min(BaseExp, (ushort)255);
            BinaryPrimitives.WriteUInt16LittleEndian(s[0x0A..], PackEvs());
            BinaryPrimitives.WriteUInt16LittleEndian(s[0x0C..], HeldItems[0]);
            BinaryPrimitives.WriteUInt16LittleEndian(s[0x0E..], HeldItems[1]);
            s[0x10] = GenderRatio;
            s[0x11] = EggCycles;
            s[0x12] = BaseFriendship;
            s[0x13] = GrowthRate;
            s[0x14] = EggGroup1;
            s[0x15] = EggGroup2;
            s[0x16] = Abilities[0];
            s[0x17] = Abilities[1];
            s[0x18] = EscapeRate;
            s[0x19] = Color;
            WriteBits(TmCompatibility, s.Slice(0x1C, 16));
        }
        else
        {
            s[9] = EvolutionStage;
            BinaryPrimitives.WriteUInt16LittleEndian(s[0x0A..], PackEvs());
            BinaryPrimitives.WriteUInt16LittleEndian(s[0x0C..], HeldItems[0]);
            BinaryPrimitives.WriteUInt16LittleEndian(s[0x0E..], HeldItems[1]);
            BinaryPrimitives.WriteUInt16LittleEndian(s[0x10..], HeldItems[2]);
            s[0x12] = GenderRatio;
            s[0x13] = EggCycles;
            s[0x14] = BaseFriendship;
            s[0x15] = GrowthRate;
            s[0x16] = EggGroup1;
            s[0x17] = EggGroup2;
            s[0x18] = Abilities[0];
            s[0x19] = Abilities[1];
            s[0x1A] = Abilities[2];
            s[0x1B] = EscapeRate;
            BinaryPrimitives.WriteUInt16LittleEndian(s[0x1C..], FormStatsIndex);
            BinaryPrimitives.WriteUInt16LittleEndian(s[0x1E..], FormSpriteIndex);
            s[0x20] = FormCount;
            s[0x21] = Color;
            BinaryPrimitives.WriteUInt16LittleEndian(s[0x22..], BaseExp);
            BinaryPrimitives.WriteUInt16LittleEndian(s[0x24..], Height);
            BinaryPrimitives.WriteUInt16LittleEndian(s[0x26..], Weight);
            WriteBits(TmCompatibility, s.Slice(0x28, 16));
        }
        return data;
    }

    private static void ReadEvs(PokemonPersonal p, ushort packed)
    {
        for (int i = 0; i < 6; i++)
            p.EvYield[i] = (byte)((packed >> (i * 2)) & 3);
    }

    private ushort PackEvs()
    {
        int packed = BinaryPrimitives.ReadUInt16LittleEndian(_raw.AsSpan(0x0A)) & ~0x0FFF;
        for (int i = 0; i < 6; i++)
            packed |= (EvYield[i] & 3) << (i * 2);
        return (ushort)packed;
    }

    private static void ReadBits(ReadOnlySpan<byte> src, bool[] dst)
    {
        for (int i = 0; i < dst.Length && i / 8 < src.Length; i++)
            dst[i] = (src[i / 8] & (1 << (i % 8))) != 0;
    }

    private static void WriteBits(bool[] src, Span<byte> dst)
    {
        dst.Clear();
        for (int i = 0; i < src.Length && i / 8 < dst.Length; i++)
            if (src[i])
                dst[i / 8] |= (byte)(1 << (i % 8));
    }
}
