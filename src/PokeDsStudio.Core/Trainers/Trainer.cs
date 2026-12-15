using System.Buffers.Binary;
using PokeDsStudio.Core.Games;

namespace PokeDsStudio.Core.Trainers;

/// <summary>Battle format of a trainer.</summary>
public enum BattleType
{
    /// <summary>Single battle.</summary>
    Single = 0,
    /// <summary>Double battle.</summary>
    Double = 1,
    /// <summary>Triple battle.</summary>
    Triple = 2,
    /// <summary>Rotation battle.</summary>
    Rotation = 3,
}

/// <summary>A Pokémon on a trainer's team.</summary>
public sealed class TrainerPokemon
{
    /// <summary>"Difficulty" (0-255): determines the Pokémon's IVs (IV = Difficulty × 31 / 255).</summary>
    public byte Difficulty { get; set; }

    /// <summary>Gender/Ability flags (Gen 4 HGSS/Pt and Gen 5), kept as they are.</summary>
    public byte GenderAbility { get; set; }

    /// <summary>Level of the Pokémon, 5 by default.</summary>
    public int Level { get; set; } = 5;

    /// <summary>Species number of the Pokémon.</summary>
    public int Species { get; set; }

    /// <summary>Form number of the Pokémon.</summary>
    public int Form { get; set; }

    /// <summary>Held item number, 0 for none.</summary>
    public ushort HeldItem { get; set; }

    /// <summary>Four move numbers, 0 for an empty slot; used only if the trainer has custom moves.</summary>
    public ushort[] Moves { get; } = new ushort[4];

    /// <summary>Gen 4 Pt/HGSS: Ball Capsule seal. Gen 5: unknown byte following the level.</summary>
    public ushort Extra { get; set; }

    /// <summary>IVs value from 0 to 31, derived from the difficulty byte.</summary>
    public int Ivs
    {
        get
        {
            return Difficulty * 31 / 255;
        }
    }

    /// <summary>Returns an independent copy of the Pokémon.</summary>
    public TrainerPokemon Clone()
    {
        var c = new TrainerPokemon
        {
            Difficulty = Difficulty,
            GenderAbility = GenderAbility,
            Level = Level,
            Species = Species,
            Form = Form,
            HeldItem = HeldItem,
            Extra = Extra,
        };
        Moves.CopyTo(c.Moves, 0);
        return c;
    }
}

/// <summary>
/// A trainer: data (class, items, AI, battle type) and team. The format depends on the game:
/// <list type="bullet">
/// <item>Data (20 bytes): [0] flags (bit 0 = moves, bit 1 = held items), [1] class,
/// [2] Gen 5: battle type, [3] number of Pokémon, [4..11] 4 items, [12..15] AI;
/// Gen 4: [16..19] double battle (0/2); Gen 5: [16] healing, [17] money, [18..19] given item.</item>
/// <item>Gen 4 team: difficulty, gender/Ability, level (u16), species+form (u16), [item], [4 moves],
/// + seal u16 in Platinum/HGSS; file padded to a multiple of 4.</item>
/// <item>Gen 5 team: difficulty, gender/Ability, level, unknown byte, species (u16), form (u16), [item], [4
/// moves].</item> </list>
/// Uninterpreted bytes are kept: reading then writing back gives the same bytes.
/// </summary>
public sealed class Trainer
{
    private readonly byte[] _data;
    private byte[] _teamTrailing = [];
    private int _originalTeamBodyLength;

    /// <summary>Position of the trainer in the trainer archive.</summary>
    public int Index { get; }

    /// <summary>Game the trainer data belongs to.</summary>
    public GameInfo Game { get; }

    /// <summary>Game generation, 4 or 5.</summary>
    public int Generation
    {
        get
        {
            return Game.Generation;
        }
    }

    /// <summary>True if the team has custom moves.</summary>
    public bool HasMoves { get; set; }

    /// <summary>True if the team Pokémon have held items.</summary>
    public bool HasItems { get; set; }

    /// <summary>Trainer class number.</summary>
    public byte Class { get; set; }

    /// <summary>Battle format of the trainer.</summary>
    public BattleType BattleType { get; set; }

    /// <summary>Four item numbers the trainer can use in battle, 0 for none.</summary>
    public ushort[] Items { get; } = new ushort[4];

    /// <summary>AI behaviour flags of the trainer.</summary>
    public uint AiFlags { get; set; }

    /// <summary>Gen 5: the trainer heals the team after the battle (nurse, etc.).</summary>
    public byte Healer { get; set; }

    /// <summary>Gen 5: multiplier of the money won.</summary>
    public byte Money { get; set; }

    /// <summary>Gen 5: item given after the victory.</summary>
    public ushort PrizeItem { get; set; }

    /// <summary>Pokémon of the trainer's team.</summary>
    public List<TrainerPokemon> Team { get; } = [];

    /// <summary>Maximum number of Pokémon in a team.</summary>
    public const int MaxTeamSize = 6;

    private Trainer(int index, GameInfo game, byte[] data)
    {
        Index = index;
        Game = game;
        _data = data;
    }

    /// <summary>Platinum and HGSS add a u16 (Ball Capsule seal) to each Pokémon.</summary>
    private bool HasSealField
    {
        get
        {
            return Generation == 4 && Game.Family != GameFamily.DiamondPearl;
        }
    }

    private int EntrySize(bool hasMoves, bool hasItems)
    {
        return (Generation == 4 ? 6 + (HasSealField ? 2 : 0) : 8) + (hasItems ? 2 : 0) + (hasMoves ? 8 : 0);
    }

    /// <summary>Parses a trainer from its data record and team record, and keeps a short dummy entry as is.</summary>
    public static Trainer Read(GameInfo game, int index, ReadOnlySpan<byte> data, ReadOnlySpan<byte> team)
    {
        var t = new Trainer(index, game, data.ToArray());
        if (data.Length < 16)
        {
            return t;   // dummy entry (no. 0): kept as is
        }

        t.HasMoves = (data[0] & 1) != 0;
        t.HasItems = (data[0] & 2) != 0;
        t.Class = data[1];
        int count = data[3];
        for (int i = 0; i < 4; i++)
        {
            t.Items[i] = BinaryPrimitives.ReadUInt16LittleEndian(data[(4 + i * 2)..]);
        }

        t.AiFlags = BinaryPrimitives.ReadUInt32LittleEndian(data[12..]);

        if (game.Generation == 4)
        {
            if (data.Length >= 20)
            {
                t.BattleType = BinaryPrimitives.ReadUInt32LittleEndian(data[16..]) != 0 ? BattleType.Double : BattleType.Single;
            }
        }
        else
        {
            t.BattleType = (BattleType)Math.Min((int)data[2], 3);
            if (data.Length >= 20)
            {
                t.Healer = data[16];
                t.Money = data[17];
                t.PrizeItem = BinaryPrimitives.ReadUInt16LittleEndian(data[18..]);
            }
        }

        int size = t.EntrySize(t.HasMoves, t.HasItems);
        int readable = Math.Min(count, team.Length / size);
        for (int i = 0; i < readable; i++)
        {
            t.Team.Add(t.ReadPokemon(team.Slice(i * size, size)));
        }

        t._originalTeamBodyLength = readable * size;
        t._teamTrailing = team[(readable * size)..].ToArray();
        return t;
    }

    private TrainerPokemon ReadPokemon(ReadOnlySpan<byte> e)
    {
        var p = new TrainerPokemon { Difficulty = e[0], GenderAbility = e[1] };
        int pos;
        if (Generation == 4)
        {
            p.Level = BinaryPrimitives.ReadUInt16LittleEndian(e[2..]);
            ushort sp = BinaryPrimitives.ReadUInt16LittleEndian(e[4..]);
            p.Species = sp & 0x3FF;
            p.Form = sp >> 10;
            pos = 6;
        }
        else
        {
            p.Level = e[2];
            p.Extra = e[3];
            p.Species = BinaryPrimitives.ReadUInt16LittleEndian(e[4..]);
            p.Form = BinaryPrimitives.ReadUInt16LittleEndian(e[6..]);
            pos = 8;
        }

        if (HasItems)
        {
            p.HeldItem = BinaryPrimitives.ReadUInt16LittleEndian(e[pos..]);
            pos += 2;
        }

        if (HasMoves)
        {
            for (int m = 0; m < 4; m++)
            {
                p.Moves[m] = BinaryPrimitives.ReadUInt16LittleEndian(e[(pos + m * 2)..]);
            }

            pos += 8;
        }

        if (HasSealField)
        {
            p.Extra = BinaryPrimitives.ReadUInt16LittleEndian(e[pos..]);
        }

        return p;
    }

    /// <summary>Writes back the data and the team (the team size may change).</summary>
    public (byte[] Data, byte[] Team) Write()
    {
        if (Team.Count > MaxTeamSize)
        {
            throw new InvalidOperationException($"Le dresseur n°{Index} a plus de {MaxTeamSize} Pokémon.");
        }

        byte[] data = (byte[])_data.Clone();
        if (data.Length < 16)
        {
            return (data, BuildTeamBytes());
        }

        Span<byte> s = data.AsSpan();
        s[0] = (byte)((s[0] & ~3) | (HasMoves ? 1 : 0) | (HasItems ? 2 : 0));
        s[1] = Class;
        s[3] = (byte)Team.Count;
        for (int i = 0; i < 4; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(s[(4 + i * 2)..], Items[i]);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(s[12..], AiFlags);

        if (Generation == 4)
        {
            if (data.Length >= 20)
            {
                uint old = BinaryPrimitives.ReadUInt32LittleEndian(s[16..]);
                uint value = BattleType == BattleType.Single ? 0u : old != 0 ? old : 2u;
                BinaryPrimitives.WriteUInt32LittleEndian(s[16..], value);
            }
        }
        else
        {
            s[2] = (byte)BattleType;
            if (data.Length >= 20)
            {
                s[16] = Healer;
                s[17] = Money;
                BinaryPrimitives.WriteUInt16LittleEndian(s[18..], PrizeItem);
            }
        }

        return (data, BuildTeamBytes());
    }

    private byte[] BuildTeamBytes()
    {
        int size = EntrySize(HasMoves, HasItems);
        int body = Team.Count * size;
        byte[] trailing;
        if (body == _originalTeamBodyLength)
        {
            trailing = _teamTrailing;   // same layout: keep the original padding
        }
        else if (Generation == 4)
        {
            trailing = new byte[(4 - body % 4) % 4];
        }
        else
        {
            trailing = [];
        }

        byte[] result = new byte[body + trailing.Length];
        for (int i = 0; i < Team.Count; i++)
        {
            WritePokemon(Team[i], result.AsSpan(i * size, size));
        }

        trailing.CopyTo(result, body);
        return result;
    }

    private void WritePokemon(TrainerPokemon p, Span<byte> e)
    {
        e[0] = p.Difficulty;
        e[1] = p.GenderAbility;
        int pos;
        if (Generation == 4)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(e[2..], (ushort)p.Level);
            BinaryPrimitives.WriteUInt16LittleEndian(e[4..], (ushort)((p.Species & 0x3FF) | (p.Form << 10)));
            pos = 6;
        }
        else
        {
            e[2] = (byte)p.Level;
            e[3] = (byte)p.Extra;
            BinaryPrimitives.WriteUInt16LittleEndian(e[4..], (ushort)p.Species);
            BinaryPrimitives.WriteUInt16LittleEndian(e[6..], (ushort)p.Form);
            pos = 8;
        }

        if (HasItems)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(e[pos..], p.HeldItem);
            pos += 2;
        }

        if (HasMoves)
        {
            for (int m = 0; m < 4; m++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(e[(pos + m * 2)..], p.Moves[m]);
            }

            pos += 8;
        }

        if (HasSealField)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(e[pos..], p.Extra);
        }
    }
}
