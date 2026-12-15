using System.Buffers.Binary;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Compression;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Core.Encounters;

/// <summary>
/// Associates each encounter file with the locations that use it, using the map headers:
/// <list type="bullet">
/// <item>Gen 4: 24-byte header table in the ARM9, found by signature (its position
/// varies by language and revision). DPPt: encounters u16 @14, location @18 (u16 in DP, u8 in Pt);
/// HGSS: encounters u8 @0, location u8 @18.</item>
/// <item>Gen 5: file 0 of a/0/1/2, 48-byte records: encounters in the low 13 bits
/// of the u16 @20 (0x1FFF = none), location u8 @26.</item>
/// </list>
/// Read-only: the ROM's ARM9 is never modified (decompression happens in a copy).
/// </summary>
public static class EncounterLocations
{
    private const int Gen4HeaderSize = 24;
    private const int Gen5HeaderSize = 48;
    private const string Gen5ZoneHeaders = "a/0/1/2";

    /// <summary>
    /// Location names bank and minimum number of lines expected (consistency check).
    /// ⚠️ Platinum (433) could not be verified for lack of a ROM.
    /// </summary>
    public static (int Bank, int MinLines) LocationNamesBank(GameFamily family)
    {
        return family switch
        {
            GameFamily.DiamondPearl => (382, 100),
            GameFamily.Platinum => (433, 100),
            GameFamily.HeartGoldSoulSilver => (279, 200),
            GameFamily.BlackWhite => (89, 100),
            _ => (109, 100),
        };
    }

    /// <summary>Location names (empty if the bank is not found).</summary>
    public static IReadOnlyList<string> LoadLocationNames(RomProject project)
    {
        try
        {
            (int bank, int minLines) = LocationNamesBank(project.Game.Family);
            List<string> lines = project.GetText(bank).Lines;
            return lines.Count >= minLines ? lines : [];
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>
    /// For each map header: (encounter file index or -1, location name index).
    /// Empty list if the table was not found.
    /// </summary>
    public static List<(int Encounter, int Location)> LoadMapHeaders(RomProject project, int encounterCount)
    {
        try
        {
            return project.Game.Generation == 5
                ? ReadGen5Headers(project)
                : ReadGen4Headers(project, encounterCount);
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>Names (without duplicates, in map order) of the locations using each encounter file.</summary>
    public static List<string>[] ResolveZoneNames(RomProject project, int encounterCount)
    {
        var result = new List<string>[encounterCount];
        for (int i = 0; i < encounterCount; i++)
        {
            result[i] = [];
        }

        IReadOnlyList<string> names = LoadLocationNames(project);
        if (names.Count == 0)
        {
            return result;
        }

        foreach ((int enc, int loc) in LoadMapHeaders(project, encounterCount))
        {
            if (enc < 0 || enc >= encounterCount || loc < 0 || loc >= names.Count)
            {
                continue;
            }

            string name = names[loc].Trim();
            if (name.Length > 0 && !result[enc].Contains(name))
            {
                result[enc].Add(name);
            }
        }

        return result;
    }

    // ------------------------------------------------------------------ Gen 5

    private static List<(int, int)> ReadGen5Headers(RomProject project)
    {
        byte[] data = Narc.Parse(project.Rom.GetFile(Gen5ZoneHeaders))[0];
        var list = new List<(int, int)>(data.Length / Gen5HeaderSize);
        for (int o = 0; o + Gen5HeaderSize <= data.Length; o += Gen5HeaderSize)
        {
            // 13 useful bits (B2W2 stores flags in the 3 high bits); 0x1FFF = none.
            int wild = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(o + 20)) & 0x1FFF;
            list.Add((wild == 0x1FFF ? -1 : wild, data[o + 26]));
        }

        return list;
    }

    // ------------------------------------------------------------------ Gen 4

    private static List<(int, int)> ReadGen4Headers(RomProject project, int encounterCount)
    {
        byte[] arm9 = DecompressedArm9Copy(project.Rom);
        GameFamily family = project.Game.Family;
        int start = FindGen4HeaderTable(arm9, family, encounterCount, out int count);
        var list = new List<(int, int)>(count);
        for (int i = 0; i < count; i++)
        {
            int o = start + i * Gen4HeaderSize;
            switch (family)
            {
                case GameFamily.HeartGoldSoulSilver:
                {
                    list.Add((arm9[o] == 0xFF ? -1 : arm9[o], arm9[o + 18]));
                    break;
                }
                default:
                {
                    int wild = U16(arm9, o + 14);
                    int loc = family == GameFamily.Platinum ? arm9[o + 18] : U16(arm9, o + 18);
                    list.Add((wild == 0xFFFF ? -1 : wild, loc));
                    break;
                }
            }
        }

        return list;
    }

    /// <summary>
    /// Looks for the longest run of plausible headers (4-byte aligned): valid encounter
    /// number, matrix / location within bounds, and day/night music between 1000 and 1999.
    /// </summary>
    internal static int FindGen4HeaderTable(byte[] a, GameFamily family, int encounterCount, out int count)
    {
        bool isHgss = family == GameFamily.HeartGoldSoulSilver;
        bool Music(int o)
        {
            return U16(a, o) is >= 1000 and < 2000;
        }

        bool Valid(int o)
        {
            if (o + Gen4HeaderSize > a.Length)
            {
                return false;
            }

            if (isHgss)
            {
                return (a[o] < encounterCount || a[o] == 0xFF) && U16(a, o + 4) < 1000 && Music(o + 12) && Music(o + 14);
            }

            int wild = U16(a, o + 14);
            bool isLocationValid = family == GameFamily.Platinum || U16(a, o + 18) < 300;
            return (wild < encounterCount || wild == 0xFFFF) && isLocationValid && Music(o + 10) && Music(o + 12);
        }

        int best = 0;
        int bestStart = -1;
        for (int s = 0; s + Gen4HeaderSize <= a.Length; s += 4)
        {
            int n = 0;
            while (Valid(s + n * Gen4HeaderSize))
            {
                n++;
            }

            if (n > best)
            {
                best = n;
                bestStart = s;
            }

            if (n > 10)
            {
                s += (n - 1) * Gen4HeaderSize / 4 * 4;
            }
        }
        // A real table has several hundred headers.
        count = best >= 100 ? best : 0;
        return bestStart;
    }

    /// <summary>Decompressed copy of the ARM9, without touching <see cref="NdsRom.Arm9"/>.</summary>
    internal static byte[] DecompressedArm9Copy(NdsRom rom)
    {
        byte[] arm9 = rom.Arm9;
        int mp = rom.FindModuleParamsOffset();
        if (mp < 0)
        {
            return arm9;
        }

        uint compEnd = BinaryPrimitives.ReadUInt32LittleEndian(arm9.AsSpan(mp + 0x14));
        if (compEnd == 0)
        {
            return arm9;
        }

        int compLen = (int)(compEnd - rom.Header.Arm9RamAddress);
        if (compLen <= 0 || compLen > arm9.Length)
        {
            return arm9;
        }

        byte[] decompressed = Blz.Decompress(arm9.AsSpan(0, compLen));
        byte[] result = new byte[decompressed.Length + (arm9.Length - compLen)];
        decompressed.CopyTo(result, 0);
        arm9.AsSpan(compLen).CopyTo(result.AsSpan(decompressed.Length));
        return result;
    }

    private static int U16(byte[] a, int o)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(a.AsSpan(o));
    }
}
