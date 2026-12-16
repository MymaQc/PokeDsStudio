using System.Buffers.Binary;
using System.Text.RegularExpressions;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Places;

// Reading of each table. All values are little-endian.
public sealed partial class SpecialPlaces
{
    private const string HeadbuttPath = "a/2/5/2";
    private const string SafariPath = "a/2/3/0";
    private const string ContestPath = "data/mushi/mushi_encount.bin";

    /// <summary>Text banks: Safari Zone sectors, Pokéwalker courses (from line 91), Underground treasures (DP, then
    /// Platinum).</summary>
    private const int SafariNames = 428;
    private const int WalkerNames = 274;
    private const int WalkerFirstName = 91;
    private const int TreasureNames = 569;
    private const int PlatinumTreasureNames = 628;

    private const int WalkerOverlay = 112;
    private const int HeartGoldFossilOverlay = 21;
    private const int UndergroundOverlay = 18;
    private const int PlatinumUndergroundOverlay = 23;

    /// <summary>Items traded for a Pokémon at the museum, in table order.</summary>
    private static readonly int[] s_fossilItems = [103, 101, 102, 99, 100, 104, 105];

    private static int U16(ReadOnlySpan<byte> d, int o)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(d[o..]);
    }

    private static uint U32(ReadOnlySpan<byte> d, int o)
    {
        return BinaryPrimitives.ReadUInt32LittleEndian(d[o..]);
    }

    /// <summary>Creates the values of a single source.</summary>
    private sealed class Reader(RomProject p, PlaceSource source, byte[] data)
    {
        private readonly int _species = GameFiles.SpeciesCount(p.Game);
        private readonly int _items = p.ItemNames.Count - 1;
        private readonly int _moves = p.MoveNames.Count - 1;

        public byte[] Data
        {
            get
            {
                return data;
            }
        }

        public PlaceField Number(int offset, int size, string label, int min, int max, PlaceRole role = PlaceRole.None, string? share = null)
        {
            return new(source, data, offset, size, label, PlaceFieldKind.Number, min, max) { Role = role, ShareGroup = share };
        }

        public PlaceField Species(int offset)
        {
            return new(source, data, offset, 2, "Pokémon", PlaceFieldKind.Species, 1, _species);
        }

        public PlaceField Item(int offset, string label = "Objet", int min = 1)
        {
            return new(source, data, offset, 2, label, PlaceFieldKind.Item, min, _items);
        }

        public PlaceField Move(int offset, string label)
        {
            return new(source, data, offset, 2, label, PlaceFieldKind.Move, 0, _moves) { Role = PlaceRole.Move };
        }

        public PlaceField Berry(int offset)
        {
            return new(source, data, offset, 2, "Baie", PlaceFieldKind.Item, FirstBerry, FirstBerry + BerryCount - 1);
        }

        public PlaceField Option(int offset, string label, string[] options, PlaceRole role = PlaceRole.None, int min = 0)
        {
            return new(source, data, offset, 1, label, PlaceFieldKind.Option, min, options.Length - 1) { Options = options, Role = role };
        }
    }

    private static string Clean(string s)
    {
        return Regex.Replace(s, @"\{[^}]*\}", "").Replace("\\n", " ").Replace("\n", " ").Trim();
    }

    private static string TextLine(RomProject p, int bank, int line, string fallback)
    {
        try
        {
            return p.GetText(bank).Lines.ElementAtOrDefault(line) is { } s && Clean(s) is { Length: > 0 } c ? c : fallback;
        }
        catch (Exception)
        {
            return fallback;
        }
    }

    // ------------------------------------------------------------------ HGSS: Headbutt

    private static readonly int[] s_headbuttChances = [50, 15, 15, 10, 5, 5];

    /// <summary>
    /// One file per map header: u16 ordinary trees, u16 special trees, then (if there are trees)
    /// 18 slots of 4 bytes (u16 species, u8 min, u8 max) and the tree positions.
    /// </summary>
    private static PlaceTable? Headbutt(RomProject p)
    {
        if (!p.Rom.FileExists(HeadbuttPath))
        {
            return null;
        }

        var narc = Narc.Parse(p.Rom.GetFile(HeadbuttPath));
        List<(int Encounter, int Location)> headers = EncounterLocations.LoadMapHeaders(p, p.GetNarc(GameFile.WildEncounters).Count);
        IReadOnlyList<string> places = EncounterLocations.LoadLocationNames(p);
        var groups = new List<PlaceGroup>();
        for (int i = 0; i < narc.Count; i++)
        {
            if (narc[i].Length < 4 + 18 * 4)
            {
                continue;
            }

            var r = new Reader(p, PlaceSource.Narc(HeadbuttPath, i), narc[i]);
            PlaceSection Section(int table, string title, string note)
            {
                return new(title, note, [.. s_headbuttChances.Select((c, k) =>
                {
                    int o = 4 + (table * 6 + k) * 4;
                    return new PlaceRow($"{c} %", r.Species(o), r.Number(o + 2, 1, "Niv. min", 1, 100, PlaceRole.MinLevel),
                        r.Number(o + 3, 1, "Niv. max", 1, 100, PlaceRole.MaxLevel));
                })]);
            }

            int normal = U16(narc[i], 0);
            int special = U16(narc[i], 2);
            var sections = new List<PlaceSection>();
            if (normal > 0)
            {
                sections.Add(Section(0, "Arbres ordinaires, table A", "Pokémon courants."));
                sections.Add(Section(1, "Arbres ordinaires, table B", "Niveaux un peu plus élevés. Le jeu attribue l'une des tables à chaque arbre."));
            }

            if (special > 0)
            {
                sections.Add(Section(2, "Arbres spéciaux", "Quelques arbres à part, aux Pokémon différents."));
            }

            if (sections.Count == 0)
            {
                continue;
            }

            string name = i < headers.Count && places.ElementAtOrDefault(headers[i].Location) is { Length: > 0 } n ? n : $"Zone {i}";
            groups.Add(new PlaceGroup(name, $"zone {i} · {normal} arbre(s)" + (special > 0 ? $" + {special} spécial(aux)" : ""), sections));
        }

        return new PlaceTable("Coup d'Boule",
            "Pokémon qui tombent des arbres frappés avec Coup d'Boule. Les arbres eux-mêmes ne se déplacent pas ici.",
            PlaceContent.Pokemon, groups);
    }

    // ------------------------------------------------------------------ HGSS: Safari Zone

    private static readonly string[] s_safariMethods = ["Hautes herbes", "Surf", "Canne", "Super Canne", "Méga Canne"];
    private static readonly string[] s_dayTimes = ["Matin", "Jour", "Nuit"];
    private static readonly string[] s_blockTypes = ["(aucun)", "Plaine", "Forêt", "Rochers", "Eau"];

    /// <summary>
    /// 12 sectors. 8-byte header: number of conditional slots for each method. Then, per method:
    /// 3 times of day × 10 (u16 species, u16 level), 3 × n conditional slots, n conditions of 4 bytes
    /// (u8 scenery type, u8 count, twice).
    /// </summary>
    private static PlaceTable? Safari(RomProject p)
    {
        if (!p.Rom.FileExists(SafariPath))
        {
            return null;
        }

        var narc = Narc.Parse(p.Rom.GetFile(SafariPath));
        var groups = new List<PlaceGroup>();
        for (int i = 0; i < narc.Count; i++)
        {
            byte[] d = narc[i];
            if (d.Length < 8 || 8 + Enumerable.Range(0, 5).Sum(m => 3 * 10 * 4 + d[m] * 16) != d.Length)
            {
                return null; // unexpected format
            }

            var r = new Reader(p, PlaceSource.Narc(SafariPath, i), d);
            string area = TextLine(p, SafariNames, i, $"Secteur {i + 1}");
            int at = 8;
            for (int m = 0; m < 5; m++)
            {
                int special = d[m];
                int first = at;
                int conditions = at + 3 * (10 + special) * 4;
                at = conditions + special * 4;
                if (Enumerable.Range(0, 3 * (10 + special)).All(k => U16(d, first + k * 4) == 0))
                {
                    continue; // no water in this sector…
                }

                var sections = new List<PlaceSection>();
                for (int t = 0; t < 3; t++)
                {
                    var rows = new List<PlaceRow>();
                    for (int k = 0; k < 10 + special; k++)
                    {
                        int o = k < 10 ? first + (t * 10 + k) * 4 : first + (30 + t * special + k - 10) * 4;
                        rows.Add(new PlaceRow(k < 10 ? $"n°{k + 1}" : $"Condition {k - 9}", r.Species(o), r.Number(o + 2, 2, "Niveau", 1, 100, PlaceRole.Level)));
                    }

                    sections.Add(new PlaceSection(s_dayTimes[t], null, rows));
                }

                sections.Add(new PlaceSection("Décors demandés",
                    "Chaque Pokémon « Condition » n'apparaît que si le secteur compte assez de décors.",
                    [.. Enumerable.Range(0, special).Select(k => new PlaceRow($"Condition {k + 1}",
                        r.Option(conditions + k * 4, "Décor", s_blockTypes), r.Number(conditions + k * 4 + 1, 1, "Nombre", 0, 255),
                        r.Option(conditions + k * 4 + 2, "et", s_blockTypes), r.Number(conditions + k * 4 + 3, 1, "Nombre", 0, 255)))]));
                groups.Add(new PlaceGroup(area, s_safariMethods[m], sections));
            }
        }

        return new PlaceTable("Parc Safari", "Pokémon de chaque secteur, par méthode et par moment de la journée.", PlaceContent.Pokemon, groups);
    }

    // ------------------------------------------------------------------ HGSS: Bug-Catching Contest

    /// <summary>4 sets × 10 × 8 bytes: u16 species, u8 min, u8 max, u8 draw threshold (100-sided die), u8 points, 2
    /// zero bytes.</summary>
    private static PlaceTable? BugContest(RomProject p)
    {
        const int Sets = 4;
        const int Slots = 10;
        const int Size = 8;
        if (!p.Rom.FileExists(ContestPath) || p.Rom.GetFile(ContestPath) is not { } d || d.Length < Sets * Slots * Size)
        {
            return null;
        }

        var r = new Reader(p, PlaceSource.File(ContestPath), d);
        string[] names = ["Avant le Pokédex National", "Après, mardi", "Après, jeudi", "Après, samedi"];
        return new PlaceTable("Concours de capture",
            "Concours de capture d'insectes du Parc Naturel. Les points comptent dans la note du Pokémon présenté : plus l'espèce est rare, plus elle en donne.",
            PlaceContent.Pokemon,
            [.. names.Select((n, s) => new PlaceGroup(n, "Parc Naturel", [new PlaceSection("Pokémon", null,
                [.. Enumerable.Range(0, Slots).Select(k =>
                {
                    int o = (s * Slots + k) * Size;
                    int chance = (k == 0 ? 100 : d[o - Size + 4]) - d[o + 4];
                    return new PlaceRow($"{chance} %", r.Species(o), r.Number(o + 2, 1, "Niv. min", 1, 100, PlaceRole.MinLevel),
                        r.Number(o + 3, 1, "Niv. max", 1, 100, PlaceRole.MaxLevel), r.Number(o + 5, 1, "Points", 0, 255));
                })])]))]);
    }

    // ------------------------------------------------------------------ HGSS: Pokéwalker

    private const int WalkerCourses = 27;
    private const int WalkerSize = 192;

    /// <summary>
    /// Overlay 112: 27 courses of 192 bytes. u32 watts, u32 image (1 to 8), 6 Pokémon of 20 bytes (u16 species, u16
    /// level, u16 held item, u8 0, u8 gender, 4 × u16 move, u16 steps, u16 %), 10 items (u16 item, u16 steps, u16 %), 4
    /// bytes. </summary>
    private static PlaceTable? Pokewalker(RomProject p)
    {
        if (p.Rom.Arm9Overlays.All(o => o.Id != WalkerOverlay))
        {
            return null;
        }

        byte[] d = p.Rom.GetOverlay(WalkerOverlay);
        int start = FindOnly(d, WalkerCourses * WalkerSize, 4, o =>
            Enumerable.Range(0, WalkerCourses).All(c => IsCourse(d.AsSpan(o + c * WalkerSize, WalkerSize))));
        if (start < 0)
        {
            return null;
        }

        var r = new Reader(p, PlaceSource.Overlay(WalkerOverlay), d);
        var personal = new Lazy<List<PokemonPersonal>>(p.LoadPersonal);
        var learnsets = new Lazy<List<Learnset>>(p.LoadLearnsets);
        (byte, IReadOnlyList<int>) Info(int species, int level)
        {
            return (personal.Value.ElementAtOrDefault(species)?.GenderRatio ?? 127,
                learnsets.Value.FirstOrDefault(l => l.Index == species)?.MovesAtLevel(level) ?? []);
        }

        string[] genders = ["Mâle", "Femelle", "Asexué"];
        return new PlaceTable("Pokéwalker",
            "Parcours du Pokéwalker. Une nouvelle espèce reçoit un sexe possible et les attaques qu'elle connaît à ce niveau. L'émulateur ne gère pas le Pokéwalker : ces données n'ont pas pu être essayées en jeu.",
            PlaceContent.Pokemon,
            [.. Enumerable.Range(0, WalkerCourses).Select(c =>
            {
                int at = start + c * WalkerSize;
                return new PlaceGroup(TextLine(p, WalkerNames, WalkerFirstName + c, $"Parcours {c + 1}"), $"{U32(d, at)} W", [
                    new PlaceSection("Parcours", null, [new PlaceRow("Ouverture", r.Number(at, 4, "Watts demandés", 0, 9_999_999))]),
                    new PlaceSection("Pokémon", "Deux Pokémon par rareté. « Pas » : pas à faire pendant la promenade pour pouvoir le croiser.",
                        [.. Enumerable.Range(0, 6).Select(k =>
                        {
                            int o = at + 8 + k * 20;
                            return new PlaceRow($"Groupe {"ABC"[k / 2]}", r.Species(o), r.Number(o + 2, 2, "Niveau", 1, 100, PlaceRole.Level),
                                r.Option(o + 7, "Sexe", genders, PlaceRole.Gender), r.Item(o + 4, "Objet tenu", 0),
                                r.Move(o + 8, "Attaque 1"), r.Move(o + 10, "Attaque 2"), r.Move(o + 12, "Attaque 3"), r.Move(o + 14, "Attaque 4"),
                                r.Number(o + 16, 2, "Pas", 0, 30_000), r.Number(o + 18, 2, "Chance (%)", 0, 100)) { SpeciesInfo = Info };
                        })]),
                    new PlaceSection("Objets", null,
                        [.. Enumerable.Range(0, 10).Select(k =>
                        {
                            int o = at + 128 + k * 6;
                            return new PlaceRow($"n°{k + 1}", r.Item(o), r.Number(o + 2, 2, "Pas", 0, 30_000), r.Number(o + 4, 2, "Chance (%)", 0, 100));
                        })])]);
            })]);

        static bool IsCourse(ReadOnlySpan<byte> c)
        {
            if (U32(c, 4) is < 1 or > 8)
            {
                return false;
            }

            for (int k = 0; k < 6; k++)
            {
                ReadOnlySpan<byte> m = c.Slice(8 + k * 20, 20);
                if (U16(m, 0) is < 1 or > 493 || U16(m, 2) is < 1 or > 100 || U16(m, 4) > 600 || m[6] != 0 || m[7] > 2 || U16(m, 18) > 100)
                {
                    return false;
                }
            }

            for (int k = 0; k < 10; k++)
            {
                if (U16(c, 128 + k * 6) is < 1 or > 600 || U16(c, 128 + k * 6 + 4) > 100)
                {
                    return false;
                }
            }

            return true;
        }
    }

    // ------------------------------------------------------------------ HGSS: Pokéathlon shop

    /// <summary>
    /// ARM9: lists of (u16 item, u16 points) terminated by 0xFFFF, 0. An array of 14 addresses gives those of the 7
    /// days, before then after the National Pokédex; another array of 4 addresses gives those of the data cards.
    /// </summary>
    private static PlaceTable? AthleteShop(RomProject p)
    {
        byte[] arm9 = p.GetArm9View();
        uint ram = p.Rom.Header.Arm9RamAddress;
        int items = p.ItemNames.Count;

        // Number of prizes in a list, 0 if it is not one.
        int Length(uint address)
        {
            if (address < ram || (address & 1) != 0 || address - ram >= arm9.Length)
            {
                return 0;
            }

            int o = (int)(address - ram);
            for (int n = 0; n <= 12 && o + 4 <= arm9.Length; n++, o += 4)
            {
                if (U16(arm9, o) == 0xFFFF)
                {
                    return U16(arm9, o + 2) == 0 ? n : 0;
                }

                if (U16(arm9, o) is 0 || U16(arm9, o) >= items || U16(arm9, o + 2) is 0 or > 9999)
                {
                    return 0;
                }
            }

            return 0;
        }

        bool Lists(int at, int count, int length)
        {
            return at >= 0 && at + count * 4 <= arm9.Length && Enumerable.Range(0, count).All(k => Length(U32(arm9, at + k * 4)) == length);
        }

        int days = FindOnly(arm9, 14 * 4, 4, o => Lists(o, 7, 6) && Lists(o + 28, 7, 12));
        if (days < 0)
        {
            return null;
        }

        int cards = FindOnly(arm9, 4 * 4, 4, o => (o + 16 <= days || o >= days + 56) && Lists(o, 4, 6) && !Lists(o - 4, 1, 6) && !Lists(o + 16, 1, 6));

        var r = new Reader(p, PlaceSource.Arm9, arm9);
        PlaceSection Section(string title, int pointer)
        {
            uint address = U32(arm9, pointer);
            return new PlaceSection(title, null, [.. Enumerable.Range(0, Length(address)).Select(k =>
            {
                int o = (int)(address - ram) + k * 4;
                return new PlaceRow($"n°{k + 1}", r.Item(o), r.Number(o + 2, 2, "Points", 1, 9999));
            })]);
        }

        string[] week = ["Dimanche", "Lundi", "Mardi", "Mercredi", "Jeudi", "Vendredi", "Samedi"];
        var groups = week.Select((n, k) => new PlaceGroup(n, "Lots du jour",
            [Section("Avant le Pokédex National", days + k * 4), Section("Après le Pokédex National", days + (7 + k) * 4)])).ToList();
        if (cards >= 0)
        {
            groups.Add(new PlaceGroup("Cartes de données", "Quatre séries",
                [.. Enumerable.Range(0, 4).Select(k => Section($"Série {k + 1}", cards + k * 4))]));
        }

        return new PlaceTable("Boutique du Pokéathlon", "Lots échangés contre des points d'athlète, et leur prix.", PlaceContent.Prizes, groups);
    }

    // ------------------------------------------------------------------ Fossils and Game Corner

    /// <summary>7 × (u16 fossil, u16 species), in the ARM9 (DP) or a small overlay (HGSS). Located via the fossils,
    /// which are not editable.</summary>
    private static int FindFossils(byte[] d)
    {
        return FindOnly(d, s_fossilItems.Length * 4, 2, o =>
        {
            for (int k = 0; k < s_fossilItems.Length; k++)
            {
                if (U16(d, o + k * 4) != s_fossilItems[k])
                {
                    return false;
                }
            }

            return true;
        });
    }

    private static PlaceTable? Fossils(RomProject p)
    {
        bool isHgss = p.Game.Family == GameFamily.HeartGoldSoulSilver;
        if (isHgss && p.Rom.Arm9Overlays.All(o => o.Id != HeartGoldFossilOverlay))
        {
            return null;
        }

        byte[] d = isHgss ? p.Rom.GetOverlay(HeartGoldFossilOverlay) : p.GetArm9View();
        int start = FindFossils(d);
        if (start < 0)
        {
            return null;
        }

        var r = new Reader(p, isHgss ? PlaceSource.Overlay(HeartGoldFossilOverlay) : PlaceSource.Arm9, d);
        return new PlaceTable("Fossiles", "Pokémon ranimé à partir de chaque fossile.", PlaceContent.Pokemon,
            [new PlaceGroup("Fossiles", isHgss ? "Musée d'Argenta" : "Musée de Charbourg", [new PlaceSection("Fossiles", null,
                [.. s_fossilItems.Select((item, k) => new PlaceRow(p.ItemNames.ElementAtOrDefault(item) ?? $"Objet {item}", r.Species(start + k * 4 + 2)))])])]);
    }

    /// <summary>DP: 19 × (u16 item, u16 coins), right after the fossil table. The menus read names and prices from this
    /// table.</summary>
    private static PlaceTable? Casino(RomProject p)
    {
        const int Count = 19;
        byte[] arm9 = p.GetArm9View();
        int fossils = FindFossils(arm9);
        int start = fossils + s_fossilItems.Length * 4;
        if (fossils < 0 || start + Count * 4 > arm9.Length)
        {
            return null;
        }

        for (int k = 0; k < Count; k++)
        {
            if (U16(arm9, start + k * 4) is var item && (item == 0 || item >= p.ItemNames.Count) || U16(arm9, start + k * 4 + 2) > 50_000)
            {
                return null;
            }
        }

        var r = new Reader(p, PlaceSource.Arm9, arm9);
        return new PlaceTable("Casino", "Lots de l'échange du Casino de Voilaroc, et leur prix en jetons (50 000 au plus dans la Boîte Jetons).",
            PlaceContent.Prizes,
            [new PlaceGroup("Lots du Casino", "Voilaroc", [new PlaceSection("Lots", null, [.. Enumerable.Range(0, Count).Select(k =>
                new PlaceRow($"n°{k + 1}", r.Item(start + k * 4), r.Number(start + k * 4 + 2, 2, "Jetons", 1, 50_000)))])])]);
    }

    // ------------------------------------------------------------------ DP: Underground

    private const int TreasureSize = 20;
    private const int LastTreasure = 59;

    /// <summary>
    /// Overlay 18 (Platinum: 23): wall objects, 20 bytes each. +0 shape, +4/+6 weights before the National Pokédex
    /// (Diamond/Pearl; in Platinum, odd/even Trainer ID), +8/+10 weights after, +12/+13 size (in half tiles), +14 number. An object can have several rows (orientations).
    /// Located via the sequence of numbers, which are not editable; after 59 come the boulders.
    /// </summary>
    private static PlaceTable? Underground(RomProject p)
    {
        bool isPlatinum = p.Game.Family == GameFamily.Platinum;
        int overlay = isPlatinum ? PlatinumUndergroundOverlay : UndergroundOverlay;
        if (p.Rom.Arm9Overlays.All(o => o.Id != overlay))
        {
            return null;
        }

        byte[] d = p.Rom.GetOverlay(overlay);
        static int Rows(byte[] d, int o)
        {
            int previous = 0;
            int n = 0;
            for (; o + n * TreasureSize + TreasureSize <= d.Length; n++)
            {
                int id = U16(d, o + n * TreasureSize + 14);
                if (id > LastTreasure && previous == LastTreasure)
                {
                    return n;
                }

                if (id != previous && id != previous + 1 && id != previous + 2 || id == 0)
                {
                    return 0;
                }

                previous = id;
            }

            return 0;
        }

        int start = FindOnly(d, TreasureSize * LastTreasure, 4, o => U16(d, o + 14) == 1 && U16(d, o + 34) == 2 && Rows(d, o) > 0);
        if (start < 0)
        {
            return null;
        }

        (int Column, string Label)[] players = isPlatinum
            ? [(0, " (N° impair)"), (2, " (N° pair)")]
            : [(p.Game.Version == GameVersion.Pearl ? 2 : 0, "")];
        var r = new Reader(p, PlaceSource.Overlay(overlay), d);
        var rows = new Dictionary<string, List<PlaceRow>>();
        foreach ((int o, int id) in Enumerable.Range(0, Rows(d, start)).Select(k => start + k * TreasureSize).Select(o => (o, U16(d, o + 14))))
        {
            string kind = id <= 10 ? "Sphères" : id is >= 23 and <= 27 or 36 or 37 ? "Fossiles" : id >= 44 ? "Plaques" : "Pierres et objets";
            if (!rows.TryGetValue(kind, out List<PlaceRow>? list))
            {
                rows[kind] = list = [];
            }

            string name = TextLine(p, isPlatinum ? PlatinumTreasureNames : TreasureNames, id, $"Objet {id}") + (id <= 10 ? id <= 5 ? " (petite)" : " (grande)" : "");
            list.Add(new PlaceRow($"{name} · {d[o + 12] / 2}×{d[o + 13] / 2}", [.. players.SelectMany(player => new[]
            {
                r.Number(o + 4 + player.Column, 2, "Avant le Pokédex National" + player.Label, 0, 999, share: "avant" + player.Label),
                r.Number(o + 8 + player.Column, 2, "Après" + player.Label, 0, 999, share: "après" + player.Label),
            })]));
        }

        return new PlaceTable("Souterrain",
            "Objets trouvés en fouillant les murs. Chaque nombre est un poids : le pourcentage montre la chance de chaque objet. 0 = introuvable. Un même objet peut avoir plusieurs orientations."
                + (isPlatinum ? " Platine a deux listes de chances : la partie utilise l'une ou l'autre selon que le N° de Dresseur est pair ou impair." : ""),
            PlaceContent.Other,
            [.. rows.Select(g => new PlaceGroup(g.Key, $"{g.Value.Count} lignes", [new PlaceSection(g.Key, null, g.Value)]))]);
    }

    // ------------------------------------------------------------------ Helpers

    /// <summary>The only valid position, or -1 if none or several (better to offer nothing than to write in the wrong
    /// place).</summary>
    private static int FindOnly(byte[] d, int size, int step, Func<int, bool> matches)
    {
        int found = -1;
        for (int o = 0; o + size <= d.Length; o += step)
        {
            if (!matches(o))
            {
                continue;
            }

            if (found >= 0)
            {
                return -1;
            }

            found = o;
        }

        return found;
    }
}
