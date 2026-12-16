using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Maps;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Places;

// Berries (DP, HGSS), Apricorns and Kurt's Poké Balls (HGSS).
public sealed partial class SpecialPlaces
{
    private const int FirstBerry = 149;
    private const int BerryCount = 64;
    private const int BerrySize = 12;
    private const int BerryTreeCount = 118;
    private const int MaxBerryYield = 20;
    private const int BerryTreeOverlay = 52;
    private const int PlatinumBerryTreeOverlay = 57;
    private const int ApricornTreeCount = 31;
    private const int ApricornCount = 7;

    /// <summary>Script shared by the Berry trees (DP) and Apricorn trees (HGSS); the tree number follows in the
    /// event.</summary>
    private const int TreeScript = 2800;

    /// <summary>Apricorns in code order, which is not the item order.</summary>
    private static readonly string[] s_apricornNames = ["", "Rouge", "Jaune", "Bleu", "Vert", "Rose", "Blanc", "Noir"];

    private static string BerryDataPath(RomProject p)
    {
        return p.Game.Family == GameFamily.HeartGoldSoulSilver ? "a/0/6/6" : "itemtool/itemdata/nuts_data.narc";
    }

    /// <summary>
    /// One 12-byte file per Berry: u16 size (mm), u8 firmness, u8 yield, u8 hours per stage, u8 moisture lost
    /// per hour, 5 × u8 flavors (spicy, dry, sweet, bitter, sour), u8 smoothness.
    /// Yield = base × care (5 if the soil never dried out), at least 2 Berries.
    /// </summary>
    private static PlaceTable? Berries(RomProject p)
    {
        string path = BerryDataPath(p);
        if (!p.Rom.FileExists(path))
        {
            return null;
        }

        List<byte[]> files = Narc.Parse(p.Rom.GetFile(path)).Files;
        if (files.Count != BerryCount || files.Any(f => f.Length != BerrySize || f[2] is < 1 or > 5 || f[4] == 0))
        {
            return null;
        }

        string Name(int k)
        {
            return p.ItemNames.ElementAtOrDefault(FirstBerry + k) ?? $"Baie {k + 1}";
        }

        PlaceField[] Growth(Reader r)
        {
            return [
                    r.Number(4, 1, "Heures par étape", 1, 60), r.Number(3, 1, "Récolte", 1, 9), r.Number(5, 1, "Humidité perdue par heure", 0, 100),
                ];
        }

        Reader Of(int k)
        {
            return new(p, PlaceSource.Narc(path, k), files[k]);
        }

        const string Help = "Une Baie plantée mûrit en 4 étapes. La récolte est multipliée par le soin : ×5 si la terre n'a jamais séché (2 Baies au moins). "
            + "La terre passe de 100 à 0 selon l'humidité perdue par heure.";
        if (p.Game.Family == GameFamily.HeartGoldSoulSilver)
        {
            return new PlaceTable("Baies", Help, PlaceContent.Other,
                [new PlaceGroup("Pots à Baies", "Les 64 Baies", [new PlaceSection("Croissance", null,
                    [.. Enumerable.Range(0, BerryCount).Select(k => new PlaceRow(Name(k), Growth(Of(k))))])])]);
        }

        string[] firmness = ["", "Très tendre", "Tendre", "Ferme", "Très ferme", "Super ferme"];
        return new PlaceTable("Baies", Help + " Les saveurs et la douceur comptent pour les Poffins : plus la douceur est basse, meilleur est le Poffin.", PlaceContent.Other,
            [.. Enumerable.Range(0, BerryCount).Select(k =>
            {
                Reader r = Of(k);
                return new PlaceGroup(Name(k), $"N° {k + 1}", [
                    new PlaceSection("Culture", null, [new PlaceRow("Croissance", Growth(r))]),
                    new PlaceSection("Saveurs", null, [new PlaceRow("Poffins", r.Number(6, 1, "Épicé", 0, 99), r.Number(7, 1, "Sec", 0, 99),
                        r.Number(8, 1, "Sucré", 0, 99), r.Number(9, 1, "Amer", 0, 99), r.Number(10, 1, "Acide", 0, 99), r.Number(11, 1, "Douceur", 0, 99))]),
                    new PlaceSection("Étiquette", "La taille est en millimètres.", [new PlaceRow("Fiche", r.Number(0, 2, "Taille", 1, 999), r.Option(2, "Fermeté", firmness, min: 1))]),
                ]);
            })]);
    }

    /// <summary>DP, overlay 52 (Platinum: 57): 118 × (u16 Berry, u16 count), contents of the trees at the start of a game.</summary>
    private static PlaceTable? BerryTrees(RomProject p)
    {
        int overlay = p.Game.Family == GameFamily.Platinum ? PlatinumBerryTreeOverlay : BerryTreeOverlay;
        if (p.Rom.Arm9Overlays.All(o => o.Id != overlay))
        {
            return null;
        }

        byte[] d = p.Rom.GetOverlay(overlay);
        int start = FindOnly(d, BerryTreeCount * 4, 4, o =>
        {
            for (int k = 0; k < BerryTreeCount; k++)
            {
                if (U16(d, o + k * 4) is < FirstBerry or >= FirstBerry + BerryCount || U16(d, o + k * 4 + 2) is < 1 or > MaxBerryYield)
                {
                    return false;
                }
            }

            return true;
        });
        if (start < 0)
        {
            return null;
        }

        var r = new Reader(p, PlaceSource.Overlay(overlay), d);
        List<PlaceGroup> groups = ByPlace(p, BerryTreeCount, k => [r.Berry(start + k * 4), r.Number(start + k * 4 + 2, 2, "Nombre", 1, MaxBerryYield)]);
        return new PlaceTable("Arbres à Baies", "Baies déjà mûres au début de l'aventure. Le jeu les plante en créant la partie : sans effet sur une sauvegarde existante.",
            PlaceContent.Trees, groups);
    }

    /// <summary>
    /// HGSS, ARM9: 31 bytes, one per tree (1 to 7: color). Located via the function that reads it, since all its values
    /// are editable. </summary>
    private static PlaceTable? Apricorns(RomProject p)
    {
        byte[] arm9 = p.GetArm9View();
        // push ; ldr r0, =table ; ldrb r0, [r0, r1] ; cmp r0, 0 ; bgt ; bl assert ; mov r0, 0 ; pop ; sub r0, 1 ; pop
        int start = TableOf(p, arm9, [0x08, 0xB5, 0x05, 0x48, 0x40, 0x5C, 0x00, 0x28, 0x03, 0xDC, -1, -1, -1, -1, 0x00, 0x20, 0x08, 0xBD, 0x40, 0x1E, 0x08, 0xBD], 24);
        if (start < 0 || start + ApricornTreeCount > arm9.Length || arm9.AsSpan(start, ApricornTreeCount).ContainsAnyExceptInRange((byte)1, (byte)ApricornCount))
        {
            return null;
        }

        var r = new Reader(p, PlaceSource.Arm9, arm9);
        return new PlaceTable("Noigrumes", "Noigrume donné chaque jour par chaque arbre.", PlaceContent.Trees,
            ByPlace(p, ApricornTreeCount, k => [r.Option(start + k, "Noigrume", s_apricornNames, min: 1)]));
    }

    /// <summary>HGSS, ARM9: 7 × u16 item, in color order. Located via the function that reads it.</summary>
    private static PlaceTable? KurtBalls(RomProject p)
    {
        byte[] arm9 = p.GetArm9View();
        // cmp r0, 7 ; blo ; mov r0, 4 (Poké Ball) ; bx lr ; lsl r1, r0, 1 ; ldr r0, =table ; ldrh r0, [r0, r1] ; bx lr
        int start = TableOf(p, arm9, [0x07, 0x28, 0x01, 0xD3, 0x04, 0x20, 0x70, 0x47, 0x41, 0x00, 0x01, 0x48, 0x40, 0x5A, 0x70, 0x47], 18);
        if (start < 0 || start + ApricornCount * 2 > arm9.Length
            || Enumerable.Range(0, ApricornCount).Any(k => U16(arm9, start + k * 2) is var i && (i == 0 || i >= p.ItemNames.Count)))
        {
            return null;
        }

        var r = new Reader(p, PlaceSource.Arm9, arm9);
        return new PlaceTable("Balls de Fargas", "Objet rendu par Fargas (Écorcia) pour chaque couleur de Noigrume. Ce n'est pas forcément une Ball.", PlaceContent.Prizes,
            [new PlaceGroup("Fargas", "Écorcia", [new PlaceSection("Noigrumes", null,
                [.. Enumerable.Range(0, ApricornCount).Select(k => new PlaceRow($"Noigrume {s_apricornNames[k + 1]}", r.Item(start + k * 2)))])])]);
    }

    /// <summary>Address read by the function recognized by its code (-1: any byte), converted to a position in the
    /// ARM9.</summary>
    private static int TableOf(RomProject p, byte[] arm9, int[] code, int pointer)
    {
        int at = FindOnly(arm9, pointer + 4, 2, o =>
        {
            for (int k = 0; k < code.Length; k++)
            {
                if (code[k] >= 0 && arm9[o + k] != code[k])
                {
                    return false;
                }
            }

            return true;
        });
        if (at < 0)
        {
            return -1;
        }

        long table = U32(arm9, (at + pointer + 3) & ~3) - (long)p.Rom.Header.Arm9RamAddress;
        return table >= 0 && table < arm9.Length ? (int)table : -1;
    }

    /// <summary>Groups the trees by place, based on the map events.</summary>
    private static List<PlaceGroup> ByPlace(RomProject p, int count, Func<int, PlaceField[]> fields)
    {
        var places = new Dictionary<int, string>();
        if (p.Has(GameFile.MapEvents) && MapWorld.Load(p) is { } world)
        {
            foreach (MapHeader header in world.Headers.DistinctBy(h => h.EventFile))
            {
                foreach (MapEvent e in world.GetEvents(header.EventFile)?.OfKind(MapEventKind.Npc).Where(e => e.Script == TreeScript) ?? [])
                {
                    places.TryAdd(e.SightRange, world.LocationName(header));
                }
            }
        }

        return [.. Enumerable.Range(0, count).GroupBy(k => places.GetValueOrDefault(k, "Autres")).Select(g =>
        {
            var trees = g.ToList();
            return new PlaceGroup(g.Key, trees.Count > 1 ? $"{trees.Count} arbres" : "1 arbre",
                [new PlaceSection("Arbres", null, [.. trees.Select((k, i) => new PlaceRow($"Arbre {i + 1}", fields(k)))])]);
        })];
    }
}
