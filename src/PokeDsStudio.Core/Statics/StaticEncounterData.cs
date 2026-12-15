using System.Buffers.Binary;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Scripts;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Statics;

/// <summary>
/// Search for static Pokémon (scripted battles, gifts, Eggs) in the event scripts.
/// <para>
/// Each game family has its own "give a Pokémon", "give an Egg" and "scripted
/// battle" commands. The species and level are either hard-coded in the command, or passed through a
/// variable (0x4000+/0x8000+): the previous commands are then scanned backwards for the
/// SetVar(variable, value) that fills it. Starters (chosen elsewhere) are excluded.
/// </para>
/// Modifications are made in place in the script files: no address shift.
/// </summary>
public static class StaticEncounterData
{
    /// <summary>Command that creates a static Pokémon: index of the species / level / form parameters (-1 =
    /// absent).</summary>
    private sealed record Spec(ushort Opcode, StaticKind Kind, int Species, int Level = -1, int Form = -1);

    private static Spec[] SpecsFor(GameFamily family)
    {
        return family switch
        {
            GameFamily.DiamondPearl =>
            [
                new(0x0096, StaticKind.Gift, 0, 1),     // GivePokemon species, level, item, var
                new(0x0097, StaticKind.Egg, 0),         // GiveEgg species, text
                new(0x0124, StaticKind.Battle, 0, 1),   // WildBattle
                new(0x0125, StaticKind.Battle, 0, 1),   // very first battle (Starly)
                new(0x02BD, StaticKind.Battle, 0, 1),   // legendary battle
            ],
            GameFamily.Platinum =>
            [
                new(0x0096, StaticKind.Gift, 0, 1),
                new(0x0097, StaticKind.Egg, 0),
                new(0x0124, StaticKind.Battle, 0, 1),
                new(0x0125, StaticKind.Battle, 0, 1),
                new(0x02BD, StaticKind.Battle, 0, 1),
                new(0x0318, StaticKind.Battle, 0, 1),   // "fateful encounter" battle
                new(0x0319, StaticKind.Battle, 0, 1),   // Giratina (Origin Forme)
            ],
            GameFamily.HeartGoldSoulSilver =>
            [
                new(0x0089, StaticKind.Gift, 0, 1, 3), // GivePokemon species, level, item, form, Ability, var
                new(0x008A, StaticKind.Egg, 0),
                new(0x024D, StaticKind.Battle, 0, 1),   // legendary battle (species, level, shiny)
                new(0x00F9, StaticKind.Battle, 0, 1),   // Team Rocket trap (Electrode…)
                new(0x02AE, StaticKind.Battle, 0, 1),
            ],
            GameFamily.BlackWhite =>
            [
                new(0x010C, StaticKind.Gift, 1, 3, 2), // result var, species, form, level
                new(0x010E, StaticKind.Gift, 1, 3, 2), // extended version (Zorua…)
                new(0x010F, StaticKind.Egg, 1),         // result var, species, ?
                new(0x0178, StaticKind.Battle, 0, 1),   // scripted battle (species, level, var)
            ],
            _ =>
            [
                new(0x010C, StaticKind.Gift, 1, 3, 2),
                new(0x010E, StaticKind.Gift, 1, 3, 2),
                new(0x010F, StaticKind.Egg, 1),
                new(0x02EA, StaticKind.Gift, 1, 2),     // N's Zorua (result var, species, level, ?)
                new(0x0174, StaticKind.Battle, 0, 1),   // in B2W2, 0x178 is a different command
                new(0x0297, StaticKind.Battle, 0, 1, 2), // species, level, form (Black and White Kyurem, shiny Haxorus)
            ],
        };
    }

    /// <summary>
    /// Commands that have no effect on the battle but mention the species: cry and displayed image (index of the
    /// species, gender and form parameters, or -1). They follow the chosen species.
    /// </summary>
    private static (ushort Opcode, int Species, int Gender, int Form)[] CriesFor(GameFamily family)
    {
        return family switch
        {
            GameFamily.DiamondPearl or GameFamily.Platinum => [(0x004C, 0, -1, -1), (0x0208, 0, 1, -1)],
            GameFamily.HeartGoldSoulSilver => [(0x004C, 0, -1, -1), (0x01C4, 0, 1, -1)],
            _ => [(0x00AB, 0, -1, 1)],
        };
    }

    /// <summary>SetVar(variable u16, value u16) command of the family.</summary>
    internal static ushort SetVarOpcode(GameFamily family)
    {
        return family == GameFamily.HeartGoldSoulSilver ? (ushort)0x29 : (ushort)0x28;
    }

    /// <summary>Mascots: when several candidate species exist (choice depending on the version), the one of the version
    /// is shown.</summary>
    private static readonly Dictionary<GameVersion, int> s_versionMascots = new()
    {
        [GameVersion.Diamond] = 483,
        [GameVersion.Pearl] = 484,
        [GameVersion.Platinum] = 487,
        [GameVersion.HeartGold] = 250,
        [GameVersion.SoulSilver] = 249,
        [GameVersion.Black] = 643,
        [GameVersion.White] = 644,
        [GameVersion.Black2] = 644,
        [GameVersion.White2] = 643,
    };

    private const int BacktrackWindow = 40;
    private const int FallbackWindow = 10;

    /// <summary>True if the project has event scripts, so static encounters can be searched.</summary>
    public static bool IsSupported(RomProject p)
    {
        return p.Has(GameFile.Scripts);
    }

    /// <summary>All the static Pokémon found, in script file order.</summary>
    public static List<StaticEncounter> LoadStaticEncounters(this RomProject p)
    {
        var result = new List<StaticEncounter>();
        if (!IsSupported(p))
        {
            return result;
        }

        GameFamily family = p.Game.Family;
        var table = ScriptCommandTable.For(family);
        Dictionary<ushort, Spec> specs = SpecsFor(family).ToDictionary(s => s.Opcode);
        Narc narc = p.GetNarc(GameFile.Scripts);
        int maxSpecies = GameFiles.SpeciesCount(p.Game);
        HashSet<int> starterFiles = StarterScripts(p);
        Dictionary<int, string> locations = ScriptLocations(p, narc.Count);

        var withCries = new List<(int File, ScriptFile Script)>();
        for (int f = 0; f < narc.Count; f++)
        {
            var script = ScriptFile.Parse(narc[f], table);
            if (script.IsCodeless)
            {
                continue;
            }

            withCries.Add((f, script));
            IReadOnlyList<ScriptCommand> commands = script.Commands;
            var merged = new Dictionary<(StaticKind, int, int, int), StaticEncounter>();
            for (int i = 0; i < commands.Count; i++)
            {
                ScriptCommand cmd = commands[i];
                if (!specs.TryGetValue(cmd.Opcode, out Spec? spec) || spec.Species >= cmd.ParamSizes.Length)
                {
                    continue;
                }
                // Starters are given by a separate mechanism (and rewritten by "Starters").
                if (spec.Kind == StaticKind.Gift && starterFiles.Contains(f) && IsVariable(script.ReadParam(cmd, spec.Species)))
                {
                    continue;
                }

                foreach (List<(ScriptValueRef Ref, int Value)> species in ResolveSpecies(p, script, f, commands, i, spec.Species, maxSpecies))
                {
                    int originalSpecies = PickDisplayed(p.Game.Version, species.Select(s => s.Value));
                    List<(ScriptValueRef Ref, int Original)> levels = spec.Level >= 0 && spec.Level < cmd.ParamSizes.Length
                    ? ResolveLevels(p, script, f, commands, i, spec.Level)
                    : [];
                    int form = 0;
                    ScriptValueRef? formRef = null;
                    if (spec.Form >= 0 && spec.Form < cmd.ParamSizes.Length)
                    {
                        int v = script.ReadParam(cmd, spec.Form);
                        if (v is >= 0 and < 32)
                        {
                            form = v;
                            formRef = new ScriptValueRef(f, cmd.ParamOffsets[spec.Form], cmd.ParamSizes[spec.Form]);
                        }
                    }

                    int level = levels.Count > 0 ? levels[0].Original : 0;

                    // Different forms: same gift (Deerling depending on the season), but distinct battles (Black and White
                    // Kyurem).
                    (StaticKind Kind, int OriginalSpecies, int Level, int) key = (spec.Kind, originalSpecies, level, spec.Kind == StaticKind.Battle ? form : 0);
                    if (!merged.TryGetValue(key, out StaticEncounter? enc))
                    {
                        enc = new StaticEncounter
                        {
                            Kind = spec.Kind,
                            ScriptFile = f,
                            Location = locations.GetValueOrDefault(f, ""),
                            OriginalSpecies = originalSpecies,
                            OriginalLevel = level,
                            OriginalForm = form,
                            Species = originalSpecies,
                            Level = level,
                            Form = form,
                        };
                        merged[key] = enc;
                        result.Add(enc);
                    }

                    foreach ((ScriptValueRef r, int _) in species)
                    {
                        if (!enc.SpeciesRefs.Contains(r))
                        {
                            enc.SpeciesRefs.Add(r);
                        }
                    }

                    foreach ((ScriptValueRef Ref, int Original) l in levels)
                    {
                        if (!enc.LevelRefs.Any(x => x.Ref == l.Ref))
                        {
                            enc.LevelRefs.Add(l);
                        }
                    }

                    if (formRef is { } fr && enc.FormRefs.All(x => x.Ref != fr))
                    {
                        enc.FormRefs.Add((fr, form));
                    }
                }
            }

            foreach (StaticEncounter enc in merged.Values)
            {
                LinkCries(enc, f, script, family);
            }
        }
        // Scripts shared by several places (Gen 5): fossils and fake Poké Balls.
        foreach (StaticEncounter e in result.Where(e => e.Location.Length == 0))
        {
            e.Location = e.Kind == StaticKind.Battle ? "Fausse Poké Ball" : "Fossile ranimé";
        }
        // Roamers and Mystery Egg: in the game code.
        foreach (StaticEncounter e in CodeStatics.Load(p))
        {
            var own = result.Where(r => r.CodeSlot < 0 && r.OriginalSpecies == e.OriginalSpecies).Select(r => r.ScriptFile).ToHashSet();
            result.Add(e);
            if (e.Kind == StaticKind.Roaming)
            {
                CodeStatics.LinkScripts(e, withCries, own, family);
            }
        }

        for (int i = 0; i < result.Count; i++)
        {
            result[i].Index = i;
        }

        return result;
    }

    /// <summary>Script files that give the starters (Gen 5).</summary>
    private static HashSet<int> StarterScripts(RomProject p)
    {
        try
        {
            return [.. Starters.FindLocations(p).Where(l => l.Script is not null).Select(l => l.Script!.Value)];
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>Adds the cries and images of this species found in a script file.</summary>
    internal static void LinkCries(StaticEncounter e, int file, ScriptFile script, GameFamily family)
    {
        foreach ((ushort opcode, int species, int gender, int form) in CriesFor(family))
        {
            foreach (ScriptCommand c in script.Commands.Where(c => c.Opcode == opcode && species < c.ParamSizes.Length && script.ReadParam(c, species) == e.OriginalSpecies))
            {
                if (form >= 0 && form < c.ParamSizes.Length)
                {
                    if (script.ReadParam(c, form) != e.OriginalForm)
                    {
                        continue; // cry of another form
                    }

                    e.FormRefs.Add((RefOf(file, c, form), e.OriginalForm));
                }

                if (RefOf(file, c, species) is var r && !e.SpeciesRefs.Contains(r))
                {
                    e.SpeciesRefs.Add(r);
                }

                if (gender >= 0 && gender < c.ParamSizes.Length)
                {
                    e.GenderRefs.Add(RefOf(file, c, gender));
                }
            }
        }
    }

    /// <summary>Writes back the species, level and form of each modified static Pokémon.</summary>
    public static void SaveStaticEncounters(this RomProject p, IEnumerable<StaticEncounter> encounters)
    {
        var all = encounters.ToList();
        var inCode = all.Where(e => e.CodeSlot >= 0 && e.IsModified).ToList();
        CodeStatics.Save(p, inCode);
        encounters = all;
        List<PokemonPersonal>? personal = null;
        Narc narc = p.GetNarc(GameFile.Scripts);
        bool isDirty = false;
        foreach (StaticEncounter e in encounters)
        {
            if (!e.IsModified)
            {
                continue;
            }

            foreach (ScriptValueRef r in e.SpeciesRefs)
            {
                isDirty |= Write(narc, r, e.Species);
            }

            if (e.Level > 0)
            {
                foreach ((ScriptValueRef r, int original) in e.LevelRefs)
                {
                    isDirty |= Write(narc, r, Math.Clamp(original + e.Level - e.OriginalLevel, 1, 100));
                }
            }

            if (e.Species != e.OriginalSpecies || e.Form != e.OriginalForm)
            {
                foreach ((ScriptValueRef r, int _) in e.FormRefs)
                {
                    isDirty |= Write(narc, r, e.Form);
                }
            }
            // Displayed image: a gender the species can have (0 male or genderless, 1 female).
            if (e.GenderRefs.Count > 0 && e.Species != e.OriginalSpecies)
            {
                personal ??= p.LoadPersonal();
                int gender = personal.ElementAtOrDefault(e.Species)?.GenderRatio == 254 ? 1 : 0;
                foreach (ScriptValueRef r in e.GenderRefs)
                {
                    isDirty |= Write(narc, r, gender);
                }
            }
        }

        if (isDirty)
        {
            p.MarkDirty(GameFile.Scripts);
        }
    }

    private static bool Write(Narc narc, ScriptValueRef r, int value)
    {
        byte[] data = narc[r.File];
        Span<byte> span = data.AsSpan(r.Offset, r.Size);
        int old = r.Size switch
        {
            1 => span[0],
            2 => BinaryPrimitives.ReadUInt16LittleEndian(span),
            _ => BinaryPrimitives.ReadInt32LittleEndian(span),
        };
        if (old == value)
        {
            return false;
        }

        switch (r.Size)
        {
            case 1:
            {
                span[0] = (byte)value;
                break;
            }
            case 2:
            {
                BinaryPrimitives.WriteUInt16LittleEndian(span, (ushort)value);
                break;
            }
            default:
            {
                BinaryPrimitives.WriteInt32LittleEndian(span, value);
                break;
            }
        }

        return true;
    }

    // ------------------------------------------------------------------ Value resolution

    internal static bool IsVariable(int value)
    {
        return value >= 0x4000;
    }

    private static ScriptValueRef RefOf(int file, ScriptCommand cmd, int param)
    {
        return new(file, cmd.ParamOffsets[param], cmd.ParamSizes[param]);
    }

    /// <summary>
    /// Location(s) of the species, grouped by Pokémon: the parameter itself; otherwise each value
    /// given to the variable by a nearby SetVar (choice among several Pokémon: one group per species);
    /// otherwise the legendary SetVars just before (variable chosen by version: a single group).
    /// </summary>
    private static List<List<(ScriptValueRef Ref, int Value)>> ResolveSpecies(
        RomProject p, ScriptFile s, int file, IReadOnlyList<ScriptCommand> commands, int index, int param, int maxSpecies)
    {
        ScriptCommand cmd = commands[index];
        int value = s.ReadParam(cmd, param);
        if (!IsVariable(value))
        {
            return value >= 1 && value <= maxSpecies ? [[(RefOf(file, cmd, param), value)]] : [];
        }

        ushort setVar = SetVarOpcode(p.Game.Family);
        // 1) SetVar(variable, species) before the command (several if the player has a choice).
        var direct = new List<(ScriptValueRef Ref, int Value)>();
        for (int k = index - 1; k >= 0 && k >= index - BacktrackWindow; k--)
        {
            ScriptCommand c = commands[k];
            if (c.Opcode == setVar && c.ParamSizes.Length == 2 && s.ReadParam(c, 0) == value)
            {
                int v = s.ReadParam(c, 1);
                if (v >= 1 && v <= maxSpecies)
                {
                    direct.Add((RefOf(file, c, 1), v));
                }
            }
        }

        AddCallSites(p, s, file, commands, index, value, maxSpecies, direct);
        if (direct.Count == 0)
        {
            direct = AssignedAnywhere(p, s, file, commands, value, maxSpecies);
        }

        if (direct.Count > 0)
        {
            // Comparisons of the same variable with the species ("if it is Bulbasaur…"): they must follow, otherwise
            // the script would take another branch.
            foreach (ScriptCommand c in commands.Where(c => c.Opcode == Gen4Compare && p.Game.Generation == 4 && c.ParamSizes.Length == 2 && s.ReadParam(c, 0) == value))
            {
                if (s.ReadParam(c, 1) is var v && direct.Any(d => d.Value == v))
                {
                    direct.Insert(0, (RefOf(file, c, 1), v));
                }
            }
        }

        if (direct.Count > 0)
        {
            return [.. direct.AsEnumerable().Reverse().GroupBy(d => d.Value).Select(g => g.ToList())];
        }

        // 2) Variable computed by a function (e.g. Dialga or Palkia depending on the version): take the sequence
        //    of SetVars of temporary variables just before the last Call that precedes the command.
        ushort call = p.Game.Generation == 4 ? (ushort)0x1A : (ushort)0x04;
        var found = new List<(ScriptValueRef, int)>();
        bool isAfterCall = false;
        for (int k = index - 1; k >= 0 && k >= index - FallbackWindow; k--)
        {
            ScriptCommand c = commands[k];
            if (!isAfterCall)
            {
                isAfterCall = c.Opcode == call;
                continue;
            }

            if (c.Opcode != setVar || c.ParamSizes.Length != 2)
            {
                break;
            }

            int var = s.ReadParam(c, 0);
            int v = s.ReadParam(c, 1);
            if (var is < 0x8000 or >= 0x8100 || v < 1 || v > maxSpecies)
            {
                break;
            }

            found.Add((RefOf(file, c, 1), v));
        }

        found.Reverse();
        // A pair (one species per version) or at least one legendary: otherwise it is not a species.
        if (found.Count < 2 && !found.Any(f => Randomizer.RandomizerContext.IsLegendary(f.Item2)))
        {
            found.Clear();
        }

        return found.Count > 0 ? [found] : [];
    }

    private const ushort Gen4Compare = 0x11;

    /// <summary>
    /// Command in a subroutine called from several places, each of which chose the species just before the call
    /// (Kanto starters given by Prof. Oak in HGSS).
    /// </summary>
    private static void AddCallSites(RomProject p, ScriptFile s, int file, IReadOnlyList<ScriptCommand> commands, int index, int variable,
        int maxSpecies, List<(ScriptValueRef Ref, int Value)> found)
    {
        ushort call = p.Game.Generation == 4 ? (ushort)0x1A : (ushort)0x04;
        ushort setVar = SetVarOpcode(p.Game.Family);
        var table = ScriptCommandTable.For(p.Game.Family);
        int Target(int k)
        {
            return commands[k].ParamOffsets[0] + 4 + s.ReadParam(commands[k], 0);
        }
        // Start of the subroutine: the last address called before the command, with no script end in between.
        int lastEnd = -1;
        for (int k = index - 1; k >= 0 && lastEnd < 0; k--)
        {
            if (table.FlowOf(commands[k].Opcode).Flow == ScriptFlow.End)
            {
                lastEnd = commands[k].Offset;
            }
        }

        List<int> sites = Enumerable.Range(0, commands.Count).Where(k => commands[k].Opcode == call && commands[k].ParamSizes is [4]
            && Target(k) > lastEnd && Target(k) <= commands[index].Offset).GroupBy(Target).OrderByDescending(g => g.Key).FirstOrDefault()?.ToList() ?? [];
        if (sites.Count < 2)
        {
            return;
        }

        foreach (int site in sites)
        {
            for (int k = site - 1; k >= 0 && k >= site - 4; k--)
            {
                if (commands[k].Opcode == setVar && commands[k].ParamSizes.Length == 2 && s.ReadParam(commands[k], 0) == variable
                    && s.ReadParam(commands[k], 1) is var v && v >= 1 && v <= maxSpecies && RefOf(file, commands[k], 1) is var r && found.All(f => f.Ref != r))
                {
                    found.Add((r, v));
                }
            }
        }
    }

    /// <summary>
    /// Species chosen elsewhere in the file (Gen 5 fossils: a subroutine maps each fossil to its Pokémon):
    /// at least three different species given to this temporary variable, and nothing else (0 aside).
    /// </summary>
    private static List<(ScriptValueRef Ref, int Value)> AssignedAnywhere(RomProject p, ScriptFile s, int file,
        IReadOnlyList<ScriptCommand> commands, int variable, int maxSpecies)
    {
        ushort setVar = SetVarOpcode(p.Game.Family);
        if (variable is < 0x8000 or >= 0x8100)
        {
            return [];
        }

        var all = commands.Where(c => c.Opcode == setVar && c.ParamSizes.Length == 2 && s.ReadParam(c, 0) == variable && s.ReadParam(c, 1) != 0)
            .Select(c => (Ref: RefOf(file, c, 1), Value: s.ReadParam(c, 1))).Reverse().ToList();
        return all.Count >= 3 && all.All(a => a.Value <= maxSpecies) && all.Select(a => a.Value).Distinct().Count() >= 3 ? all : [];
    }

    /// <summary>Location(s) of the level, with their original value (several SetVars possible: 45 or 70…).</summary>
    private static List<(ScriptValueRef Ref, int Original)> ResolveLevels(
        RomProject p, ScriptFile s, int file, IReadOnlyList<ScriptCommand> commands, int index, int param)
    {
        ScriptCommand cmd = commands[index];
        int value = s.ReadParam(cmd, param);
        if (!IsVariable(value))
        {
            return value is >= 1 and <= 100 ? [(RefOf(file, cmd, param), value)] : [];
        }

        ushort setVar = SetVarOpcode(p.Game.Family);
        var list = new List<(ScriptValueRef, int)>();
        for (int k = index - 1; k >= 0 && k >= index - BacktrackWindow; k--)
        {
            ScriptCommand c = commands[k];
            if (c.Opcode == setVar && c.ParamSizes.Length == 2 && s.ReadParam(c, 0) == value)
            {
                int v = s.ReadParam(c, 1);
                if (v is >= 1 and <= 100)
                {
                    list.Add((RefOf(file, c, 1), v));
                }
            }
        }

        list.Reverse(); // file order: the first value is used as the reference
        return list;
    }

    private static int PickDisplayed(GameVersion version, IEnumerable<int> candidates)
    {
        var list = candidates.ToList();
        if (list.Count > 1 && s_versionMascots.TryGetValue(version, out int mascot) && list.Contains(mascot))
        {
            return mascot;
        }

        return list[0];
    }

    // ------------------------------------------------------------------ Places

    /// <summary>
    /// Script file → place name, via the map headers: u16 script no. at @4 (DPPt), at @6 (HGSS) in the 24-byte
    /// ARM9 table; at @6 in the 48-byte records in Gen 5.
    /// </summary>
    public static Dictionary<int, string> ScriptLocations(RomProject p, int scriptCount)
    {
        var result = new Dictionary<int, string>();
        try
        {
            IReadOnlyList<string> names = EncounterLocations.LoadLocationNames(p);
            if (names.Count == 0)
            {
                return result;
            }

            foreach ((int script, int loc) in ReadHeaders(p))
            {
                if (script < 0 || script >= scriptCount || loc < 0 || loc >= names.Count || result.ContainsKey(script))
                {
                    continue;
                }

                string name = names[loc].Trim();
                if (name.Length > 0)
                {
                    result[script] = name;
                }
            }
        }
        catch (Exception)
        {
            // Places are optional: we do without them if the table is not found.
        }

        return result;
    }

    private static IEnumerable<(int Script, int Location)> ReadHeaders(RomProject p)
    {
        if (p.Game.Generation == 5)
        {
            byte[] data = Narc.Parse(p.Rom.GetFile("a/0/1/2"))[0];
            for (int o = 0; o + 48 <= data.Length; o += 48)
            {
                yield return (BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(o + 6)), data[o + 26]);
            }

            yield break;
        }

        GameFamily family = p.Game.Family;
        int encounterCount = p.Has(GameFile.WildEncounters) ? p.GetNarc(GameFile.WildEncounters).Count : 0;
        byte[] arm9 = EncounterLocations.DecompressedArm9Copy(p.Rom);
        int start = EncounterLocations.FindGen4HeaderTable(arm9, family, encounterCount, out int count);
        for (int i = 0; i < count; i++)
        {
            int o = start + i * 24;
            yield return family switch
            {
                GameFamily.HeartGoldSoulSilver => (BinaryPrimitives.ReadUInt16LittleEndian(arm9.AsSpan(o + 6)), arm9[o + 18]),
                GameFamily.Platinum => (BinaryPrimitives.ReadUInt16LittleEndian(arm9.AsSpan(o + 4)), arm9[o + 18]),
                _ => (BinaryPrimitives.ReadUInt16LittleEndian(arm9.AsSpan(o + 4)), BinaryPrimitives.ReadUInt16LittleEndian(arm9.AsSpan(o + 18))),
            };
        }
    }
}
