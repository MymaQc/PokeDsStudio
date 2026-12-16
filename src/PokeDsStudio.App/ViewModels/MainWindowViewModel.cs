using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Automation;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Battle;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Graphics;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Core.Reports;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.App.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    [ObservableProperty] private RomProject? _project;
    [ObservableProperty] private string _status = "Ouvrez une ROM Pokémon DS (Gen 4 ou 5) ou un projet PokeDsStudio pour commencer.";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private PokemonEditorViewModel? _pokemonEditor;
    [ObservableProperty] private TextEditorViewModel? _textEditor;
    [ObservableProperty] private RandomizerViewModel? _randomizer;
    [ObservableProperty] private MovesetEditorViewModel? _movesetEditor;
    [ObservableProperty] private EncounterEditorViewModel? _encounterEditor;
    [ObservableProperty] private MoveEditorViewModel? _moveEditor;
    [ObservableProperty] private TrainerEditorViewModel? _trainerEditor;
    [ObservableProperty] private ItemEditorViewModel? _itemEditor;
    [ObservableProperty] private MachineEditorViewModel? _machineEditor;
    [ObservableProperty] private FieldItemEditorViewModel? _fieldItemEditor;
    [ObservableProperty] private ShopEditorViewModel? _shopEditor;
    [ObservableProperty] private StaticEncounterEditorViewModel? _staticEditor;
    [ObservableProperty] private TradeEditorViewModel? _tradeEditor;
    [ObservableProperty] private TutorEditorViewModel? _tutorEditor;
    [ObservableProperty] private FacilitiesViewModel? _facilityEditor;
    [ObservableProperty] private TweaksEditorViewModel? _tweaksEditor;
    [ObservableProperty] private ComparisonViewModel? _comparison;
    [ObservableProperty] private TypeChartEditorViewModel? _typeChartEditor;
    [ObservableProperty] private FileExplorerViewModel? _fileExplorer;
    [ObservableProperty] private MusicEditorViewModel? _musicEditor;
    [ObservableProperty] private ZoneEditorViewModel? _zoneEditor;
    [ObservableProperty] private SpecialPlacesViewModel? _specialPlaces;
    [ObservableProperty] private MapEditorViewModel? _mapEditor;
    [ObservableProperty] private ScriptEditorViewModel? _scriptEditor;
    [ObservableProperty] private AutomationViewModel? _automation;

    /// <summary>Asks the window to show the tab with this title (navigation between tabs).</summary>
    public event Action<string>? TabRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsThemeSystem), nameof(IsThemeLight), nameof(IsThemeDark))]
    private ThemeMode _theme = Preferences.StartupTheme;

    public bool IsThemeSystem
    {
        get
        {
            return Theme == ThemeMode.System;
        }
        set
        {
            if (value)
            {
                Theme = ThemeMode.System;
            }
        }
    }

    public bool IsThemeLight
    {
        get
        {
            return Theme == ThemeMode.Light;
        }
        set
        {
            if (value)
            {
                Theme = ThemeMode.Light;
            }
        }
    }

    public bool IsThemeDark
    {
        get
        {
            return Theme == ThemeMode.Dark;
        }
        set
        {
            if (value)
            {
                Theme = ThemeMode.Dark;
            }
        }
    }

    partial void OnThemeChanged(ThemeMode value)
    {
        Preferences.ApplyTheme(value);
        Preferences.Current.Theme = value;
        Preferences.Current.Save();
    }

    /// <summary>Associated .pdsproj file (null until the project has been saved).</summary>
    [ObservableProperty] private string? _projectPath;
    [ObservableProperty] private string _projectNotes = "";

    private RomHistory? _history;
    private ProjectManifest? _manifest;

    /// <summary>State at the last project save (to know whether changes remain).</summary>
    private RomState? _savedState;

    public bool IsRomLoaded
    {
        get
        {
            return Project is not null;
        }
    }

    public string GameTitle
    {
        get
        {
            return Project?.Game.DisplayName ?? "Aucune ROM chargée";
        }
    }

    public string GameDetails
    {
        get
        {
            return Project is null
                ? ""
                : $"{Project.Game.LanguageName} · code {Project.Game.GameCode} · Génération {Project.Game.Generation} · {Project.Rom.FileCount:N0} fichiers"
                + $" · ROM source : {Path.GetFileName(Project.SourcePath)}";
        }
    }

    /// <summary>Application version (Directory.Build.props), e.g. "0.1.0".</summary>
    public static string AppVersion { get; } =
        typeof(MainWindowViewModel).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";

    public string WindowTitle
    {
        get
        {
            return Project is null
                ? $"PokeDsStudio {AppVersion}"
                : $"PokeDsStudio {AppVersion} — {(ProjectPath is null ? Path.GetFileName(Project.SourcePath) : Path.GetFileName(ProjectPath))}{(HasUnsavedChanges ? " •" : "")}";
        }
    }

    /// <summary>The project differs from its last save (or from the original ROM if it was never saved).</summary>
    public bool HasUnsavedChanges
    {
        get
        {
            return _history is not null && _savedState is not null && !_history.Current.ContentEquals(_savedState);
        }
    }

    public bool CanUndo
    {
        get
        {
            return _history?.CanUndo == true && !IsBusy;
        }
    }

    public bool CanRedo
    {
        get
        {
            return _history?.CanRedo == true && !IsBusy;
        }
    }

    public string UndoTip
    {
        get
        {
            return _history?.UndoLabel is { } l ? $"Annuler : {l} (Ctrl+Z)" : "Rien à annuler";
        }
    }

    public string RedoTip
    {
        get
        {
            return _history?.RedoLabel is { } l ? $"Rétablir : {l} (Ctrl+Y)" : "Rien à rétablir";
        }
    }

    public IReadOnlyList<string> HistoryLabels
    {
        get
        {
            return _history?.Labels ?? [];
        }
    }

    public int HistoryIndex
    {
        get
        {
            return _history?.Index ?? -1;
        }
    }

    public IReadOnlyList<string> Warnings
    {
        get
        {
            return Project is null
                ? []
                : Project.MissingFiles().Select(m => $"Fichier attendu introuvable : {m.File} ({m.Path})")
                    .Concat(Project.TextBankIssues).Concat(_moduleErrors).ToList();
        }
    }

    public static IReadOnlyList<string> SupportedGames { get; } =
    [
        "Pokémon Diamant / Perle",
        "Pokémon Platine",
        "Pokémon Or HeartGold / Argent SoulSilver",
        "Pokémon Noir / Blanc",
        "Pokémon Noir 2 / Blanc 2",
    ];

    /// <summary>
    /// Asks the user where a project's source ROM is (provided by the window).
    /// Parameters: manifest, explanatory message; returns the chosen path or null.
    /// </summary>
    public Func<ProjectManifest, string, Task<string?>>? LocateSourceRom { get; set; }

    partial void OnProjectChanged(RomProject? value)
    {
        OnPropertyChanged(nameof(IsRomLoaded));
        OnPropertyChanged(nameof(GameTitle));
        OnPropertyChanged(nameof(GameDetails));
        OnPropertyChanged(nameof(Warnings));
        RefreshHistory();
    }

    partial void OnProjectPathChanged(string? value)
    {
        OnPropertyChanged(nameof(WindowTitle));
    }

    partial void OnIsBusyChanged(bool value)
    {
        RefreshHistory();
    }

    private void RefreshHistory()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(UndoTip));
        OnPropertyChanged(nameof(RedoTip));
        OnPropertyChanged(nameof(HistoryLabels));
        OnPropertyChanged(nameof(HistoryIndex));
        OnPropertyChanged(nameof(HasUnsavedChanges));
        OnPropertyChanged(nameof(WindowTitle));
    }

    // ------------------------------------------------------------------ Opening

    public async Task OpenRomAsync(string path)
    {
        await RunBusyAsync($"Chargement de {Path.GetFileName(path)}…", async () =>
        {
            RomProject project = await Task.Run(() => RomProject.Open(path));
            await LoadEditorsAsync(project, isNewSource: true);
            ProjectPath = null;
            _manifest = null;
            ProjectNotes = "";
            StartHistory(project, "Ouverture de la ROM");
            Status = $"{project.Game} chargé.";
        }, "Impossible d'ouvrir la ROM");
    }

    public async Task OpenProjectAsync(string path)
    {
        await RunBusyAsync($"Ouverture du projet {Path.GetFileName(path)}…", async () =>
        {
            if (await ReadProjectAsync(path) is not { } opened)
            {
                return;
            }

            (RomProject project, ProjectManifest manifest) = opened;
            await LoadEditorsAsync(project, isNewSource: true);
            ProjectPath = path;
            _manifest = manifest;
            ProjectNotes = manifest.Notes;
            if (manifest.RandomizerSettings is { } json && Randomizer is not null)
            {
                try
                {
                    Randomizer.Load(RandomizerSettings.FromJson(json));
                }
                catch (Exception) { /* settings from another version: ignored*/ }
            }

            StartHistory(project, "Ouverture du projet");
            Status = $"Projet ouvert : {manifest.GameName}, {manifest.ModifiedFileCount} fichier(s) modifié(s).";
        }, "Impossible d'ouvrir le projet");
    }

    /// <summary>Reads a project file, asking for its original ROM if it was moved. Returns null if the user gives
    /// up.</summary>
    private async Task<(RomProject Project, ProjectManifest Manifest)?> ReadProjectAsync(string path)
    {
        string? source = null;
        while (true)
        {
            try
            {
                return await Task.Run(() => ProjectFile.Open(path, source));
            }
            catch (Exception ex) when (ex is SourceRomNotFoundException or SourceRomMismatchException)
            {
                ProjectManifest manifest = ex is SourceRomNotFoundException nf ? nf.Manifest : ((SourceRomMismatchException)ex).Manifest;
                source = LocateSourceRom is null ? null : await LocateSourceRom(manifest, ex.Message);
                if (source is null)
                {
                    Status = ex.Message;
                    return null;
                }
            }
        }
    }

    // ------------------------------------------------------------------ Transfer from another version

    /// <summary>True if a project file was made on a ROM in another language than the open one.</summary>
    public bool IsOtherLanguage(string projectPath)
    {
        try
        {
            return Project is { } project
                && GameDetector.Detect(ProjectFile.ReadManifest(projectPath).GameCode, 0) is { } game
                && game.Language != project.Game.Language;
        }
        catch (Exception)
        {
            return false; // unreadable project: the transfer itself reports it
        }
    }

    /// <summary>
    /// Applies a project made on another version of the game (language, twin version) to the open ROM, as one history
    /// point. Returns the report, or null if nothing was done.
    /// </summary>
    public async Task<TransferReport?> TransferProjectAsync(string path, bool shouldTransferTexts)
    {
        if (Project is not { } project || _history is not { } history)
        {
            return null;
        }

        await CheckpointAsync("Modifications");
        TransferReport? report = null;
        await RunBusyAsync($"Application du projet {Path.GetFileName(path)}…", async () =>
        {
            if (await ReadProjectAsync(path) is not { } opened)
            {
                return;
            }

            if (!ProjectTransfer.IsCompatible(opened.Project.Game, project.Game))
            {
                Status = $"Ce projet est fait pour {opened.Project.Game.DisplayName} : il ne peut pas être appliqué à {project.Game.DisplayName}.";
                return;
            }

            string label = $"Projet {Path.GetFileNameWithoutExtension(path)} ({opened.Project.Game.DisplayName})";
            try
            {
                (RomProject result, TransferReport done) = await Task.Run(() =>
                {
                    (RomProject, TransferReport) applied = ProjectTransfer.Apply(opened.Project, project, shouldTransferTexts);
                    history.Commit(applied.Item1, label);
                    return applied;
                });
                await LoadEditorsAsync(result, isNewSource: false);
                report = done;
                Status = $"Projet appliqué : {done.AppliedCount} changement(s), {done.SkippedCount} à refaire à la main (Ctrl+Z pour annuler).";
            }
            catch (Exception)
            {
                // Nothing half done: back to the state before the transfer.
                await LoadEditorsAsync(await Task.Run(() => history.GoTo(history.Index)), isNewSource: false);
                throw;
            }

            RefreshHistory();
        }, "Le projet n'a pas pu être appliqué");
        return report;
    }

    private void StartHistory(RomProject project, string label)
    {
        // The editors rewrite their data on each validation: start from this "normalized" state.
        ApplyAll();
        _history = new RomHistory(project, label);
        _savedState = _history.Current;
        RefreshHistory();
    }

    /// <summary>Builds all the editors for <paramref name="project"/> (open, undo/redo, randomization).</summary>
    private async Task LoadEditorsAsync(RomProject project, bool isNewSource)
    {
        _moduleErrors.Clear();
        PokemonEditorViewModel? pokemon = project.Has(GameFile.PokemonPersonal)
            ? await Task.Run(() => new PokemonEditorViewModel(project))
            : null;
        TextEditorViewModel? texts = project.Has(GameFile.TextSystem) ? new TextEditorViewModel(project) : null;
        PokemonSprites sprites = pokemon?.Sprites ?? new PokemonSprites(project);
        MovesetEditorViewModel? movesets = await Task.Run(() => TryCreate(() => new MovesetEditorViewModel(project, sprites), "évolutions/capacités"));
        EncounterEditorViewModel? encounters = await Task.Run(() => TryCreate(() => new EncounterEditorViewModel(project, sprites), "rencontres"));
        TrainerEditorViewModel? trainers = await Task.Run(() => TryCreate(() => new TrainerEditorViewModel(project, sprites), "dresseurs"));
        MoveEditorViewModel? moves = await Task.Run(() => TryCreate(() => new MoveEditorViewModel(project), "capacités"));
        ItemEditorViewModel? items = await Task.Run(() => TryCreate(() => new ItemEditorViewModel(project), "objets"));
        MachineEditorViewModel? machines = await Task.Run(() => TryCreate(() => new MachineEditorViewModel(project), "CT/CS"));
        FieldItemEditorViewModel? fieldItems = await Task.Run(() => TryCreate(() => new FieldItemEditorViewModel(project), "objets trouvés"));
        ShopEditorViewModel? shops = await Task.Run(() => TryCreate(() => new ShopEditorViewModel(project), "boutiques"));
        StaticEncounterEditorViewModel? statics = await Task.Run(() => TryCreate(() => new StaticEncounterEditorViewModel(project, sprites), "Pokémon fixes"));
        TradeEditorViewModel? trades = await Task.Run(() => TryCreate(() => new TradeEditorViewModel(project, sprites), "échanges"));
        TutorEditorViewModel? tutors = await Task.Run(() => TryCreate(() => new TutorEditorViewModel(project, sprites), "Donneurs de capacités"));
        FacilitiesViewModel? facility = Core.Facilities.BattleFacility.IsSupported(project)
            ? await Task.Run(() => TryCreate(() => new FacilitiesViewModel(project, sprites), "installations de combat"))
            : null;
        TweaksEditorViewModel? tweaks = await Task.Run(() => TryCreate(() => new TweaksEditorViewModel(project), "retouches"));
        TypeChart? chart = await Task.Run(() => TryCreate<Core.Battle.TypeChart>(() => Core.Battle.TypeChart.Load(project)!, "table des types"));
        TypeChartEditorViewModel? typeChart = TryCreate(() => new TypeChartEditorViewModel(project, chart), "table des types");
        MusicEditorViewModel? music = await Task.Run(() => TryCreate(() => new MusicEditorViewModel(project), "musique"));
        ZoneEditorViewModel? zoneSettings = await Task.Run(() => TryCreate<ZoneEditorViewModel>(
            () => Core.Maps.ZoneSettingsTable.Load(project) is { } table ? new ZoneEditorViewModel(project, table) : null!, "zones"));
        SpecialPlacesViewModel? places = await Task.Run(() => TryCreate<SpecialPlacesViewModel>(
            () => Core.Places.SpecialPlaces.Load(project) is { } data ? new SpecialPlacesViewModel(project, data, sprites) : null!, "lieux spéciaux"));
        // Game without readable maps: tab disabled (null), no error message.
        MapEditorViewModel? maps = await Task.Run(() => TryCreate<MapEditorViewModel>(
            () => Core.Maps.MapWorld.Load(project) is { } world ? new MapEditorViewModel(project, world) : null!, "cartes"));
        if (maps is not null)
        {
            maps.OpenEncounters = ShowEncounterZone;
            maps.OpenScript = ShowScript;
        }

        Project = project;
        PokemonEditor = pokemon;
        TextEditor = texts;
        MovesetEditor = movesets;
        EncounterEditor = encounters;
        MoveEditor = moves;
        TrainerEditor = trainers;
        ItemEditor = items;
        MachineEditor = machines;
        FieldItemEditor = fieldItems;
        ShopEditor = shops;
        StaticEditor = statics;
        TradeEditor = trades;
        TutorEditor = tutors;
        FacilityEditor = facility;
        TweaksEditor = tweaks;
        TypeChartEditor = typeChart;
        MusicEditor = music;
        ZoneEditor = zoneSettings;
        SpecialPlaces = places;
        MapEditor = maps;
        (int File, int Script, int Line)? position = ScriptEditor?.Position;
        ScriptEditor = project.Has(GameFile.Scripts) ? new ScriptEditorViewModel(project) { Apply = () => CheckpointAsync("Modifications : Scripts") } : null;
        if (!isNewSource && position is { } shown)
        {
            ScriptEditor?.Restore(shown);
        }

        Comparison = new ComparisonViewModel(project) { Prepare = () => CheckpointAsync("Modifications") };
        FileExplorer = TryCreate(() => new FileExplorerViewModel(project) { ReplaceFile = ReplaceRomFileAsync }, "fichiers");

        if (isNewSource || Randomizer is null)
        {
            Randomizer = project.Has(GameFile.PokemonPersonal) ? new RandomizerViewModel(project) : null;
            if (Randomizer is not null)
            {
                Randomizer.ApplyToProject = RandomizeProjectAsync;
            }
        }
        else
        {
            Randomizer.Attach(project); // keeps settings and log
        }

        OnPropertyChanged(nameof(Warnings));
    }

    private readonly List<string> _moduleErrors = [];

    /// <summary>A module that cannot read this game is disabled instead of preventing the ROM from opening.</summary>
    private T? TryCreate<T>(Func<T> create, string module) where T : class
    {
        try
        {
            return create();
        }
        catch (Exception ex)
        {
            lock (_moduleErrors)
            {
                _moduleErrors.Add($"Module {module} indisponible : {ex.Message}");
            }

            return null;
        }
    }

    // ------------------------------------------------------------------ History

    /// <summary>Carries the changes of all the editors over into the project.</summary>
    private void ApplyAll()
    {
        PokemonEditor?.ApplyChanges();
        MovesetEditor?.ApplyChanges();
        EncounterEditor?.ApplyChanges();
        MoveEditor?.ApplyChanges();
        TrainerEditor?.ApplyChanges();
        ItemEditor?.ApplyChanges();
        MachineEditor?.ApplyChanges();
        FieldItemEditor?.ApplyChanges();
        ShopEditor?.ApplyChanges();
        StaticEditor?.ApplyChanges();
        TradeEditor?.ApplyChanges();
        // After PokemonEditor: in B2W2, tutor compatibility is in the personal records.
        TutorEditor?.ApplyChanges();
        FacilityEditor?.ApplyChanges();
        TweaksEditor?.ApplyChanges();
        TypeChartEditor?.ApplyChanges();
        MusicEditor?.ApplyChanges();
        ZoneEditor?.ApplyChanges();
        SpecialPlaces?.ApplyChanges();
        MapEditor?.ApplyChanges();
    }

    /// <summary>Opens the Encounters tab on an encounter file (from the Maps tab).</summary>
    private void ShowEncounterZone(int zone)
    {
        if (EncounterEditor is not { } encounters)
        {
            return;
        }

        encounters.Filter = "";
        encounters.Selected = encounters.Zones.FirstOrDefault(z => z.GrottoIndex is null && z.Zone.Index == zone) ?? encounters.Selected;
        TabRequested?.Invoke("Rencontres");
    }

    /// <summary>Opens the Scripts tab on a script (from the Maps tab).</summary>
    private void ShowScript(int file, int script)
    {
        if (ScriptEditor is { } scripts)
        {
            TabRequested?.Invoke("Scripts");
            scripts.Show(file, script);
        }
    }

    /// <summary>Called when the Scripts tab is opened: the script files are only read then.</summary>
    public void ActivateScripts()
    {
        try
        {
            ScriptEditor?.Activate();
        }
        catch (Exception ex)
        {
            Status = $"Scripts illisibles : {ex.Message}";
            ScriptEditor = null;
        }
    }

    /// <summary>
    /// Creates a restore point if something changed since the previous one (tab change,
    /// before undo, save or randomize). Returns true if a point was created.
    /// </summary>
    public async Task<bool> CheckpointAsync(string label)
    {
        if (Project is not { } project || _history is not { } history || IsBusy)
        {
            return false;
        }

        try
        {
            ApplyAll();
            bool areScriptsChanged = ScriptEditor?.ApplyChanges() == true;
            bool wasCreated = await Task.Run(() => history.Commit(project, label));
            RefreshHistory();
            if (areScriptsChanged)
            {
                // The other editors keep the place of the commands they change: read them again.
                await RunBusyAsync("Application des scripts…", async () =>
                {
                    await LoadEditorsAsync(project, isNewSource: false);
                    Status = "Scripts appliqués (Ctrl+Z pour annuler).";
                }, "Échec de la mise à jour des onglets");
            }

            return wasCreated;
        }
        catch (Exception ex)
        {
            Status = $"Point de restauration impossible : {ex.Message}";
            return false;
        }
    }

    public async Task UndoAsync()
    {
        await CheckpointAsync("Modifications");
        if (_history is not { CanUndo: true } history)
        {
            return;
        }

        string label = history.UndoLabel ?? "";
        await GoToAsync(() => history.Undo(), $"Annulé : {label}");
    }

    public async Task RedoAsync()
    {
        await CheckpointAsync("Modifications");
        if (_history is not { CanRedo: true } history)
        {
            return;
        }

        string label = history.RedoLabel ?? "";
        await GoToAsync(() => history.Redo(), $"Rétabli : {label}");
    }

    /// <summary>Goes back to a specific history point.</summary>
    public async Task GoToHistoryAsync(int index)
    {
        await CheckpointAsync("Modifications");
        if (_history is not { } history || index == history.Index || index < 0 || index >= history.Count)
        {
            return;
        }

        await GoToAsync(() => history.GoTo(index), $"Retour à : {history.Labels[index]}");
    }

    private Task GoToAsync(Func<RomProject> restore, string done)
    {
        return RunBusyAsync("Restauration…", async () =>
        {
            RomProject project = await Task.Run(restore);
            await LoadEditorsAsync(project, isNewSource: false);
            Status = done;
        }, "Échec de la restauration");
    }

    // ------------------------------------------------------------------ File explorer

    /// <summary>
    /// Replaces a raw ROM file (file explorer): history point before and after, then
    /// reloads all the tabs on a fresh project (no cached data can overwrite the file).
    /// </summary>
    public async Task ReplaceRomFileAsync(int fileId, byte[] data, string label)
    {
        if (Project is not { } project || _history is not { } history)
        {
            return;
        }

        await CheckpointAsync("Modifications");
        string? path = FileExplorer?.SelectedNode?.Path;
        int member = FileExplorer?.SelectedMember?.Index ?? -1;
        await RunBusyAsync("Remplacement du fichier…", async () =>
        {
            RomProject? fresh = await Task.Run(() =>
            {
                project.Flush();
                project.Rom.SetFile(fileId, data);
                if (!history.Commit(project, label))
                {
                    return null;
                }

                return history.GoTo(history.Index);
            });
            if (fresh is null)
            {
                Status = "Fichier identique : rien n'a changé.";
                return;
            }

            await LoadEditorsAsync(fresh, isNewSource: false);
            RefreshHistory();
            // Find the file again in the new explorer.
            if (FileExplorer is { } explorer && path is not null && explorer.Search(path).FirstOrDefault(n => n.Path == path) is { } node)
            {
                explorer.SelectedNode = node;
                if (member >= 0 && member < explorer.Members.Count)
                {
                    explorer.SelectedMember = explorer.Members[member];
                }
            }

            Status = $"{label} (Ctrl+Z pour annuler).";
        }, "Échec du remplacement");
    }

    // ------------------------------------------------------------------ C# scripts

    /// <summary>Called when the Automatisation tab is opened: the list of scripts is only read then.</summary>
    public void ActivateAutomation()
    {
        if (Automation is null)
        {
            Automation = new AutomationViewModel(RunScriptAsync);
        }
        else if (!Automation.IsRunning)
        {
            Automation.Refresh();
        }
    }

    /// <summary>
    /// Runs a script on a copy of the project: it replaces the project (one history point) only if the script ends
    /// without an error. A script that does not answer to "Arrêter" is left behind with its copy.
    /// </summary>
    private async Task RunScriptAsync(AutomationScript script, AutomationContextFactory context)
    {
        if (Project is not { } project || _history is not { } history)
        {
            throw new InvalidOperationException("Ouvrez d'abord une ROM ou un projet.");
        }

        if (IsBusy)
        {
            throw new InvalidOperationException("Une autre opération est en cours.");
        }

        await CheckpointAsync("Modifications");
        IsBusy = true;
        Status = $"Script « {context.Name} »…";
        try
        {
            RomProject copy = await Task.Run(() => history.GoTo(history.Index));
            Task run = Task.Factory.StartNew(() => script.RunAsync(context.Create(copy)).GetAwaiter().GetResult(),
                CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            await run.WaitAsync(context.Stop);
            List<DiffGroup> changes = await Task.Run(() =>
            {
                history.Commit(copy, $"Script « {context.Name} »");
                return RomDiff.Compare(project, copy);
            });
            await LoadEditorsAsync(copy, isNewSource: false);
            RefreshHistory();
            string summary = changes.Count == 0
                ? "Le script n'a rien changé."
                : "Modifié : " + string.Join(", ", changes.Select(g => $"{g.Name} ({g.Entries.Count})")) + " (Ctrl+Z pour annuler).";
            context.Output(summary);
            Status = $"Script « {context.Name} » terminé. {summary}";
        }
        catch (Exception)
        {
            Status = $"Script « {context.Name} » interrompu : le projet n'a pas changé.";
            throw;
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ------------------------------------------------------------------ Project randomization

    private async Task<RandomizerResult> RandomizeProjectAsync(RandomizerSettings settings)
    {
        if (Project is not { } project || _history is not { } history)
        {
            throw new InvalidOperationException("Aucun projet ouvert.");
        }

        await CheckpointAsync("Modifications");
        IsBusy = true;
        Status = "Randomisation du projet…";
        try
        {
            RandomizerResult result = await Task.Run(() =>
            {
                RandomizerResult r = new Randomizer(RandomizerViewModel.ExtraSteps?.Invoke()) { Prepare = RandomizerViewModel.Prepare }
                    .Run(project, settings);
                history.Commit(project, $"Randomisation (graine {settings.Seed})");
                return r;
            });
            await LoadEditorsAsync(project, isNewSource: false);
            Status = "Projet randomisé (Ctrl+Z pour annuler).";
            return result;
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ------------------------------------------------------------------ Saving and export

    public async Task<bool> SaveProjectAsync(string path)
    {
        if (Project is not { } project)
        {
            return false;
        }

        await CheckpointAsync("Modifications");
        bool isValid = false;
        await RunBusyAsync("Enregistrement du projet…", async () =>
        {
            string? settings = null;
            try
            {
                settings = Randomizer?.Build().ToJson();
            }
            catch (FormatException) { }

            ProjectManifest manifest = await Task.Run(() => ProjectFile.Save(path, project, _manifest, ProjectNotes, settings));
            _manifest = manifest;
            ProjectPath = path;
            _savedState = _history?.Current;
            RefreshHistory();
            Status = $"Projet enregistré : {Path.GetFileName(path)} ({manifest.ModifiedFileCount} fichier(s) modifié(s)).";
            isValid = true;
        }, "Échec de l'enregistrement du projet");
        return isValid;
    }

    /// <summary>Checks the project (after carrying over the editors' changes).</summary>
    public async Task<List<ValidationIssue>> ValidateAsync()
    {
        if (Project is not { } project)
        {
            return [];
        }

        await CheckpointAsync("Modifications");
        Status = "Vérification…";
        List<ValidationIssue> issues = await Task.Run(() => RomValidator.Validate(project));
        int errors = issues.Count(i => i.Severity == ValidationSeverity.Error);
        int warnings = issues.Count(i => i.Severity == ValidationSeverity.Warning);
        Status = errors + warnings == 0 ? "Vérification : aucun problème." : $"Vérification : {errors} erreur(s), {warnings} avertissement(s).";
        return issues;
    }

    public async Task SaveRomAsync(string path)
    {
        if (Project is not { } project)
        {
            return;
        }

        await CheckpointAsync("Modifications");
        await RunBusyAsync("Reconstruction de la ROM…", async () =>
        {
            await Task.Run(() => project.Save(path));
            Status = $"ROM enregistrée : {path}";
        }, "Échec de l'enregistrement");
    }

    /// <summary>
    /// Exports the project to a test ROM (temporary folder, stable name: the emulator's save
    /// is kept from one attempt to the next). Returns its path, or null on failure.
    /// </summary>
    public async Task<string?> ExportTestRomAsync()
    {
        if (Project is not { } project)
        {
            return null;
        }

        await CheckpointAsync("Modifications");
        string dir = Path.Combine(Path.GetTempPath(), "PokeDsStudio", "test");
        string name = Path.GetFileNameWithoutExtension(ProjectPath ?? project.SourcePath);
        string? result = null;
        await RunBusyAsync("Préparation de la ROM de test…", async () =>
        {
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, $"{name} (test).nds");
            try
            {
                await Task.Run(() => project.Save(path));
            }
            catch (IOException)
            {
                // ROM still open in the emulator: create another one next to it.
                path = Path.Combine(dir, $"{name} (test {DateTime.Now:HHmmss}).nds");
                await Task.Run(() => project.Save(path));
            }

            result = path;
            Status = $"ROM de test : {path}";
        }, "Échec de la ROM de test");
        return result;
    }

    public async Task SaveReportAsync(string path)
    {
        if (Project is not { } project)
        {
            return;
        }

        await CheckpointAsync("Modifications");
        await RunBusyAsync("Génération du rapport…", async () =>
        {
            string title = Path.GetFileNameWithoutExtension(ProjectPath ?? project.SourcePath);
            string html = await Task.Run(() => RomReport.Generate(project, new RomReportOptions { Title = title }));
            await File.WriteAllTextAsync(path, html);
            Status = $"Rapport enregistré : {path}";
        }, "Échec du rapport");
    }

    private async Task RunBusyAsync(string message, Func<Task> action, string failure)
    {
        IsBusy = true;
        Status = message;
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            Status = $"{failure} : {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
