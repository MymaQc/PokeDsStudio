using System.Buffers.Binary;

namespace PokeDsStudio.Core.Moves;

/// <summary>Category of a move.</summary>
public enum MoveCategory
{
    /// <summary>Physical move, using Attack and Defense.</summary>
    Physical,
    /// <summary>Special move, using Special Attack and Special Defense.</summary>
    Special,
    /// <summary>Status move that deals no damage.</summary>
    Status,
}

/// <summary>
/// Data for a move. Gen 4: 16 bytes — [u16 effect][category][power][type][accuracy][PP]
/// [effect chance][u16 target][s8 priority][flags][contest effect][contest type][2 padding bytes].
/// Gen 5: 36 bytes — [type][quality][category][power][accuracy][PP][s8 priority][min|max hits]
/// [u16 inflicted status][chance][?][min turns][max turns][critical][flinch][u16 effect][s8 recoil/drain]
/// [heal][target][3 stats][3 s8 stages][3 chances][2 bytes][u32 flags].
/// Bytes that are not interpreted are preserved.
/// </summary>
public sealed class MoveData
{
    /// <summary>Size in bytes of a move entry in Gen 4.</summary>
    public const int SizeGen4 = 16;

    /// <summary>Size in bytes of a move entry in Gen 5.</summary>
    public const int SizeGen5 = 36;

    private readonly byte[] _raw;

    /// <summary>Game generation of the data, 4 or 5.</summary>
    public int Generation { get; }

    /// <summary>Move number, which is its index in the move archive.</summary>
    public int Index { get; }

    /// <summary>Type index of the move.</summary>
    public byte Type { get; set; }

    /// <summary>Whether the move is physical, special or status.</summary>
    public MoveCategory Category { get; set; }

    /// <summary>Base power, 0 for moves without fixed power.</summary>
    public byte Power { get; set; }

    /// <summary>Accuracy in % (Gen 5: 101 = never misses; Gen 4: 0 = never misses).</summary>
    public byte Accuracy { get; set; }

    /// <summary>Base Power Points of the move.</summary>
    public byte PP { get; set; }

    /// <summary>Priority bracket of the move: higher values act first, 0 is the normal order.</summary>
    public sbyte Priority { get; set; }

    /// <summary>Chance (in %) of the secondary effect.</summary>
    public byte EffectChance { get; set; }

    /// <summary>Battle effect ID (script sequence).</summary>
    public ushort Effect { get; set; }

    /// <summary>Target (Gen 4: 16-bit mask; Gen 5: value 0-13).</summary>
    public ushort Target { get; set; }

    /// <summary>Flags (Gen 4: 8 bits; Gen 5: 32 bits), see <see cref="MoveFlags"/>.</summary>
    public uint Flags { get; set; }

    // Gen 4 only
    /// <summary>Contest effect number.</summary>
    public byte ContestEffect { get; set; }

    /// <summary>Contest type number.</summary>
    public byte ContestType { get; set; }

    // Gen 5 only
    /// <summary>Move quality number (Gen 5 only).</summary>
    public byte Quality { get; set; }

    /// <summary>Minimum number of hits for multi-hit moves.</summary>
    public byte MinHits { get; set; }

    /// <summary>Maximum number of hits for multi-hit moves.</summary>
    public byte MaxHits { get; set; }

    /// <summary>Number of the status condition the move inflicts.</summary>
    public ushort InflictedStatus { get; set; }

    /// <summary>Minimum number of turns the effect lasts.</summary>
    public byte MinTurns { get; set; }

    /// <summary>Maximum number of turns the effect lasts.</summary>
    public byte MaxTurns { get; set; }

    /// <summary>Critical hit stage bonus of the move.</summary>
    public byte CritStage { get; set; }

    /// <summary>Chance in percent that the move makes the target flinch.</summary>
    public byte FlinchChance { get; set; }

    /// <summary>Recoil (negative) or drain (positive), in %.</summary>
    public sbyte Recoil { get; set; }

    /// <summary>Healing amount of the move, as stored in the data.</summary>
    public byte Heal { get; set; }

    /// <summary>Stats changed by the move, up to three.</summary>
    public byte[] StatChangeStats { get; } = new byte[3];

    /// <summary>Stage changes applied to each of the three stats, signed.</summary>
    public sbyte[] StatChangeStages { get; } = new sbyte[3];

    /// <summary>Chance in percent of each of the three stat changes.</summary>
    public byte[] StatChangeChances { get; } = new byte[3];

    private MoveData(int generation, int index, byte[] raw)
    {
        Generation = generation;
        Index = index;
        _raw = raw;
    }

    /// <summary>True if the raw data is long enough for the generation.</summary>
    public bool IsValid
    {
        get
        {
            return _raw.Length >= (Generation == 4 ? SizeGen4 : SizeGen5);
        }
    }

    /// <summary>Parses the data of one move for the given generation, returning it unparsed if too short.</summary>
    public static MoveData Read(int generation, int index, ReadOnlySpan<byte> d)
    {
        var m = new MoveData(generation, index, d.ToArray());
        if (!m.IsValid)
        {
            return m;
        }

        if (generation == 4)
        {
            m.Effect = BinaryPrimitives.ReadUInt16LittleEndian(d);
            m.Category = d[2] switch { 0 => MoveCategory.Physical, 1 => MoveCategory.Special, _ => MoveCategory.Status };
            m.Power = d[3];
            m.Type = d[4];
            m.Accuracy = d[5];
            m.PP = d[6];
            m.EffectChance = d[7];
            m.Target = BinaryPrimitives.ReadUInt16LittleEndian(d[8..]);
            m.Priority = (sbyte)d[10];
            m.Flags = d[11];
            m.ContestEffect = d[12];
            m.ContestType = d[13];
        }
        else
        {
            m.Type = d[0];
            m.Quality = d[1];
            m.Category = d[2] switch { 1 => MoveCategory.Physical, 2 => MoveCategory.Special, _ => MoveCategory.Status };
            m.Power = d[3];
            m.Accuracy = d[4];
            m.PP = d[5];
            m.Priority = (sbyte)d[6];
            m.MinHits = (byte)(d[7] & 0xF);
            m.MaxHits = (byte)(d[7] >> 4);
            m.InflictedStatus = BinaryPrimitives.ReadUInt16LittleEndian(d[8..]);
            m.EffectChance = d[10];
            m.MinTurns = d[12];
            m.MaxTurns = d[13];
            m.CritStage = d[14];
            m.FlinchChance = d[15];
            m.Effect = BinaryPrimitives.ReadUInt16LittleEndian(d[16..]);
            m.Recoil = (sbyte)d[18];
            m.Heal = d[19];
            m.Target = d[20];
            for (int i = 0; i < 3; i++)
            {
                m.StatChangeStats[i] = d[21 + i];
                m.StatChangeStages[i] = (sbyte)d[24 + i];
                m.StatChangeChances[i] = d[27 + i];
            }

            m.Flags = BinaryPrimitives.ReadUInt32LittleEndian(d[32..]);
        }

        return m;
    }

    /// <summary>Returns the move's data bytes, starting from the original and rewriting the edited fields.</summary>
    public byte[] Write()
    {
        byte[] d = (byte[])_raw.Clone();
        if (!IsValid)
        {
            return d;
        }

        Span<byte> s = d.AsSpan();

        if (Generation == 4)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(s, Effect);
            s[2] = Category switch { MoveCategory.Physical => 0, MoveCategory.Special => 1, _ => 2 };
            s[3] = Power;
            s[4] = Type;
            s[5] = Accuracy;
            s[6] = PP;
            s[7] = EffectChance;
            BinaryPrimitives.WriteUInt16LittleEndian(s[8..], Target);
            s[10] = (byte)Priority;
            s[11] = (byte)Flags;
            s[12] = ContestEffect;
            s[13] = ContestType;
        }
        else
        {
            s[0] = Type;
            s[1] = Quality;
            s[2] = Category switch { MoveCategory.Physical => 1, MoveCategory.Special => 2, _ => 0 };
            s[3] = Power;
            s[4] = Accuracy;
            s[5] = PP;
            s[6] = (byte)Priority;
            s[7] = (byte)((MinHits & 0xF) | (MaxHits & 0xF) << 4);
            BinaryPrimitives.WriteUInt16LittleEndian(s[8..], InflictedStatus);
            s[10] = EffectChance;
            s[12] = MinTurns;
            s[13] = MaxTurns;
            s[14] = CritStage;
            s[15] = FlinchChance;
            BinaryPrimitives.WriteUInt16LittleEndian(s[16..], Effect);
            s[18] = (byte)Recoil;
            s[19] = Heal;
            s[20] = (byte)Target;
            for (int i = 0; i < 3; i++)
            {
                s[21 + i] = StatChangeStats[i];
                s[24 + i] = (byte)StatChangeStages[i];
                s[27 + i] = StatChangeChances[i];
            }

            BinaryPrimitives.WriteUInt32LittleEndian(s[32..], Flags);
        }

        return d;
    }
}

/// <summary>Move flag names, per bit, depending on the generation.</summary>
public static class MoveFlags
{
    /// <summary>French names of the Gen 4 move flags, one per bit.</summary>
    public static readonly string[] Gen4 =
    [
        "Contact", "Bloquée par Abri", "Renvoyée par Reflet Magik", "Volable par Saisie",
        "Copiable par Mimique", "Active Roche Royale", "Garde la barre de PV (animation)", "Cache l'ombre (animation)",
    ];

    /// <summary>French names of the Gen 5 move flags, one per bit.</summary>
    public static readonly string[] Gen5 =
    [
        "Contact", "Chargement (2 tours)", "Recharge après usage", "Bloquée par Abri",
        "Renvoyée par Reflet Magik", "Volable par Saisie", "Copiable par Mimique", "Coup de poing (Poing de Fer)",
        "Sonore", "Inutilisable sous Gravité", "Dégèle le lanceur", "Touche une cible éloignée (triple)",
        "Soin", "Ignore le Clone",
    ];

    /// <summary>Returns the flag names for a generation.</summary>
    public static string[] For(int generation)
    {
        return generation == 4 ? Gen4 : Gen5;
    }

    /// <summary>Bit mask of the contact flag in Gen 4.</summary>
    public const uint Gen4Contact = 0x01;

    /// <summary>Bit mask of the contact flag in Gen 5.</summary>
    public const uint Gen5Contact = 0x01;
}
