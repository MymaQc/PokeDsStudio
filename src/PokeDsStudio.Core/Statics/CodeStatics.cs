using System.Buffers.Binary;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Scripts;
using PokeDsStudio.Core.Tweaks;

namespace PokeDsStudio.Core.Statics;

/// <summary>
/// Static Pokémon written in the game code rather than in the scripts:
/// <list type="bullet">
/// <item>Roaming Pokémon: DP (Mesprit, Cresselia), HGSS (Raikou, Entei, Latias, Latios), BW (Thundurus,
/// Tornadus).</item>
/// <item>HGSS Mystery Egg (Togepi), limited to numbers 1 to 255 (a single byte in the instruction).</item>
/// </list>
/// The code is located by its instructions, in its original form or in the form rewritten by this software, never by
/// an address. The rewrite fits in the place of the original code: nothing is moved or enlarged.
/// Platinum (different code) is not supported, for lack of a ROM to check against.
/// </summary>
internal static class CodeStatics
{
    private const int EggOverlay = 1;
    private const int RoamerOverlayBw = 10;

    // --- DP: choice of species and level based on the roamer no. Rewritten form: Cresselia is read from the Darkrai
    // constant (3rd roamer, never used) instead of being computed (0x7A × 4).
    private const string DpOriginal = "00 2D 04 D0 01 2D 05 D0 02 2D 07 D0 09 E0 32 4F ?? 26 0A E0 7A 27 BF 00 ?? 26 06 E0 30 4F 28 26 03 E0";
    private const string DpPatched = "00 2D 04 D0 01 2D 05 D0 02 2D 07 D0 09 E0 32 4F ?? 26 0A E0 32 4F 00 00 ?? 26 06 E0 30 4F 28 26 03 E0";
    private const int DpMespritSpecies = 0xDA;
    private const int DpCresseliaSpecies = 0xDE;

    // --- HGSS: same choice (4 roamers, jump table), then the inverse function species → no.
    private const string HgChoice = "03 28 16 D8 00 18 78 44 C0 88 00 04 00 14 87 44 06 00 0C 00 12 00 1A 00 F3 26 ?? 25 0D E0 F4 26 ?? 25 0A E0 5F 26 B6 00 ?? 25 06 E0 2F 4E ?? 25 03 E0";
    private const string HgIndex = "08 B5 5F 21 89 00 88 42 08 DC 11 DA F4 28 11 DC F3 28 0F DB 06 D0 F4 28 06 D0 0B E0 49 1C 88 42 04 D0 07 E0 00 20 08 BD 01 20 08 BD 03 20 08 BD 02 20 08 BD ?? ?? ?? ?? 04 20 08 BD";
    private const string HgChoicePatched = "03 28 16 D8 40 00 ?? A1 09 18 0E 88 0D 89 14 E0";
    private const string HgIndexPatched = "04 A1 00 22 8B 5A 83 42 02 D0 02 32 08 2A F9 D1 50 08 70 47";
    private const int HgChoiceSize = 0x32;
    private const int HgIndexSize = 60;
    private const int HgTable = 20;

    // --- BW: two constants and a shared level, then the inverse function (Thundurus = Tornadus + 1 originally).
    private const string BwChoice = "40 4F 00 E0 40 4F ?? 20 05 90 01 26";
    private const string BwIndex = "05 49 88 42 04 D0 49 1C 88 42 03 D1 00 20 70 47 01 20 70 47 02 20 70 47";
    private const string BwIndexPatched = "05 49 88 42 04 D0 03 49 88 42 00 D1 00 20 70 47 01 20 70 47";

    private const string EggCode = "03 21 00 91 01 90 28 1C ?? 21 01 22 23 1C ?? F? ?? F?";

    /// <summary>Current species and level of a set of roamers.</summary>
    private sealed record Roamers(int[] Species, int[] Levels, bool HasSharedLevel);

    private static int Only(byte[] d, params string[] patterns)
    {
        var found = patterns.SelectMany(p => Thumb.FindAll(d, p)).Distinct().ToList();
        return found.Count == 1 ? found[0] : -1;
    }

    private static ushort[] ErrantOriginals(GameFamily family)
    {
        return family switch
        {
            GameFamily.DiamondPearl => [481, 488],
            GameFamily.HeartGoldSoulSilver => [243, 244, 380, 381],
            GameFamily.BlackWhite => [642, 641],
            _ => [],
        };
    }

    private static string Region(GameFamily family, int index)
    {
        return family switch
        {
            GameFamily.DiamondPearl => "Sinnoh",
            GameFamily.HeartGoldSoulSilver => index < 2 ? "Johto" : "Kanto",
            _ => "Unys",
        };
    }

    // ------------------------------------------------------------------ Reading

    private static Roamers? ReadRoamers(RomProject p)
    {
        switch (p.Game.Family)
        {
            case GameFamily.DiamondPearl:
            {
                byte[] a = p.GetArm9View();
                int f = Only(a, DpOriginal, DpPatched);
                if (f < 0 || f + DpCresseliaSpecies + 4 > a.Length)
                {
                    return null;
                }

                int second = Thumb.Matches(a, f, DpOriginal) ? 488 : Thumb.U16(a, f + DpCresseliaSpecies);
                return new Roamers([Thumb.U16(a, f + DpMespritSpecies), second], [a[f + 16], a[f + 24]], false);
            }
            case GameFamily.HeartGoldSoulSilver:
            {
                byte[] a = p.GetArm9View();
                int f = Only(a, HgChoice);
                int g = Only(a, HgIndex);
                if (f >= 0 && g > f)
                {
                    return new Roamers([243, 244, 380, 381], [a[f + 26], a[f + 32], a[f + 40], a[f + 46]], false);
                }

                f = Only(a, HgChoicePatched);
                g = Only(a, HgIndexPatched);
                if (f < 0 || g < f)
                {
                    return null;
                }

                return new Roamers([.. Enumerable.Range(0, 4).Select(i => Thumb.U16(a, g + HgTable + i * 2))],
                    [.. Enumerable.Range(0, 4).Select(i => Thumb.U16(a, g + HgTable + 8 + i * 2))], false);
            }
            case GameFamily.BlackWhite when p.Rom.Arm9Overlays.Any(o => o.Id == RoamerOverlayBw):
            {
                byte[] d = p.Rom.GetOverlay(RoamerOverlayBw);
                int f = Only(d, BwChoice);
                int g = Only(d, BwIndex, BwIndexPatched);
                if (f < 0 || g < 0 || f + 0x10C > d.Length)
                {
                    return null;
                }

                return new Roamers([Thumb.U16(d, f + 0x104), Thumb.U16(d, f + 0x108)], [d[f + 6], d[f + 6]], true);
            }
            default:
            {
                return null;
            }
        }
    }

    /// <summary>Position of the instruction that holds the Mystery Egg species (HGSS), or -1.</summary>
    private static int FindEgg(RomProject p, out byte[] overlay)
    {
        overlay = [];
        if (p.Game.Family != GameFamily.HeartGoldSoulSilver || p.Rom.Arm9Overlays.All(o => o.Id != EggOverlay))
        {
            return -1;
        }

        overlay = p.Rom.GetOverlay(EggOverlay);
        int at = Only(overlay, "03 21 00 91 01 90 28 1C ?? 21 01 22 23 1C");
        return at < 0 ? -1 : at + 8;
    }

    public static IEnumerable<StaticEncounter> Load(RomProject p)
    {
        if (ReadRoamers(p) is { } r && r.Species.All(s => s is >= 1 and <= 649) && r.Levels.All(l => l is >= 1 and <= 100))
        {
            for (int i = 0; i < r.Species.Length; i++)
            {
                yield return new StaticEncounter
                {
                    Kind = StaticKind.Roaming,
                    ScriptFile = -1,
                    CodeSlot = i,
                    Location = $"{Region(p.Game.Family, i)} (errant)",
                    OriginalSpecies = r.Species[i],
                    Species = r.Species[i],
                    OriginalLevel = r.Levels[i],
                    Level = r.Levels[i],
                };
            }
        }

        if (FindEgg(p, out byte[]? d) is >= 0 and var at && d[at] > 0)
        {
            yield return new StaticEncounter
            {
                Kind = StaticKind.Egg,
                ScriptFile = -1,
                CodeSlot = EggSlot,
                Location = "Œuf Mystère",
                MaxSpecies = 255,
                OriginalSpecies = d[at],
                Species = d[at],
            };
        }
    }

    private const int EggSlot = 100;

    /// <summary>
    /// Cries and images of the roamers in the scripts (scenes where they are discovered): they follow the species.
    /// Files that have their own static Pokémon of the same species are left out.
    /// </summary>
    public static void LinkScripts(StaticEncounter e, IEnumerable<(int File, ScriptFile Script)> scripts, IReadOnlySet<int> ownFiles, GameFamily family)
    {
        foreach ((int file, ScriptFile script) in scripts)
        {
            if (!ownFiles.Contains(file))
            {
                StaticEncounterData.LinkCries(e, file, script, family);
            }
        }
    }

    // ------------------------------------------------------------------ Writing

    /// <summary>Checks the values before any write; clear message if they are impossible.</summary>
    public static void Check(RomProject p, IReadOnlyCollection<StaticEncounter> changed)
    {
        foreach (StaticEncounter e in changed.Where(e => e.Species > e.MaxSpecies))
        {
            throw new InvalidOperationException($"{e.Location} : seuls les Pokémon n° 1 à {e.MaxSpecies} sont possibles ici.");
        }

        if (changed.Any(e => e.Kind == StaticKind.Roaming) && ReadRoamers(p) is { } r)
        {
            int[] species = r.Species.ToArray();
            foreach (StaticEncounter e in changed.Where(e => e.Kind == StaticKind.Roaming))
            {
                species[e.CodeSlot] = e.Species;
            }

            if (species.Distinct().Count() != species.Length)
            {
                throw new InvalidOperationException("Pokémon errants : deux errants ne peuvent pas être de la même espèce (le jeu les reconnaît à leur espèce).");
            }
        }
    }

    public static void Save(RomProject p, IReadOnlyCollection<StaticEncounter> changed)
    {
        Check(p, changed);
        if (changed.FirstOrDefault(e => e.CodeSlot == EggSlot) is { } egg && FindEgg(p, out byte[]? d) is >= 0 and var at && d[at] != egg.Species)
        {
            d = d.ToArray();
            d[at] = (byte)egg.Species;
            p.Rom.SetOverlay(EggOverlay, d);
        }

        var roamers = changed.Where(e => e.Kind == StaticKind.Roaming).ToList();
        if (roamers.Count == 0 || ReadRoamers(p) is not { } r)
        {
            return;
        }

        int[] species = r.Species.ToArray();
        int[] levels = r.Levels.ToArray();
        foreach (StaticEncounter e in roamers)
        {
            species[e.CodeSlot] = e.Species;
            if (r.HasSharedLevel && e.Level != e.OriginalLevel)
            {
                Array.Fill(levels, e.Level);
            }
            else if (!r.HasSharedLevel)
            {
                levels[e.CodeSlot] = e.Level;
            }
        }

        if (species.SequenceEqual(r.Species) && levels.SequenceEqual(r.Levels))
        {
            return;
        }

        switch (p.Game.Family)
        {
            case GameFamily.DiamondPearl:
            {
                p.Rom.DecompressArm9();
                byte[] a = p.Rom.Arm9;
                int f = Only(a, DpOriginal, DpPatched);
                Thumb.W16(a, f + 20, 0x4F32);  // ldr r7, [Darkrai constant]
                Thumb.W16(a, f + 22, 0);
                BinaryPrimitives.WriteInt32LittleEndian(a.AsSpan(f + DpMespritSpecies), species[0]);
                BinaryPrimitives.WriteInt32LittleEndian(a.AsSpan(f + DpCresseliaSpecies), species[1]);
                a[f + 16] = (byte)levels[0];
                a[f + 24] = (byte)levels[1];
                break;
            }
            case GameFamily.HeartGoldSoulSilver:
            {
                p.Rom.DecompressArm9();
                byte[] a = p.Rom.Arm9;
                int f = Only(a, HgChoice, HgChoicePatched);
                int g = Only(a, HgIndex, HgIndexPatched);
                if ((g & 3) != 0 || g + HgTable - (f + 10 & ~3) is < 0 or > 1020)
                {
                    throw new InvalidOperationException("Pokémon errants : code inattendu, aucune modification faite.");
                }

                a.AsSpan(f + 4, HgChoiceSize - 4).Clear();
                int[] choice =
                [
                    0x0040,                                          // lsls r0, r0, #1
                    0xA100 | (g + HgTable - (f + 10 & ~3)) / 4,      // adr r1, table
                    0x1809, 0x880E, 0x890D,                          // adds r1, r1, r0 ; ldrh r6, [r1] ; ldrh r5, [r1, #8]
                    0xE014,                                          // b continue
                ];
                for (int i = 0; i < choice.Length; i++)
                {
                    Thumb.W16(a, f + 4 + i * 2, choice[i]);
                }

                a.AsSpan(g, HgIndexSize).Clear();
                // Looks up species r0 in the table; returns its no., or 4 if it is not there (like the original).
                int[] index = [0xA104, 0x2200, 0x5A8B, 0x4283, 0xD002, 0x3202, 0x2A08, 0xD1F9, 0x0850, 0x4770];
                for (int i = 0; i < index.Length; i++)
                {
                    Thumb.W16(a, g + i * 2, index[i]);
                }

                for (int i = 0; i < 4; i++)
                {
                    Thumb.W16(a, g + HgTable + i * 2, species[i]);
                    Thumb.W16(a, g + HgTable + 8 + i * 2, levels[i]);
                }

                break;
            }
            case GameFamily.BlackWhite:
            {
                byte[] o = p.Rom.GetOverlay(RoamerOverlayBw).ToArray();
                int f = Only(o, BwChoice);
                int g = Only(o, BwIndex, BwIndexPatched);
                BinaryPrimitives.WriteInt32LittleEndian(o.AsSpan(f + 0x104), species[0]);
                BinaryPrimitives.WriteInt32LittleEndian(o.AsSpan(f + 0x108), species[1]);
                o[f + 6] = (byte)levels[0];
                // Thundurus is read from its own constant, placed where the "neither one nor the other" case was (never
                // used).
                Thumb.W16(o, g + 6, 0x4903);
                Thumb.W16(o, g + 10, 0xD100);
                BinaryPrimitives.WriteInt32LittleEndian(o.AsSpan(g + 20), species[0]);
                BinaryPrimitives.WriteInt32LittleEndian(o.AsSpan(g + 24), species[1]);
                p.Rom.SetOverlay(RoamerOverlayBw, o);
                break;
            }
        }
    }
}
