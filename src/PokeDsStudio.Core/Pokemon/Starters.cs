using System.Buffers.Binary;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Scripts;
using PokeDsStudio.Core.Text;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Core.Pokemon;

/// <summary>
/// A starter location.
/// <list type="bullet">
/// <item>Trio (<paramref name="Slot"/> = -1): the 3 consecutive species (u32 in Gen 4, u16 in Gen 5) in
/// the ARM9 (<paramref name="Overlay"/> = null) or an overlay.</item>
/// <item>Single value (<paramref name="Slot"/> = 0..2): one species in a script file
/// (<paramref name="Script"/>), at position <paramref name="Offset"/> (u16) — Gen 5 only.</item>
/// </list>
/// </summary>
public sealed record StarterLocation(int? Overlay, int Offset, int Size = 4, int? Script = null, int Slot = -1)
{
    /// <summary>True if the location holds all three starters, false if it holds a single one.</summary>
    public bool IsTrio
    {
        get
        {
            return Slot < 0;
        }
    }
}

/// <summary>
/// Starters. The three species are stored in several places; they are found by pattern, which
/// works regardless of the language.
/// <list type="bullet">
/// <item>Gen 4: consecutive u32 (starter choice, briefcase/lab…): DP/Pt overlays 63 and 64, HGSS ARM9 and overlay
/// 61.</item>
/// <item>Gen 5: consecutive u16 in the choice screen overlay (BW ov223, B2W2 ov316), plus the scripts:
/// SetVar(variable, starter) before the "give a Pokémon" command (0x10C), and the 0x57 commands that
/// refer to the chosen starter (dialogues, rival…).</item>
/// </list>
/// </summary>
public static class Starters
{
    // Weak table: the cache does not keep the project (and its ROM) alive once it is no longer used.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RomProject, List<StarterLocation>> s_cache = new();

    /// <summary>Returns the National Dex numbers of the original three starters of the game family.</summary>
    public static int[] Originals(GameFamily family)
    {
        return family switch
        {
            GameFamily.DiamondPearl or GameFamily.Platinum => [387, 390, 393],
            GameFamily.HeartGoldSoulSilver => [152, 155, 158],
            _ => [495, 498, 501],
        };
    }

    /// <summary>Returns true if at least one location holding all three starters is found.</summary>
    public static bool IsSupported(RomProject p)
    {
        return FindLocations(p).Any(l => l.IsTrio);
    }

    /// <summary>Locations found (cached: after modification, the original pattern no longer exists).</summary>
    public static IReadOnlyList<StarterLocation> FindLocations(RomProject p)
    {
        lock (s_cache)
        {
            if (s_cache.TryGetValue(p, out List<StarterLocation>? known))
            {
                return known;
            }

            List<StarterLocation> found = Search(p);
            if (!found.Any(l => l.IsTrio) && File.Exists(p.SourcePath))
            {
                // Project opened again (or undo) with other starters: the places come from the original ROM.
                var original = RomProject.FromRom(p.SourcePath, NdsRom.LoadOriginalOf(p.Rom, p.SourcePath));
                found = [.. Search(original).Where(l => IsStillThere(p, original, l))];
            }

            s_cache.AddOrUpdate(p, found);
            return found;
        }
    }

    private static List<StarterLocation> Search(RomProject p)
    {
        var found = new List<StarterLocation>();
        int[] originals = Originals(p.Game.Family);
        int size = p.Game.Generation == 4 ? 4 : 2;
        foreach (int o in FindTrio(p.GetArm9View(), originals, size))
        {
            found.Add(new StarterLocation(null, o, size));
        }

        foreach (OverlayEntry ov in p.Rom.Arm9Overlays)
        {
            foreach (int o in FindTrio(p.Rom.GetOverlay((int)ov.Id), originals, size))
            {
                found.Add(new StarterLocation((int)ov.Id, o, size));
            }
        }

        if (p.Game.Generation == 5 && found.Count > 0)
        {
            found.AddRange(FindScriptLocations(p, originals));
        }

        return found;
    }

    /// <summary>True if a place of the original ROM still holds species in the project: code does not move, and the
    /// command of the script must still be at the same position.</summary>
    private static bool IsStillThere(RomProject p, RomProject original, StarterLocation loc)
    {
        byte[] data = DataOf(p, loc);
        int count = loc.IsTrio ? 3 : 1;
        if (loc.Offset + count * loc.Size > data.Length
            || Enumerable.Range(0, count).Any(i => Read(data, loc.Offset + i * loc.Size, loc.Size) is < 1 or > 649))
        {
            return false;
        }

        if (loc.Script is null)
        {
            return true;
        }

        var table = ScriptCommandTable.For(p.Game.Family);
        ScriptCommand? CommandAt(byte[] script)
        {
            return ScriptFile.Parse(script, table).Commands.FirstOrDefault(c => c.ParamOffsets.Contains(loc.Offset));
        }

        return CommandAt(data) is { } now && now.Opcode == CommandAt(DataOf(original, loc))?.Opcode;
    }

    private static IEnumerable<int> FindTrio(byte[] data, int[] trio, int size)
    {
        uint Read(int o)
        {
            return size == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(o)) : BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(o));
        }

        for (int o = 0; o + 3 * size <= data.Length; o += size)
        {
            if (Read(o) == trio[0] && Read(o + size) == trio[1] && Read(o + 2 * size) == trio[2])
            {
                yield return o;
            }
        }
    }

    /// <summary>
    /// Gen 5: single values in the scripts. Only the files that give a starter are kept
    /// (SetVar(v, starter) followed by 0x10C/0x10E with species v) or that contain 0x57 commands on
    /// the starters.
    /// </summary>
    private static IEnumerable<StarterLocation> FindScriptLocations(RomProject p, int[] originals)
    {
        if (!p.Has(GameFile.Scripts))
        {
            yield break;
        }

        var table = ScriptCommandTable.For(p.Game.Family);
        Narc narc = p.GetNarc(GameFile.Scripts);
        const ushort SetVar = 0x28;
        const ushort StarterRef = 0x57;
        ushort[] gives = [0x10C, 0x10E];
        for (int f = 0; f < narc.Count; f++)
        {
            var s = ScriptFile.Parse(narc[f], table);
            if (s.IsCodeless)
            {
                continue;
            }

            IReadOnlyList<ScriptCommand> cmds = s.Commands;
            var seen = new HashSet<int>();
            for (int i = 0; i < cmds.Count; i++)
            {
                ScriptCommand c = cmds[i];
                if (c.Opcode == StarterRef && c.ParamSizes is [1, 2])
                {
                    int slot = Array.IndexOf(originals, s.ReadParam(c, 1));
                    if (slot >= 0 && seen.Add(c.ParamOffsets[1]))
                    {
                        yield return new StarterLocation(null, c.ParamOffsets[1], 2, f, slot);
                    }
                }
                else if (gives.Contains(c.Opcode) && c.ParamSizes.Length > 1)
                {
                    int species = s.ReadParam(c, 1);
                    if (Array.IndexOf(originals, species) is int direct and >= 0)
                    {
                        if (seen.Add(c.ParamOffsets[1]))
                        {
                            yield return new StarterLocation(null, c.ParamOffsets[1], 2, f, direct);
                        }

                        continue;
                    }

                    if (species < 0x4000)
                    {
                        continue;
                    }

                    for (int k = i - 1; k >= 0 && k >= i - 40; k--)
                    {
                        ScriptCommand sv = cmds[k];
                        if (sv.Opcode != SetVar || sv.ParamSizes is not [2, 2] || s.ReadParam(sv, 0) != species)
                        {
                            continue;
                        }

                        int slot = Array.IndexOf(originals, s.ReadParam(sv, 1));
                        if (slot >= 0 && seen.Add(sv.ParamOffsets[1]))
                        {
                            yield return new StarterLocation(null, sv.ParamOffsets[1], 2, f, slot);
                        }
                    }
                }
            }
        }
    }

    private static byte[] DataOf(RomProject p, StarterLocation loc)
    {
        return loc.Script is { } f ? p.GetNarc(GameFile.Scripts)[f]
            : loc.Overlay is { } ov ? p.Rom.GetOverlay(ov)
            : p.GetArm9View();
    }

    private static int Read(byte[] data, int offset, int size)
    {
        return size == 4
            ? (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset))
            : BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset));
    }

    private static void Write(byte[] data, int offset, int size, int value)
    {
        if (size == 4)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), (uint)value);
        }
        else
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), (ushort)value);
        }
    }

    /// <summary>The 3 current starters (read from the first trio), or null if not supported.</summary>
    public static int[]? Load(RomProject p)
    {
        StarterLocation? loc = FindLocations(p).FirstOrDefault(l => l.IsTrio);
        if (loc is null)
        {
            return null;
        }

        byte[] data = DataOf(p, loc);
        return [.. Enumerable.Range(0, 3).Select(i => Read(data, loc.Offset + i * loc.Size, loc.Size))];
    }

    /// <summary>Writes the 3 starters to all locations (the ARM9 is decompressed along the way).</summary>
    public static void Save(RomProject p, IReadOnlyList<int> species)
    {
        if (species.Count != 3)
        {
            throw new ArgumentException("Il faut exactement 3 starters.", nameof(species));
        }

        IReadOnlyList<StarterLocation> locations = FindLocations(p);
        if (!locations.Any(l => l.IsTrio))
        {
            throw new NotSupportedException("Emplacement des starters introuvable dans ce jeu.");
        }

        foreach (IGrouping<(int? Script, int? Overlay), StarterLocation> group in locations.GroupBy(l => (l.Script, l.Overlay)))
        {
            byte[] data;
            if (group.Key.Script is { } script)
            {
                data = p.GetNarc(GameFile.Scripts)[script];
            }
            else if (group.Key.Overlay is { } ov)
            {
                data = p.Rom.GetOverlay(ov);
            }
            else
            {
                p.Rom.DecompressArm9();
                data = p.Rom.Arm9;
            }

            foreach (StarterLocation loc in group)
            {
                if (loc.IsTrio)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        Write(data, loc.Offset + i * loc.Size, loc.Size, species[i]);
                    }
                }
                else
                {
                    Write(data, loc.Offset, loc.Size, species[loc.Slot]);
                }
            }

            if (group.Key.Script is not null)
            {
                p.MarkDirty(GameFile.Scripts);
            }
            else if (group.Key.Overlay is { } id)
            {
                p.Rom.SetOverlay(id, data);
            }
        }

        if (SelectionGraphicsPath(p.Game.Family) is { } graphics)
        {
            SaveSelectionGraphics(p, graphics, species);
        }
    }

    /// <summary>NARC of the choice screen graphics (96x96 images and palettes of the 3 starters): same structure in BW
    /// and B2W2.</summary>
    private static string? SelectionGraphicsPath(GameFamily family)
    {
        return family switch
        {
            GameFamily.BlackWhite => "a/2/0/5",
            GameFamily.Black2White2 => "a/2/0/2",
            _ => null,
        };
    }

    /// <summary>
    /// Gen 5: the choice screen shows the hovered starter from copies of its sprites (NARC a/2/0/5 in BW, a/2/0/2 in
    /// B2W2: palettes [0], [2], [4] and their darkened versions [1], [3], [5], images [12] to [14]).
    /// The new starter's front sprite and palette are copied there. No effect if the structure differs.
    /// </summary>
    private static void SaveSelectionGraphics(RomProject p, string path, IReadOnlyList<int> species)
    {
        if (!p.Rom.FileExists(path) || !p.Has(GameFile.PokemonSprites))
        {
            return;
        }

        var narc = PokeDsStudio.Nds.Archives.Narc.Parse(p.Rom.GetFile(path));
        Narc sprites = p.GetNarc(GameFile.PokemonSprites);
        if (narc.Count < 15)
        {
            return;
        }

        static byte[] Unpack(byte[] f)
        {
            return f.Length > 4 && f[0] is 0x10 or 0x11 ? PokeDsStudio.Nds.Compression.Lz.Decompress(f) : f;
        }

        static bool Is(byte[] f, string magic)
        {
            return f.Length > 0x30 && System.Text.Encoding.ASCII.GetString(f, 0, 4) == magic;
        }

        for (int i = 0; i < 3; i++)
        {
            int baseIndex = species[i] * 20;
            if (baseIndex + 18 >= sprites.Count)
            {
                continue;
            }

            byte[] image = Unpack(sprites[baseIndex]);
            byte[] palette = Unpack(sprites[baseIndex + 18]);
            byte[] oldImage = narc[12 + i];
            byte[] normal = narc[2 * i];
            byte[] dark = narc[2 * i + 1];
            if (!Is(image, "RGCN") || !Is(oldImage, "RGCN") || image.Length != oldImage.Length
                || !Is(palette, "RLCN") || !Is(normal, "RLCN") || !Is(dark, "RLCN") || palette.Length < 0x28 + 32
                || normal.Length < 0x28 + 32 || dark.Length < 0x28 + 32)
            {
                continue;
            }

            narc[12 + i] = (byte[])image.Clone();
            normal = (byte[])normal.Clone();
            dark = (byte[])dark.Clone();
            for (int c = 0; c < 16; c++)
            {
                ushort color = BinaryPrimitives.ReadUInt16LittleEndian(palette.AsSpan(0x28 + 2 * c));
                BinaryPrimitives.WriteUInt16LittleEndian(normal.AsSpan(0x28 + 2 * c), color);
                // Darkened version (≈ 1/8 of the brightness, like the game's); color 0 is transparency.
                ushort shaded = c == 0 ? color : (ushort)(Dim(color & 31) | Dim((color >> 5) & 31) << 5 | Dim((color >> 10) & 31) << 10);
                BinaryPrimitives.WriteUInt16LittleEndian(dark.AsSpan(0x28 + 2 * c), shaded);
            }

            narc[2 * i] = normal;
            narc[2 * i + 1] = dark;
        }

        p.Rom.SetFile(path, narc.ToBytes());

        static int Dim(int channel)
        {
            return (int)Math.Round(channel * 0.13);
        }
    }

    /// <summary>
    /// Updates the starter introduction texts ("CHIKORITA, the Grass-type Pokémon…",
    /// "Tiny Leaf Pokémon TURTWIG"): in the banks that mention the three original starters, the name,
    /// type and Pokédex category of the old starter are replaced by those of the new one.
    /// Everything comes from the game's banks, so it works in all languages. Returns the number of lines modified.
    /// </summary>
    public static int UpdateTexts(RomProject p, IReadOnlyList<int> oldSpecies, IReadOnlyList<int> newSpecies, IReadOnlyList<PokemonPersonal> personal)
    {
        int speciesCount = GameFiles.SpeciesCount(p.Game);
        string[] names = [.. p.PokemonNames];
        string[] types = [.. p.TypeNames];
        var files = TextTools.TextFiles(p).ToList();

        // "Per species" banks (names, Pokédex categories…): at least one line per species.
        var perSpecies = new List<IReadOnlyList<string>>();
        foreach (GameFile file in files)
        {
            for (int b = 0; b < p.GetNarc(file).Count; b++)
            {
                if (TryText(p, file, b) is { } bank && bank.Count > speciesCount)
                {
                    perSpecies.Add(bank.Lines);
                }
            }
        }

        int changed = UpdateTypeTriplets(p, files, oldSpecies, newSpecies, personal, speciesCount);
        foreach (GameFile file in files)
        {
            for (int b = 0; b < p.GetNarc(file).Count; b++)
            {
                if (TryText(p, file, b) is not { } bank || bank.Count > speciesCount)
                {
                    continue;
                }
                // Starter choice bank: it mentions the three original starters.
                if (!oldSpecies.All(o => bank.Lines.Any(l => Contains(l, names[o]))))
                {
                    continue;
                }

                bool hasBankChanged = false;
                var known = new HashSet<string>(bank.Lines, StringComparer.OrdinalIgnoreCase);
                for (int line = 0; line < bank.Count; line++)
                {
                    string text = bank[line];
                    for (int i = 0; i < 3; i++)
                    {
                        int o = oldSpecies[i];
                        int n = newSpecies[i];
                        if (o == n || !Contains(text, names[o]))
                        {
                            continue;
                        }
                        // Generic list (Dolls, Masks…): the same line exists for other Pokémon.
                        if (IsGenericListLine(bank[line], names[o], names, oldSpecies, known, speciesCount))
                        {
                            continue;
                        }

                        text = ReplaceAdaptingCase(text, names[o], names[n]);
                        // Pokédex category and other texts specific to the species.
                        foreach (IReadOnlyList<string> lines in perSpecies)
                        {
                            if (lines[o].Length >= 4 && !Contains(lines[o], names[o]) && Contains(text, lines[o]))
                            {
                                text = ReplaceAdaptingCase(text, lines[o], lines[n]);
                            }
                        }
                        // Type (first type, as in the original texts).
                        int oldType = personal[o].Type1;
                        int newType = personal[n].Type1;
                        if (oldType != newType && oldType < types.Length && newType < types.Length && Contains(text, types[oldType]))
                        {
                            text = ReplaceAdaptingCase(text, types[oldType], types[newType]);
                        }
                    }

                    if (text != bank[line])
                    {
                        bank[line] = text;
                        hasBankChanged = true;
                        changed++;
                    }
                }

                if (hasBankChanged)
                {
                    p.MarkTextDirty(b, file);
                }
            }
        }

        return changed;
    }

    private static bool IsGenericListLine(string line, string name, string[] names, IReadOnlyList<int> starters,
        HashSet<string> known, int speciesCount)
    {
        int at = line.IndexOf(name, StringComparison.OrdinalIgnoreCase);
        // The name may appear only in the already modified text (a new starter bears the name of an old one):
        // the original line is then not a generic list of this Pokémon.
        if (at < 0)
        {
            return false;
        }

        string before = line[..at];
        string after = line[(at + name.Length)..];
        for (int s = 1; s <= speciesCount && s < names.Length; s++)
        {
            if (!starters.Contains(s) && names[s].Length > 0 && known.Contains(before + names[s] + after))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// "Per type" introductions whose name is a variable (BW: "The Fire-type Pokémon" + name):
    /// three lines of the same bank, identical except for the type, each mentioning the type of an original starter.
    /// Each type is replaced by that of the matching new starter.
    /// </summary>
    private static int UpdateTypeTriplets(RomProject p, List<GameFile> files, IReadOnlyList<int> oldSpecies,
        IReadOnlyList<int> newSpecies, IReadOnlyList<PokemonPersonal> personal, int speciesCount)
    {
        string[] types = [.. p.TypeNames]; // copy: the types bank must never serve as a modified reference
        int[] oldTypes = [.. oldSpecies.Select(o => (int)personal[o].Type1)];
        if (oldTypes.Distinct().Count() != 3 || oldTypes.Any(t => t >= types.Length || types[t].Length < 3))
        {
            return 0;
        }

        int changed = 0;
        foreach (GameFile file in files)
        {
            for (int b = 0; b < p.GetNarc(file).Count; b++)
            {
                if (TryText(p, file, b) is not { } bank || bank.Count > speciesCount)
                {
                    continue;
                }

                var groups = new Dictionary<string, List<(int Line, int Starter)>>();
                for (int line = 0; line < bank.Count; line++)
                {
                    // The name there is a variable ({…}): rules out the list of types, the Ability descriptions…
                    if (!bank[line].Contains('{'))
                    {
                        continue;
                    }
                    // Exactly one of the three original types in the line.
                    var found = Enumerable.Range(0, 3).Where(i => Contains(bank[line], types[oldTypes[i]])).ToList();
                    if (found.Count != 1)
                    {
                        continue;
                    }

                    string key = ReplaceAdaptingCase(bank[line], types[oldTypes[found[0]]], "\0");
                    (groups.TryGetValue(key, out List<(int Line, int Starter)>? g) ? g : groups[key] = []).Add((line, found[0]));
                }
                // A real starter triplet does not exist for the other types (unlike Gems,
                // Plates…: "a Fire Gem" also has its "a Dragon Gem").
                var otherKeys = new HashSet<string>();
                for (int line = 0; line < bank.Count; line++)
                {
                    if (bank[line].Contains('{'))
                    {
                        for (int t = 0; t < types.Length; t++)
                        {
                            if (!oldTypes.Contains(t) && types[t].Length >= 3 && Contains(bank[line], types[t]))
                            {
                                otherKeys.Add(ReplaceAdaptingCase(bank[line], types[t], "\0"));
                            }
                        }
                    }
                }

                bool hasBankChanged = false;
                foreach ((string key, List<(int Line, int Starter)> group) in groups.Where(kv => kv.Value.Count == 3 && !otherKeys.Contains(kv.Key)
                                                                && kv.Value.Select(x => x.Starter).Distinct().Count() == 3))
                {
                    foreach ((int line, int i) in group)
                    {
                        int newType = personal[newSpecies[i]].Type1;
                        if (newType == oldTypes[i] || newType >= types.Length)
                        {
                            continue;
                        }

                        bank[line] = ReplaceAdaptingCase(bank[line], types[oldTypes[i]], types[newType]);
                        hasBankChanged = true;
                        changed++;
                    }
                }

                if (hasBankChanged)
                {
                    p.MarkTextDirty(b, file);
                }
            }
        }

        return changed;
    }

    private static TextBank? TryText(RomProject p, GameFile file, int bank)
    {
        try
        {
            return p.GetText(bank, file);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool Contains(string text, string value)
    {
        return value.Length > 0 && text.Contains(value, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Replaces ignoring case, following the style of the occurrence (UPPERCASE or lowercase).</summary>
    /// <summary>"MR. MIME" → "Mr. Mime", "HO-OH" → "Ho-Oh".</summary>
    private static string TitleCase(string value)
    {
        char[] chars = value.ToLowerInvariant().ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (i == 0 || chars[i - 1] is ' ' or '-' or '.')
            {
                chars[i] = char.ToUpperInvariant(chars[i]);
            }
        }

        return new string(chars);
    }

    internal static string ReplaceAdaptingCase(string text, string oldValue, string newValue)
    {
        var sb = new System.Text.StringBuilder();
        int start = 0;
        while (true)
        {
            int i = text.IndexOf(oldValue, start, StringComparison.OrdinalIgnoreCase);
            if (i < 0)
            {
                break;
            }

            string match = text.Substring(i, oldValue.Length);
            string replacement =
                match.Any(char.IsLetter) && match.Where(char.IsLetter).All(char.IsUpper) ? newValue.ToUpperInvariant()
                : match.Where(char.IsLetter).All(char.IsLower) ? newValue.ToLowerInvariant()
                // "Fire" replaced by a game value in UPPERCASE ("DRAGON"): "Dragon".
                : char.IsUpper(match.FirstOrDefault(char.IsLetter)) && newValue.Any(char.IsLetter)
                && newValue.Where(char.IsLetter).All(char.IsUpper) ? TitleCase(newValue)
                : newValue; // mixed case: the game value is already correctly written
            sb.Append(text, start, i - start).Append(replacement);
            start = i + oldValue.Length;
        }

        sb.Append(text, start, text.Length - start);
        return sb.ToString();
    }
}
