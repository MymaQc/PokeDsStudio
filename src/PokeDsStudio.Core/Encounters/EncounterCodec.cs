using System.Buffers.Binary;
using PokeDsStudio.Core.Games;

namespace PokeDsStudio.Core.Encounters;

/// <summary>
/// Reads/writes the encounter files. Each format is described by a list of sections
/// (position of the rate, of the slots, and the format of each slot), used identically
/// for reading and writing: writing starts from the original bytes and only touches the known fields,
/// which guarantees a byte-for-byte round trip.
/// <list type="bullet">
/// <item>DPPt (0x1A8 bytes): WildEncounters struct from the pret/pokeplatinum project.</item>
/// <item>HGSS (0xC4 bytes): EncounterData struct from the pret/pokeheartgold project.</item>
/// <item>Gen 5: 232 bytes per season (1 or 4 seasons per file).</item>
/// </list>
/// </summary>
public static class EncounterCodec
{
    internal enum SlotFormat
    {
        /// <summary>DPPt grass: u8 level + 3 padding bytes, u32 species.</summary>
        DpGrass,
        /// <summary>DPPt water: u8 max level, u8 min level, 2 padding bytes, u32 species.</summary>
        DpWater,
        /// <summary>Species only, as 32 bits (DPPt replacements).</summary>
        SpeciesU32,
        /// <summary>Species only, as 16 bits (HGSS: radio, swarms).</summary>
        SpeciesU16,
        /// <summary>HGSS grass: u16 species, level in the shared level array.</summary>
        HgGrass,
        /// <summary>HGSS: u8 min level, u8 max level, u16 species.</summary>
        HgRange,
        /// <summary>Gen 5: u16 species (bits 0-10) + form (bits 11-15), u8 min, u8 max.</summary>
        Gen5,
    }

    /// <summary>Where and how an encounter section is stored in its file.</summary>
    /// <param name="Kind">Kind of encounter.</param>
    /// <param name="RateOffset">Position of the encounter rate.</param>
    /// <param name="RateSize">0 = no rate, 1 = u8, 4 = u32.</param>
    /// <param name="SlotsOffset">Position of the first slot.</param>
    /// <param name="Stride">Distance in bytes between two slots.</param>
    /// <param name="Count">Number of slots.</param>
    /// <param name="Format">Layout of one slot.</param>
    /// <param name="Percents">Chance of each slot, in percent.</param>
    /// <param name="Note">Message shown to the user, or null.</param>
    /// <param name="LevelsOffset">HGSS: position of the array of the 12 grass levels.</param>
    /// <param name="AreLevelsEditable">HGSS: only the levels of the "morning" section can be edited (they are
    /// shared).</param>
    internal sealed record SectionLayout(
        EncounterKind Kind, int RateOffset, int RateSize, int SlotsOffset, int Stride, int Count,
        SlotFormat Format, int[] Percents, string? Note = null, int LevelsOffset = -1, bool AreLevelsEditable = true);

    private static readonly int[] s_grassPercents = [20, 20, 10, 10, 10, 10, 5, 5, 4, 4, 1, 1];
    private static readonly int[] s_surfPercents = [60, 30, 5, 4, 1];
    private static readonly int[] s_oldRodPercents = [60, 30, 5, 4, 1];
    private static readonly int[] s_rodPercents = [40, 40, 15, 4, 1];

    /// <summary>Size in bytes of a Diamond, Pearl and Platinum encounter file.</summary>
    public const int DpptSize = 0x1A8;

    /// <summary>Size in bytes of a HeartGold and SoulSilver encounter file.</summary>
    public const int HgssSize = 0xC4;

    /// <summary>Size in bytes of one season's encounter data in Gen 5.</summary>
    public const int Gen5SeasonSize = 232;

    private static readonly string[] s_seasonNames = ["Printemps", "Été", "Automne", "Hiver"];

    private static SectionLayout DpWater(EncounterKind kind, int offset, int[] percents, string? note = null)
    {
        return new(kind, offset, 4, offset + 4, 8, 5, SlotFormat.DpWater, percents, note);
    }

    internal static readonly SectionLayout[] s_dppt =
    [
        new(EncounterKind.Grass, 0x00, 4, 0x04, 8, 12, SlotFormat.DpGrass, s_grassPercents),
        new(EncounterKind.Swarm, 0, 0, 0x64, 4, 2, SlotFormat.SpeciesU32, [20, 20], "Remplace les emplacements 1 et 2 de l'herbe pendant un essaim."),
        new(EncounterKind.DayReplacement, 0, 0, 0x6C, 4, 2, SlotFormat.SpeciesU32, [10, 10], "Remplace les emplacements 3 et 4 de l'herbe le jour."),
        new(EncounterKind.NightReplacement, 0, 0, 0x74, 4, 2, SlotFormat.SpeciesU32, [10, 10], "Remplace les emplacements 3 et 4 de l'herbe la nuit."),
        new(EncounterKind.PokeRadar, 0, 0, 0x7C, 4, 4, SlotFormat.SpeciesU32, [10, 10, 1, 1], "Remplace les emplacements 5, 6, 11 et 12 avec le Poké Radar."),
        new(EncounterKind.DualSlotRuby, 0, 0, 0xA4, 4, 2, SlotFormat.SpeciesU32, [4, 4], "Remplace les emplacements 9 et 10 si Rubis est inséré."),
        new(EncounterKind.DualSlotSapphire, 0, 0, 0xAC, 4, 2, SlotFormat.SpeciesU32, [4, 4], "Remplace les emplacements 9 et 10 si Saphir est inséré."),
        new(EncounterKind.DualSlotEmerald, 0, 0, 0xB4, 4, 2, SlotFormat.SpeciesU32, [4, 4], "Remplace les emplacements 9 et 10 si Émeraude est inséré."),
        new(EncounterKind.DualSlotFireRed, 0, 0, 0xBC, 4, 2, SlotFormat.SpeciesU32, [4, 4], "Remplace les emplacements 9 et 10 si Rouge Feu est inséré."),
        new(EncounterKind.DualSlotLeafGreen, 0, 0, 0xC4, 4, 2, SlotFormat.SpeciesU32, [4, 4], "Remplace les emplacements 9 et 10 si Vert Feuille est inséré."),
        DpWater(EncounterKind.Surf, 0xCC, s_surfPercents),
        DpWater(EncounterKind.UnusedWater, 0xF8, s_surfPercents, "Table présente dans les données mais non utilisée par le jeu."),
        DpWater(EncounterKind.OldRod, 0x124, s_oldRodPercents),
        DpWater(EncounterKind.GoodRod, 0x150, s_rodPercents),
        DpWater(EncounterKind.SuperRod, 0x17C, s_rodPercents),
    ];

    private const string SharedLevels = "Niveaux partagés avec l'herbe du matin.";

    internal static readonly SectionLayout[] s_hgss =
    [
        new(EncounterKind.GrassMorning, 0x00, 1, 0x14, 2, 12, SlotFormat.HgGrass, s_grassPercents, null, LevelsOffset: 0x08),
        new(EncounterKind.GrassDay, 0, 0, 0x2C, 2, 12, SlotFormat.HgGrass, s_grassPercents, SharedLevels, LevelsOffset: 0x08, AreLevelsEditable: false),
        new(EncounterKind.GrassNight, 0, 0, 0x44, 2, 12, SlotFormat.HgGrass, s_grassPercents, SharedLevels, LevelsOffset: 0x08, AreLevelsEditable: false),
        new(EncounterKind.HoennSound, 0, 0, 0x5C, 2, 2, SlotFormat.SpeciesU16, [10, 10], "Remplace les emplacements 3 et 4 de l'herbe (émission de la radio)."),
        new(EncounterKind.SinnohSound, 0, 0, 0x60, 2, 2, SlotFormat.SpeciesU16, [10, 10], "Remplace les emplacements 3 et 4 de l'herbe (émission de la radio)."),
        new(EncounterKind.Surf, 0x01, 1, 0x64, 4, 5, SlotFormat.HgRange, s_surfPercents),
        new(EncounterKind.RockSmash, 0x02, 1, 0x78, 4, 2, SlotFormat.HgRange, [90, 10]),
        new(EncounterKind.OldRod, 0x03, 1, 0x80, 4, 5, SlotFormat.HgRange, s_oldRodPercents),
        new(EncounterKind.GoodRod, 0x04, 1, 0x94, 4, 5, SlotFormat.HgRange, s_rodPercents),
        new(EncounterKind.SuperRod, 0x05, 1, 0xA8, 4, 5, SlotFormat.HgRange, s_rodPercents),
        new(EncounterKind.GrassSwarm, 0, 0, 0xBC, 2, 1, SlotFormat.SpeciesU16, [], "Pokémon des essaims (herbe)."),
        new(EncounterKind.SurfSwarm, 0, 0, 0xBE, 2, 1, SlotFormat.SpeciesU16, [], "Pokémon des essaims (surf)."),
        new(EncounterKind.NightFishing, 0, 0, 0xC0, 2, 1, SlotFormat.SpeciesU16, [], "Pokémon pêché la nuit."),
        new(EncounterKind.FishSwarm, 0, 0, 0xC2, 2, 1, SlotFormat.SpeciesU16, [], "Pokémon des essaims (pêche)."),
    ];

    /// <summary>Gen 5: offsets relative to the start of the season.</summary>
    internal static readonly SectionLayout[] s_gen5Season =
    [
        new(EncounterKind.Grass, 0, 1, 0x08, 4, 12, SlotFormat.Gen5, s_grassPercents),
        new(EncounterKind.DarkGrass, 1, 1, 0x38, 4, 12, SlotFormat.Gen5, s_grassPercents),
        new(EncounterKind.ShakingGrass, 2, 1, 0x68, 4, 12, SlotFormat.Gen5, s_grassPercents),
        new(EncounterKind.Surf, 3, 1, 0x98, 4, 5, SlotFormat.Gen5, s_surfPercents),
        new(EncounterKind.SurfRipple, 4, 1, 0xAC, 4, 5, SlotFormat.Gen5, s_surfPercents),
        new(EncounterKind.Fishing, 5, 1, 0xC0, 4, 5, SlotFormat.Gen5, s_rodPercents),
        new(EncounterKind.FishingRipple, 6, 1, 0xD4, 4, 5, SlotFormat.Gen5, s_rodPercents),
    ];

    /// <summary>Parses the raw bytes of an encounter file into an encounter zone for the given game family.</summary>
    public static EncounterZone Read(GameFamily family, int index, byte[] data)
    {
        var zone = new EncounterZone(index, (byte[])data.Clone());
        switch (family)
        {
            case GameFamily.DiamondPearl or GameFamily.Platinum:
            {
                if (data.Length >= DpptSize)
                {
                    zone.Tables.Add(ReadTable("", data, 0, s_dppt));
                }

                break;
            }
            case GameFamily.HeartGoldSoulSilver:
            {
                if (data.Length >= HgssSize)
                {
                    zone.Tables.Add(ReadTable("", data, 0, s_hgss));
                }

                break;
            }
            default:
            {
                int seasons = data.Length / Gen5SeasonSize;
                for (int s = 0; s < seasons; s++)
                {
                    zone.Tables.Add(ReadTable(seasons > 1 ? s_seasonNames[s % 4] : "", data, s * Gen5SeasonSize, s_gen5Season));
                }

                break;
            }
        }

        return zone;
    }

    /// <summary>
    /// Returns the zone's original bytes with its known encounter fields rewritten, leaving other bytes untouched.
    /// </summary>
    public static byte[] Write(GameFamily family, EncounterZone zone)
    {
        byte[] data = (byte[])zone.Raw.Clone();
        SectionLayout[] layouts = family switch
        {
            GameFamily.DiamondPearl or GameFamily.Platinum => s_dppt,
            GameFamily.HeartGoldSoulSilver => s_hgss,
            _ => s_gen5Season,
        };
        int stride = family is GameFamily.BlackWhite or GameFamily.Black2White2 ? Gen5SeasonSize : 0;
        for (int t = 0; t < zone.Tables.Count; t++)
        {
            WriteTable(zone.Tables[t], data, t * stride, layouts);
        }

        return data;
    }

    private static EncounterTable ReadTable(string name, byte[] d, int b, SectionLayout[] layouts)
    {
        var table = new EncounterTable { Name = name };
        foreach (SectionLayout l in layouts)
        {
            var section = new EncounterSection
            {
                Kind = l.Kind,
                Note = l.Note,
                Rate = l.RateSize switch
                {
                    1 => d[b + l.RateOffset],
                    4 => BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(b + l.RateOffset)),
                    _ => null,
                },
            };
            for (int i = 0; i < l.Count; i++)
            {
                section.Slots.Add(ReadSlot(d, b, l, i));
            }

            table.Sections.Add(section);
        }

        return table;
    }

    private static EncounterSlot ReadSlot(byte[] d, int b, SectionLayout l, int i)
    {
        int o = b + l.SlotsOffset + i * l.Stride;
        int percent = i < l.Percents.Length ? l.Percents[i] : 0;
        switch (l.Format)
        {
            case SlotFormat.DpGrass:
            {
                return new EncounterSlot
                {
                    MinLevel = d[o],
                    MaxLevel = d[o],
                    Species = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(o + 4)),
                    HasLevelRange = false,
                    Percent = percent,
                };
            }
            case SlotFormat.DpWater:
            {
                return new EncounterSlot
                {
                    MaxLevel = d[o],
                    MinLevel = d[o + 1],
                    Species = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(o + 4)),
                    Percent = percent,
                };
            }
            case SlotFormat.SpeciesU32:
            {
                return new EncounterSlot { Species = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(o)), HasLevels = false, Percent = percent };
            }
            case SlotFormat.SpeciesU16:
            {
                return new EncounterSlot { Species = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(o)), HasLevels = false, Percent = percent };
            }
            case SlotFormat.HgGrass:
            {
                int level = d[b + l.LevelsOffset + i];
                return new EncounterSlot
                {
                    Species = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(o)),
                    MinLevel = level,
                    MaxLevel = level,
                    HasLevels = l.AreLevelsEditable,
                    HasLevelRange = false,
                    Percent = percent,
                };
            }
            case SlotFormat.HgRange:
            {
                return new EncounterSlot
                {
                    MinLevel = d[o],
                    MaxLevel = d[o + 1],
                    Species = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(o + 2)),
                    Percent = percent,
                };
            }
            default:
            {
                int v = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(o));
                return new EncounterSlot
                {
                    Species = v & 0x7FF,
                    Form = v >> 11,
                    MinLevel = d[o + 2],
                    MaxLevel = d[o + 3],
                    Percent = percent,
                };
            }
        }
    }

    private static void WriteTable(EncounterTable table, byte[] d, int b, SectionLayout[] layouts)
    {
        for (int s = 0; s < layouts.Length && s < table.Sections.Count; s++)
        {
            SectionLayout l = layouts[s];
            EncounterSection section = table.Sections[s];
            if (section.Rate is { } rate)
            {
                if (l.RateSize == 1)
                {
                    d[b + l.RateOffset] = (byte)Math.Clamp(rate, 0, 255);
                }
                else if (l.RateSize == 4)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(b + l.RateOffset), rate);
                }
            }

            for (int i = 0; i < l.Count && i < section.Slots.Count; i++)
            {
                WriteSlot(d, b, l, i, section.Slots[i]);
            }
        }
    }

    private static byte Level(int v)
    {
        return (byte)Math.Clamp(v, 0, 255);
    }

    private static void WriteSlot(byte[] d, int b, SectionLayout l, int i, EncounterSlot slot)
    {
        int o = b + l.SlotsOffset + i * l.Stride;
        switch (l.Format)
        {
            case SlotFormat.DpGrass:
            {
                d[o] = Level(slot.MinLevel);
                BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(o + 4), slot.Species);
                break;
            }
            case SlotFormat.DpWater:
            {
                d[o] = Level(slot.MaxLevel);
                d[o + 1] = Level(slot.MinLevel);
                BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(o + 4), slot.Species);
                break;
            }
            case SlotFormat.SpeciesU32:
            {
                BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(o), slot.Species);
                break;
            }
            case SlotFormat.SpeciesU16:
            {
                BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(o), (ushort)slot.Species);
                break;
            }
            case SlotFormat.HgGrass:
            {
                BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(o), (ushort)slot.Species);
                if (l.AreLevelsEditable)
                {
                    d[b + l.LevelsOffset + i] = Level(slot.MinLevel);
                }

                break;
            }
            case SlotFormat.HgRange:
            {
                d[o] = Level(slot.MinLevel);
                d[o + 1] = Level(slot.MaxLevel);
                BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(o + 2), (ushort)slot.Species);
                break;
            }
            default:
            {
                BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(o), (ushort)((slot.Species & 0x7FF) | (slot.Form & 0x1F) << 11));
                d[o + 2] = Level(slot.MinLevel);
                d[o + 3] = Level(slot.MaxLevel);
                break;
            }
        }
    }
}
