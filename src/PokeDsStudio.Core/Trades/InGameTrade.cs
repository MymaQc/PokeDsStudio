using System.Buffers.Binary;

namespace PokeDsStudio.Core.Trades;

/// <summary>
/// An in-game trade (an NPC who gives one Pokémon in exchange for another). Fields that are not understood are kept.
/// <para>Gen 4 (DPPt 0x50 bytes, HGSS 0x54): u32 species, 6 × u32 IVs (HP, Atk, Def, Spe, SpA, SpD),
/// u32 unknown (0x1C), u32 trainer ID (0x20), 5 × u32 contest stats, u32 PID (0x38), u32 item (0x3C),
/// u32 trainer gender (0x40), u32 sheen (0x44), u32 language (0x48), u32 requested species (0x4C).
/// Nicknames and trainer names are in a text bank: nickname = line i, trainer = line n + i.</para>
/// <para>Gen 5 (0x6C bytes): u32 no., species (0x04), form, level, 6 IVs (0x10, 0xFF = random), Ability (0x28),
/// nature (0x2C, 0xFF = random), gender (0x30), trainer ID (0x34), 5 × u32 unknown, item (0x4C),
/// trainer gender (0x50), unknown, language (0x58), requested species (0x5C), requested gender (0x60),
/// line no. of the nickname (0x64) and of the trainer name (0x68).</para>
/// </summary>
public sealed class InGameTrade
{
    /// <summary>Size in bytes of a Gen 4 trade record in Diamond, Pearl and Platinum.</summary>
    public const int SizeGen4 = 0x50;

    /// <summary>Size in bytes of a trade record in HeartGold and SoulSilver.</summary>
    public const int SizeHgss = 0x54;

    /// <summary>Size in bytes of a Gen 5 trade record.</summary>
    public const int SizeGen5 = 0x6C;

    /// <summary>"Random" value of the IVs, the nature and the gender in Gen 5.</summary>
    public const int Random = 0xFF;

    private readonly byte[] _raw;

    /// <summary>Position of the trade in the trade archive.</summary>
    public int Index { get; }

    /// <summary>Game generation of the record, 4 or 5.</summary>
    public int Generation { get; }

    /// <summary>Species number of the Pokémon given to the player.</summary>
    public int GivenSpecies { get; set; }

    /// <summary>Form (Gen 5).</summary>
    public int Form { get; set; }

    /// <summary>Level (Gen 5; in Gen 4, the received Pokémon has the level of the one given).</summary>
    public int Level { get; set; }

    /// <summary>IVs: HP, Attack, Defense, Speed, Sp. Atk, Sp. Def (0xFF = random in Gen 5).</summary>
    public int[] Ivs { get; } = new int[6];

    /// <summary>Ability slot (Gen 5: 0, 1, 2 = Hidden).</summary>
    public int AbilitySlot { get; set; }

    /// <summary>Nature (Gen 5, 0xFF = random). In Gen 4 the nature comes from the PID (PID % 25).</summary>
    public int Nature { get; set; }

    /// <summary>Gender (Gen 5: 0 male, 1 female, 2 genderless, 0xFF random).</summary>
    public int Gender { get; set; }

    /// <summary>Personality value (Gen 4: determines the nature, gender and Ability).</summary>
    public uint Pid { get; set; }

    /// <summary>Original trainer ID of the given Pokémon.</summary>
    public uint OtId { get; set; }

    /// <summary>Item number held by the given Pokémon, 0 for none.</summary>
    public int HeldItem { get; set; }

    /// <summary>Gender of the original trainer (0 boy, 1 girl).</summary>
    public int OtGender { get; set; }

    /// <summary>Original language (1 JP, 2 EN, 3 FR, 4 IT, 5 DE, 7 ES, 8 KO).</summary>
    public int Language { get; set; }

    /// <summary>Species number the NPC asks for in exchange.</summary>
    public int RequestedSpecies { get; set; }

    /// <summary>Requested gender (Gen 5; 2 = any).</summary>
    public int RequestedGender { get; set; }

    /// <summary>Lines of the text bank for the nickname and the trainer name.</summary>
    public int NicknameLine { get; set; }

    /// <summary>Line number of the Original trainer name in the trade text bank.</summary>
    public int OtNameLine { get; set; }

    /// <summary>Texts (filled in by <see cref="TradeData.LoadTrades"/>; null if the bank is not found).</summary>
    public string? Nickname { get; set; }

    /// <summary>Original trainer name of the given Pokémon, or null if it is not stored in the record.</summary>
    public string? OtName { get; set; }

    private InGameTrade(int generation, int index, byte[] raw)
    {
        Generation = generation;
        Index = index;
        _raw = raw;
    }

    /// <summary>Nature number from 0 to 24: derived from the personality value in Gen 4, stored in Gen 5.</summary>
    public int EffectiveNature
    {
        get
        {
            return Generation == 4 ? (int)(Pid % 25) : Nature;
        }
    }

    /// <summary>True if the length is a valid trade record size for the generation.</summary>
    public static bool IsValidSize(int generation, int length)
    {
        return generation == 4
            ? length is SizeGen4 or SizeHgss
            : length == SizeGen5;
    }

    /// <summary>
    /// Parses a trade record, and throws InvalidDataException if its size is wrong for the generation.
    /// </summary>
    public static InGameTrade Read(int generation, int index, ReadOnlySpan<byte> d)
    {
        if (!IsValidSize(generation, d.Length))
        {
            throw new InvalidDataException($"Échange {index} : taille {d.Length} inattendue.");
        }

        byte[] raw = d.ToArray();
        var t = new InGameTrade(generation, index, raw);
        int U(int o)
        {
            return (int)BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(o));
        }

        if (generation == 4)
        {
            t.GivenSpecies = U(0x00);
            for (int i = 0; i < 6; i++)
            {
                t.Ivs[i] = U(0x04 + i * 4);
            }

            t.OtId = (uint)U(0x20);
            t.Pid = (uint)U(0x38);
            t.HeldItem = U(0x3C);
            t.OtGender = U(0x40);
            t.Language = U(0x48);
            t.RequestedSpecies = U(0x4C);
            t.Nature = (int)(t.Pid % 25);
        }
        else
        {
            t.GivenSpecies = U(0x04);
            t.Form = U(0x08);
            t.Level = U(0x0C);
            for (int i = 0; i < 6; i++)
            {
                t.Ivs[i] = U(0x10 + i * 4);
            }

            t.AbilitySlot = U(0x28);
            t.Nature = U(0x2C);
            t.Gender = U(0x30);
            t.OtId = (uint)U(0x34);
            t.HeldItem = U(0x4C);
            t.OtGender = U(0x50);
            t.Language = U(0x58);
            t.RequestedSpecies = U(0x5C);
            t.RequestedGender = U(0x60);
            t.NicknameLine = U(0x64);
            t.OtNameLine = U(0x68);
        }

        return t;
    }

    /// <summary>Returns the record as bytes, with the edited fields written over the original data.</summary>
    public byte[] Write()
    {
        byte[] d = (byte[])_raw.Clone();
        void W(int o, int v)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(o), (uint)v);
        }

        if (Generation == 4)
        {
            W(0x00, GivenSpecies);
            for (int i = 0; i < 6; i++)
            {
                W(0x04 + i * 4, Ivs[i]);
            }

            W(0x20, (int)OtId);
            W(0x38, (int)Pid);
            W(0x3C, HeldItem);
            W(0x40, OtGender);
            W(0x48, Language);
            W(0x4C, RequestedSpecies);
        }
        else
        {
            W(0x04, GivenSpecies);
            W(0x08, Form);
            W(0x0C, Level);
            for (int i = 0; i < 6; i++)
            {
                W(0x10 + i * 4, Ivs[i]);
            }

            W(0x28, AbilitySlot);
            W(0x2C, Nature);
            W(0x30, Gender);
            W(0x34, (int)OtId);
            W(0x4C, HeldItem);
            W(0x50, OtGender);
            W(0x58, Language);
            W(0x5C, RequestedSpecies);
            W(0x60, RequestedGender);
            W(0x64, NicknameLine);
            W(0x68, OtNameLine);
        }

        return d;
    }

    /// <summary>Gen 4: changes the nature by adjusting the PID (the gender, Ability or shininess may change).</summary>
    public void SetGen4Nature(int nature)
    {
        nature = Math.Clamp(nature, 0, 24);
        uint baseValue = Pid - Pid % 25;
        if (baseValue > uint.MaxValue - 25)
        {
            baseValue -= 25;
        }

        Pid = baseValue + (uint)nature;
        Nature = nature;
    }

    /// <summary>French names of the natures (game order).</summary>
    public static readonly string[] NatureNames =
    [
        "Hardi", "Solo", "Brave", "Rigide", "Mauvais", "Assuré", "Docile", "Relax", "Malin", "Lâche",
        "Timide", "Pressé", "Sérieux", "Jovial", "Naïf", "Modeste", "Doux", "Discret", "Pudique", "Foufou",
        "Calme", "Gentil", "Malpoli", "Prudent", "Bizarre",
    ];
}
