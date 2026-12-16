using System.Diagnostics;
using System.Text;
using PokeDsStudio.Automation;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Core.Reports;
using PokeDsStudio.Core.Text;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Compression;
using PokeDsStudio.Nds.Patching;
using PokeDsStudio.Nds.Rom;

Console.OutputEncoding = Encoding.UTF8;

if (args.Length < 2)
{
    PrintUsage();
    return 1;
}

try
{
    return args[0].ToLowerInvariant() switch
    {
        "info" => Info(args[1]),
        "ls" => List(args[1], args.Length > 2 ? args[2] : ""),
        "extract" when args.Length >= 4 => Extract(args[1], args[2], args[3]),
        "text" when args.Length >= 3 => DumpText(args[1], int.Parse(args[2]), args.Contains("--story")),
        "pokemon" => DumpPokemon(args[1]),
        "verify" => Verify(args[1]),
        "rebuild" when args.Length >= 3 => Rebuild(args[1], args[2]),
        "randomize" when args.Length >= 3 => Randomize(args[1], args[2], args[3..]),
        "patch-create" when args.Length >= 4 => PatchCreate(args[1], args[2], args[3]),
        "patch-apply" when args.Length >= 4 => PatchApply(args[1], args[2], args[3]),
        "text-search" when args.Length >= 3 => TextSearch(args[1], args[2]),
        "text-export" when args.Length >= 3 => TextExport(args[1], args[2]),
        "text-import" when args.Length >= 4 => TextImport(args[1], args[2], args[3]),
        "validate" => Validate(args[1]),
        "report" when args.Length >= 3 => Report(args[1], args[2]),
        "project-build" when args.Length >= 3 => ProjectBuild(args[1], args[2], args.Length > 3 ? args[3] : null),
        "transfer" when args.Length >= 4 => Transfer(args[1], args[2], args[3], !args.Contains("--no-texts")),
        "run" when args.Length >= 4 => await RunScriptAsync(args[1], args[2], args[3], args[4..]),
        _ => PrintUsage(),
    };
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Erreur : {ex.Message}");
    return 2;
}

static int PrintUsage()
{
    Console.WriteLine("""
        pokeds — outil en ligne de commande de PokeDsStudio

          pokeds info    <rom.nds>                  Infos sur la ROM et le jeu détecté
          pokeds ls      <rom.nds> [dossier]        Liste les fichiers du NitroFS
          pokeds extract <rom.nds> <chemin> <sortie> Extrait un fichier (un NARC est dépaqueté dans un dossier)
          pokeds text    <rom.nds> <banque> [--story] Affiche une banque de texte
          pokeds pokemon <rom.nds>                  Liste les Pokémon et leurs stats de base
          pokeds verify  <rom.nds>                  Vérifie que lecture/écriture sont fidèles (aller-retour)
          pokeds rebuild <rom.nds> <sortie.nds>     Reconstruit la ROM sans modification

          pokeds validate <rom.nds|projet.pdsproj>  Vérifie les données (valeurs invalides, Pokémon inobtenables…)
          pokeds report   <rom.nds|projet.pdsproj> <sortie.html>  Rapport HTML illustré
          pokeds project-build <projet.pdsproj> <sortie.nds> [rom-source.nds]  Reconstruit la ROM d'un projet

          pokeds transfer <projet.pdsproj> <rom.nds> <sortie.nds|sortie.pdsproj> [--no-texts]
                                                    Applique un projet à une autre version du jeu (langue, version jumelle)

          pokeds run <script.csx> <rom.nds|projet.pdsproj> <sortie.nds|sortie.pdsproj> [arguments…]
                                                    Exécute un script C# (n'exécutez que des scripts de confiance)

          pokeds randomize <rom.nds> <sortie.nds> [--settings réglages.json | --code PDS1-… | --preset Nom] [--seed N] [--count N]
                                                    Randomise (journal écrit à côté : sortie.log.md)
          pokeds patch-create <origine.nds> <modifiée.nds> <patch.bps>   Crée un patch BPS à partager
          pokeds patch-apply  <origine.nds> <patch.bps> <sortie.nds>     Applique un patch BPS
          pokeds text-search <rom.nds> <texte>      Cherche un texte dans tout le jeu
          pokeds text-export <rom.nds> <textes.csv> Exporte tous les textes (tableur, traduction)
          pokeds text-import <rom.nds> <textes.csv> <sortie.nds>         Réimporte les textes modifiés
        """);
    return 1;
}

static int Info(string path)
{
    var rom = NdsRom.Load(path);
    NdsHeader h = rom.Header;
    Console.WriteLine($"Titre interne    : {h.Title}");
    Console.WriteLine($"Code du jeu      : {h.GameCode} (éditeur {h.MakerCode}, révision {h.RomVersion})");
    Console.WriteLine($"Unité            : {(h.IsDsiEnhanced ? "NDS + DSi" : "NDS")}");
    Console.WriteLine($"CRC en-tête      : {(h.IsCrcValid ? "valide" : "INVALIDE")}");
    Console.WriteLine($"ARM9             : {rom.Arm9.Length:N0} octets, {(rom.IsArm9Compressed ? "compressé (BLZ)" : "non compressé")}");
    Console.WriteLine($"ARM7             : {rom.Arm7.Length:N0} octets");
    Console.WriteLine($"Overlays ARM9    : {rom.Arm9Overlays.Count} ({rom.Arm9Overlays.Count(o => o.IsCompressed)} compressés)");
    Console.WriteLine($"Fichiers         : {rom.FileCount}");

    GameInfo? game = GameDetector.Detect(h.GameCode, h.RomVersion);
    if (game is null)
    {
        Console.WriteLine("Jeu              : non pris en charge");
        return 0;
    }

    var project = RomProject.Open(path);
    Console.WriteLine($"Jeu              : {game}");
    Console.WriteLine($"Génération       : {game.Generation}");

    var missing = project.MissingFiles().ToList();
    Console.WriteLine();
    Console.WriteLine(missing.Count == 0
        ? "Tous les fichiers attendus sont présents."
        : "Fichiers attendus ABSENTS (table GameFiles à corriger) :");
    foreach ((GameFile file, string p) in missing)
    {
        Console.WriteLine($"  - {file} : {p}");
    }

    if (project.Has(GameFile.TextSystem))
    {
        IReadOnlyList<string> names = project.PokemonNames;
        Console.WriteLine($"Banque des noms  : {project.TextBanks.PokemonNames} → n°1 « {names.ElementAtOrDefault(1)} », n°25 « {names.ElementAtOrDefault(25)} »");
        Console.WriteLine($"Capacité n°1     : {project.MoveNames.ElementAtOrDefault(1)}");
        Console.WriteLine($"Objet n°1        : {project.ItemNames.ElementAtOrDefault(1)}");
        Console.WriteLine($"Talent n°1       : {project.AbilityNames.ElementAtOrDefault(1)}");
        Console.WriteLine($"Type n°0         : {project.TypeNames.ElementAtOrDefault(0)}");
    }

    return 0;
}

static int List(string path, string dir)
{
    var rom = NdsRom.Load(path);
    NitroDirectory root = rom.FileSystem.FindDirectory(dir) ?? throw new DirectoryNotFoundException(dir);
    void Walk(NitroDirectory d, string indent)
    {
        foreach (NitroDirectory sub in d.Directories)
        {
            Console.WriteLine($"{indent}{sub.Name}/");
            Walk(sub, indent + "  ");
        }

        foreach (NitroFile f in d.Files)
        {
            byte[] data = rom.GetFile(f.Id);
            string kind = Narc.IsNarc(data) ? $"NARC, {Narc.Parse(data).Count} fichiers" : $"{data.Length:N0} octets";
            Console.WriteLine($"{indent}{f.Name}  [#{f.Id}, {kind}]");
        }
    }

    Walk(root, "");
    return 0;
}

static int Extract(string path, string inner, string output)
{
    var rom = NdsRom.Load(path);
    byte[] data = rom.GetFile(inner);
    if (!Narc.IsNarc(data))
    {
        File.WriteAllBytes(output, data);
        Console.WriteLine($"Écrit : {output} ({data.Length:N0} octets)");
        return 0;
    }

    var narc = Narc.Parse(data);
    Directory.CreateDirectory(output);
    for (int i = 0; i < narc.Count; i++)
    {
        byte[] file = narc[i];
        bool isCompressed = Lz.LooksCompressed(file);
        File.WriteAllBytes(Path.Combine(output, $"{i:D4}.bin"), file);
        if (isCompressed)
        {
            try
            {
                File.WriteAllBytes(Path.Combine(output, $"{i:D4}.dec.bin"), Lz.Decompress(file));
            }
            catch (InvalidDataException) { /* false positive from the LZ detection*/ }
        }
    }

    Console.WriteLine($"NARC dépaqueté : {narc.Count} fichiers dans {output}");
    return 0;
}

static int DumpText(string path, int bank, bool isStory)
{
    var project = RomProject.Open(path);
    TextBank text = project.GetText(bank, isStory ? GameFile.TextStory : GameFile.TextSystem);
    for (int i = 0; i < text.Count; i++)
    {
        Console.WriteLine($"{i,4}: {text[i]}");
    }

    return 0;
}

static int DumpPokemon(string path)
{
    var project = RomProject.Open(path);
    IReadOnlyList<string> names = project.PokemonNames;
    IReadOnlyList<string> types = project.TypeNames;
    IReadOnlyList<string> abilities = project.AbilityNames;
    foreach (PokemonPersonal p in project.LoadPersonal())
    {
        string name = p.Index < names.Count ? names[p.Index] : $"(forme #{p.Index})";
        string type = types.ElementAtOrDefault(p.Type1) + (p.Type2 != p.Type1 ? "/" + types.ElementAtOrDefault(p.Type2) : "");
        Console.WriteLine($"{p.Index,4} {name,-12} {type,-18} {string.Join('/', p.BaseStats),-24} (total {p.BaseStatTotal}) " +
            $"talents : {abilities.ElementAtOrDefault(p.Abilities[0])}, {abilities.ElementAtOrDefault(p.Abilities[1])}");
    }

    return 0;
}

static int Verify(string path)
{
    var sw = Stopwatch.StartNew();
    byte[] original = File.ReadAllBytes(path);
    var rom = NdsRom.FromBytes(original);
    int errors = 0;

    // 1. Rebuild the ROM, then read it back: all files must be identical.
    var rebuilt = NdsRom.FromBytes(rom.ToBytes());
    for (int i = 0; i < rom.FileCount; i++)
    {
        if (!rom.GetFile(i).AsSpan().SequenceEqual(rebuilt.GetFile(i)))
        {
            Console.WriteLine($"  ✗ fichier #{i} différent après reconstruction");
            errors++;
        }
    }

    Console.WriteLine($"ROM : {rom.FileCount} fichiers relus à l'identique après reconstruction ({(errors == 0 ? "OK" : "ÉCHEC")}).");

    // 2. ARM9: BLZ decompression (if compressed).
    if (rom.IsArm9Compressed)
    {
        int before = rom.Arm9.Length;
        rom.DecompressArm9();
        Console.WriteLine($"ARM9 : décompressé {before:N0} → {rom.Arm9.Length:N0} octets.");
    }

    int overlayErrors = 0;
    foreach (OverlayEntry o in rom.Arm9Overlays.Where(o => o.IsCompressed))
    {
        byte[] dec = rom.GetOverlay((int)o.Id);
        if (dec.Length != o.RamSize)
        {
            Console.WriteLine($"  ✗ overlay {o.Id} : {dec.Length} octets décompressés, {o.RamSize} attendus");
            overlayErrors++;
        }
    }

    Console.WriteLine($"Overlays : {rom.Arm9Overlays.Count(o => o.IsCompressed)} décompressés ({(overlayErrors == 0 ? "OK" : "ÉCHEC")}).");
    errors += overlayErrors;

    // 3. NARC: every rewritten archive must give back the same files.
    int narcCount = 0;
    int narcErrors = 0;
    foreach (NitroFile f in rom.FileSystem.AllFiles)
    {
        byte[] data = rom.GetFile(f.Id);
        if (!Narc.IsNarc(data))
        {
            continue;
        }

        narcCount++;
        var narc = Narc.Parse(data);
        var again = Narc.Parse(narc.ToBytes());
        if (again.Count != narc.Count || Enumerable.Range(0, narc.Count).Any(i => !narc[i].AsSpan().SequenceEqual(again[i])))
        {
            Console.WriteLine($"  ✗ NARC {f.Path}");
            narcErrors++;
        }
    }

    Console.WriteLine($"NARC : {narcCount} archives réécrites ({(narcErrors == 0 ? "OK" : $"{narcErrors} ÉCHECS")}).");
    errors += narcErrors;

    // 4. Texts: decode → encode → decode must be stable.
    GameInfo? game = GameDetector.Detect(rom.Header.GameCode, rom.Header.RomVersion);
    if (game is not null)
    {
        var project = RomProject.Open(path);
        foreach (GameFile file in new[] { GameFile.TextSystem, GameFile.TextStory }.Where(project.Has))
        {
            Narc narc = project.GetNarc(file);
            int textErrors = 0;
            int lines = 0;
            for (int b = 0; b < narc.Count; b++)
            {
                try
                {
                    TextBank bank = project.TextCodec.Decode(narc[b]);
                    TextBank again = project.TextCodec.Decode(project.TextCodec.Encode(bank));
                    lines += bank.Count;
                    if (!bank.Lines.SequenceEqual(again.Lines))
                    {
                        Console.WriteLine($"  ✗ texte {file} banque {b} : aller-retour différent");
                        textErrors++;
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"  ✗ texte {file} banque {b} : {ex.Message}");
                    textErrors++;
                }
            }

            Console.WriteLine($"Textes {file} : {narc.Count} banques, {lines:N0} lignes ({(textErrors == 0 ? "OK" : $"{textErrors} ÉCHECS")}).");
            errors += textErrors;
        }

        if (project.Has(GameFile.PokemonPersonal))
        {
            Narc narc = project.GetNarc(GameFile.PokemonPersonal);
            List<PokemonPersonal> personal = project.LoadPersonal();
            int bad = personal.Count(p => !p.Write().AsSpan().SequenceEqual(narc[p.Index]));
            Console.WriteLine($"Stats Pokémon : {personal.Count} entrées relues/réécrites ({(bad == 0 ? "OK" : $"{bad} ÉCHECS")}).");
            errors += bad;
        }
    }

    Console.WriteLine();
    Console.WriteLine(errors == 0 ? $"✓ Tout est fidèle ({sw.Elapsed.TotalSeconds:F1} s)." : $"✗ {errors} problème(s) détecté(s).");
    return errors == 0 ? 0 : 3;
}

static int Rebuild(string path, string output)
{
    var rom = NdsRom.Load(path);
    rom.Save(output);
    Console.WriteLine($"ROM reconstruite : {output} ({new FileInfo(output).Length:N0} octets, original {new FileInfo(path).Length:N0}).");
    return 0;
}

static int Randomize(string path, string output, string[] options)
{
    var settings = new RandomizerSettings();
    int count = 1;
    for (int i = 0; i < options.Length - 1; i++)
    {
        switch (options[i])
        {
            case "--count":
            {
                count = Math.Clamp(int.Parse(options[++i]), 1, 1000);
                break;
            }
            case "--settings":
            {
                settings = RandomizerSettings.FromJson(File.ReadAllText(options[++i]));
                break;
            }
            case "--code":
            {
                settings = RandomizerSettings.FromShareCode(options[++i]);
                break;
            }
            case "--seed":
            {
                settings = settings with { Seed = long.Parse(options[++i]) };
                break;
            }
            case "--preset":
            {
                string name = options[++i];
                RandomizerPreset preset = RandomizerPresets.All.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException($"Préréglage inconnu : {name}. Disponibles : {string.Join(", ", RandomizerPresets.All.Select(x => x.Name))}");
                settings = RandomizerPresets.Apply(preset, settings.Seed);
                break;
            }
        }
    }
    // Batch randomization: --count N creates N ROMs "sortie 01 (graine …).nds", with seeds derived from the first one.
    long[] seeds = RandomizerSettings.BatchSeeds(settings.Seed, count);
    for (int n = 0; n < count; n++)
    {
        RandomizerSettings s = settings with { Seed = seeds[n] };
        string target = count == 1 ? output
            : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output))!,
                $"{Path.GetFileNameWithoutExtension(output)} {n + 1:00} (graine {seeds[n]}).nds");
        var project = RomProject.Open(path);
        RandomizerResult result = new Randomizer().Run(project, s);
        project.Save(target);
        string logPath = Path.ChangeExtension(target, ".log.md");
        File.WriteAllText(logPath, result.Log.ToString());
        Console.WriteLine($"ROM randomisée : {target}");
        Console.WriteLine($"Journal        : {logPath}");
        Console.WriteLine($"Code de partage: {s.ToShareCode()}");
        foreach (string w in result.Log.Warnings)
        {
            Console.WriteLine($"⚠ {w}");
        }
    }

    return 0;
}

static int PatchCreate(string original, string modified, string output)
{
    byte[] patch = BpsPatch.Create(File.ReadAllBytes(original), File.ReadAllBytes(modified), "PokeDsStudio");
    File.WriteAllBytes(output, patch);
    Console.WriteLine($"Patch créé : {output} ({patch.Length:N0} octets)");
    return 0;
}

static int PatchApply(string original, string patchPath, string output)
{
    File.WriteAllBytes(output, BpsPatch.Apply(File.ReadAllBytes(original), File.ReadAllBytes(patchPath)));
    Console.WriteLine($"ROM patchée : {output}");
    return 0;
}

static int TextSearch(string path, string query)
{
    var project = RomProject.Open(path);
    int n = 0;
    foreach (TextHit hit in TextTools.Search(project, query))
    {
        Console.WriteLine($"{(hit.File == GameFile.TextStory ? "dialogues" : "système")} {hit.Bank}:{hit.Line}  {hit.Text}");
        n++;
    }

    Console.WriteLine($"{n} résultat(s).");
    return 0;
}

static int TextExport(string path, string csv)
{
    TextTools.ExportCsv(RomProject.Open(path), csv);
    Console.WriteLine($"Textes exportés : {csv}");
    return 0;
}

static int TextImport(string path, string csv, string output)
{
    var project = RomProject.Open(path);
    int changed = TextTools.ImportCsv(project, csv);
    project.Save(output);
    Console.WriteLine($"{changed} ligne(s) modifiée(s) → {output}");
    return 0;
}

// Opens a ROM or a .pdsproj project.
static RomProject OpenAny(string path)
{
    return path.EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase) ? ProjectFile.Open(path).Project : RomProject.Open(path);
}

static int Validate(string path)
{
    List<ValidationIssue> issues = RomValidator.Validate(OpenAny(path));
    foreach (ValidationIssue i in issues)
    {
        Console.WriteLine(i);
    }

    int errors = issues.Count(i => i.Severity == ValidationSeverity.Error);
    Console.WriteLine($"{errors} erreur(s), {issues.Count(i => i.Severity == ValidationSeverity.Warning)} avertissement(s).");
    return errors > 0 ? 3 : 0;
}

static int Report(string path, string output)
{
    RomProject project = OpenAny(path);
    File.WriteAllText(output, RomReport.Generate(project, new RomReportOptions { Title = Path.GetFileNameWithoutExtension(path) }));
    Console.WriteLine($"Rapport : {output}");
    return 0;
}

static async Task<int> RunScriptAsync(string scriptPath, string input, string output, string[] arguments)
{
    string name = Path.GetFileName(scriptPath);
    (AutomationScript? script, IReadOnlyList<ScriptProblem> problems) = AutomationScript.Compile(File.ReadAllText(scriptPath), name);
    foreach (ScriptProblem problem in problems)
    {
        Console.Error.WriteLine(problem);
    }

    if (script is null)
    {
        return 2;
    }

    RomProject project = OpenAny(input);
    try
    {
        await script.RunAsync(new AutomationContext(project, Console.WriteLine, arguments));
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"{name}{(script.LineOf(ex) is { } line ? $", ligne {line}" : "")} : {ex.Message}");
        return 2;
    }

    SaveAny(project, output);
    Console.WriteLine($"Script exécuté sur {project.Game.DisplayName} : {output}");
    return 0;
}

static void SaveAny(RomProject project, string output)
{
    if (output.EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase))
    {
        ProjectFile.Save(output, project);
    }
    else
    {
        project.Save(output);
    }
}

static int Transfer(string projectPath, string target, string output, bool shouldTransferTexts)
{
    (RomProject source, _) = ProjectFile.Open(projectPath);
    (RomProject project, TransferReport report) = ProjectTransfer.Apply(source, RomProject.Open(target), shouldTransferTexts);
    foreach (string line in report.Describe())
    {
        Console.WriteLine(line);
    }

    SaveAny(project, output);
    Console.WriteLine($"{report.AppliedCount} changement(s) appliqué(s) à {project.Game.DisplayName}, {report.SkippedCount} à refaire à la main : {output}");
    return report.SkippedCount > 0 ? 3 : 0;
}

static int ProjectBuild(string projectPath, string output, string? source)
{
    (RomProject project, ProjectManifest manifest) = ProjectFile.Open(projectPath, source);
    project.Save(output);
    Console.WriteLine($"ROM reconstruite depuis le projet ({manifest.GameName}, {manifest.ModifiedFileCount} fichier(s) modifié(s)) : {output}");
    return 0;
}
