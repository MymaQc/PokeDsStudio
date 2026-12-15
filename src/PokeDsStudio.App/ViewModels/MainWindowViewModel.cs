using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core;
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

    /// <summary>Asks the window to show the tab with this title (navigation between tabs).</summary>
    public event Action<string>? TabRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsThemeSystem), nameof(IsThemeLight), nameof(IsThemeDark))]
    private ThemeMode _theme = Preferences.StartupTheme;

    public bool IsThemeSystem { get => Theme == ThemeMode.System; set { if (value) Theme = ThemeMode.System; } }
    public bool IsThemeLight { get => Theme == ThemeMode.Light; set { if (value) Theme = ThemeMode.Light; } }
    public bool IsThemeDark { get => Theme == ThemeMode.Dark; set { if (value) Theme = ThemeMode.Dark; } }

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

    public bool IsRomLoaded => Project is not null;
    public string GameTitle => Project?.Game.DisplayName ?? "Aucune ROM chargée";
    public string GameDetails => Project is null
        ? ""
        : $"{Project.Game.LanguageName} · code {Project.Game.GameCode} · Génération {Project.Game.Generation} · {Project.Rom.FileCount:N0} fichiers"
          + $" · ROM source : {Path.GetFileName(Project.SourcePath)}";

    /// <summary>Application version (Directory.Build.props), e.g. "0.1.0".</summary>
    public static string AppVersion { get; } =
        typeof(MainWindowViewModel).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";

    public string WindowTitle => Project is null
        ? $"PokeDsStudio {AppVersion}"
        : $"PokeDsStudio {AppVersion} — {(ProjectPath is null ? Path.GetFileName(Project.SourcePath) : Path.GetFileName(ProjectPath))}{(HasUnsavedChanges ? " •" : "")}";

    /// <summary>The project differs from its last save (or from the original ROM if it was never saved).</summary>
    public bool HasUnsavedChanges => _history is not null && _savedState is not null && !_history.Current.ContentEquals(_savedState);

    public bool CanUndo => _history?.CanUndo == true && !IsBusy;
    public bool CanRedo => _history?.CanRedo == true && !IsBusy;
    public string UndoTip => _history?.UndoLabel is { } l ? $"Annuler : {l} (Ctrl+Z)" : "Rien à annuler";
    public string RedoTip => _history?.RedoLabel is { } l ? $"Rétablir : {l} (Ctrl+Y)" : "Rien à rétablir";
    public IReadOnlyList<string> HistoryLabels => _history?.Labels ?? [];
    public int HistoryIndex => _history?.Index ?? -1;

    public IReadOnlyList<string> Warnings => Project is null
        ? []
        : Project.MissingFiles().Select(m => $"Fichier attendu introuvable : {m.File} ({m.Path})")
            .Concat(Project.TextBankIssues).Concat(_moduleErrors).ToList();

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

    partial void OnProjectPathChanged(string? value) => OnPropertyChanged(nameof(WindowTitle));
    partial void OnIsBusyChanged(bool value) => RefreshHistory();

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
        await RunBusy($"Chargement de {Path.GetFileName(path)}…", async () =>
        {
            var project = await Task.Run(() => RomProject.Open(path));
            await LoadEditorsAsync(project, newSource: true);
            ProjectPath = null;
            _manifest = null;
            ProjectNotes = "";
            StartHistory(project, "Ouverture de la ROM");
            Status = $"{project.Game} chargé.";
        }, "Impossible d'ouvrir la ROM");
    }

    public async Task OpenProjectAsync(string path)
    {
        await RunBusy($"Ouverture du projet {Path.GetFileName(path)}…", async () =>
        {
            string? source = null;
            while (true)
            {
                try
                {
                    var (project, manifest) = await Task.Run(() => ProjectFile.Open(path, source));
                    await LoadEditorsAsync(project, newSource: true);
                    ProjectPath = path;
                    _manifest = manifest;
                    ProjectNotes = manifest.Notes;
                    if (manifest.RandomizerSettings is { } json && Randomizer is not null)
                    {
                        try { Randomizer.Load(RandomizerSettings.FromJson(json)); }
                        catch (Exception) { /* settings from another version: ignored*/ }
                    }
                    StartHistory(project, "Ouverture du projet");
                    Status = $"Projet ouvert : {manifest.GameName}, {manifest.ModifiedFileCount} fichier(s) modifié(s).";
                    return;
                }
                catch (Exception ex) when (ex is SourceRomNotFoundException or SourceRomMismatchException)
                {
                    var manifest = ex is SourceRomNotFoundException nf ? nf.Manifest : ((SourceRomMismatchException)ex).Manifest;
                    source = LocateSourceRom is null ? null : await LocateSourceRom(manifest, ex.Message);
                    if (source is null)
                    {
                        Status = ex.Message;
                        return;
                    }
                }
            }
        }, "Impossible d'ouvrir le projet");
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
    private async Task LoadEditorsAsync(RomProject project, bool newSource)
    {
        _moduleErrors.Clear();
        var pokemon = project.Has(GameFile.PokemonPersonal)
            ? await Task.Run(() => new PokemonEditorViewModel(project))
            : null;
        var texts = project.Has(GameFile.TextSystem) ? new TextEditorViewModel(project) : null;
        var sprites = pokemon?.Sprites ?? new PokemonSprites(project);
        var movesets = await Task.Run(() => TryCreate(() => new MovesetEditorViewModel(project, sprites), "évolutions/capacités"));
        var encounters = await Task.Run(() => TryCreate(() => new EncounterEditorViewModel(project, sprites), "rencontres"));
        var trainers = await Task.Run(() => TryCreate(() => new TrainerEditorViewModel(project, sprites), "dresseurs"));
        var moves = await Task.Run(() => TryCreate(() => new MoveEditorViewModel(project), "capacités"));
        var items = await Task.Run(() => TryCreate(() => new ItemEditorViewModel(project), "objets"));
        var machines = await Task.Run(() => TryCreate(() => new MachineEditorViewModel(project), "CT/CS"));
        var fieldItems = await Task.Run(() => TryCreate(() => new FieldItemEditorViewModel(project), "objets trouvés"));
        var shops = await Task.Run(() => TryCreate(() => new ShopEditorViewModel(project), "boutiques"));
        var statics = await Task.Run(() => TryCreate(() => new StaticEncounterEditorViewModel(project, sprites), "Pokémon fixes"));
        var trades = await Task.Run(() => TryCreate(() => new TradeEditorViewModel(project, sprites), "échanges"));
        var tutors = await Task.Run(() => TryCreate(() => new TutorEditorViewModel(project, sprites), "Donneurs de capacités"));
        var facility = Core.Facilities.BattleFacility.IsSupported(project)
            ? await Task.Run(() => TryCreate(() => new FacilitiesViewModel(project, sprites), "installations de combat"))
            : null;
        var tweaks = await Task.Run(() => TryCreate(() => new TweaksEditorViewModel(project), "retouches"));
        var chart = await Task.Run(() => TryCreate<Core.Battle.TypeChart>(() => Core.Battle.TypeChart.Load(project)!, "table des types"));
        var typeChart = TryCreate(() => new TypeChartEditorViewModel(project, chart), "table des types");
        var music = await Task.Run(() => TryCreate(() => new MusicEditorViewModel(project), "musique"));
        var zoneSettings = await Task.Run(() => TryCreate<ZoneEditorViewModel>(
            () => Core.Maps.ZoneSettingsTable.Load(project) is { } table ? new ZoneEditorViewModel(project, table) : null!, "zones"));
        var places = await Task.Run(() => TryCreate<SpecialPlacesViewModel>(
            () => Core.Places.SpecialPlaces.Load(project) is { } data ? new SpecialPlacesViewModel(project, data, sprites) : null!, "lieux spéciaux"));
        // Game without readable maps: tab disabled (null), no error message.
        var maps = await Task.Run(() => TryCreate<MapEditorViewModel>(
            () => Core.Maps.MapWorld.Load(project) is { } world ? new MapEditorViewModel(project, world) : null!, "cartes"));
        if (maps is not null)
            maps.OpenEncounters = ShowEncounterZone;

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
        Comparison = new ComparisonViewModel(project) { Prepare = () => CheckpointAsync("Modifications") };
        FileExplorer = TryCreate(() => new FileExplorerViewModel(project) { ReplaceFile = ReplaceRomFileAsync }, "fichiers");

        if (newSource || Randomizer is null)
        {
            Randomizer = project.Has(GameFile.PokemonPersonal) ? new RandomizerViewModel(project) : null;
            if (Randomizer is not null)
                Randomizer.ApplyToProject = RandomizeProjectAsync;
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
        try { return create(); }
        catch (Exception ex)
        {
            lock (_moduleErrors)
                _moduleErrors.Add($"Module {module} indisponible : {ex.Message}");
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
            return;
        encounters.Filter = "";
        encounters.Selected = encounters.Zones.FirstOrDefault(z => z.GrottoIndex is null && z.Zone.Index == zone) ?? encounters.Selected;
        TabRequested?.Invoke("Rencontres");
    }

    /// <summary>
    /// Creates a restore point if something changed since the previous one (tab change,
    /// before undo, save or randomize). Returns true if a point was created.
    /// </summary>
    public async Task<bool> CheckpointAsync(string label)
    {
        if (Project is not { } project || _history is not { } history || IsBusy)
            return false;
        try
        {
            ApplyAll();
            bool created = await Task.Run(() => history.Commit(project, label));
            RefreshHistory();
            return created;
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
            return;
        string label = history.UndoLabel ?? "";
        await GoToAsync(() => history.Undo(), $"Annulé : {label}");
    }

    public async Task RedoAsync()
    {
        await CheckpointAsync("Modifications");
        if (_history is not { CanRedo: true } history)
            return;
        string label = history.RedoLabel ?? "";
        await GoToAsync(() => history.Redo(), $"Rétabli : {label}");
    }

    /// <summary>Goes back to a specific history point.</summary>
    public async Task GoToHistoryAsync(int index)
    {
        await CheckpointAsync("Modifications");
        if (_history is not { } history || index == history.Index || index < 0 || index >= history.Count)
            return;
        await GoToAsync(() => history.GoTo(index), $"Retour à : {history.Labels[index]}");
    }

    private Task GoToAsync(Func<RomProject> restore, string done) =>
        RunBusy("Restauration…", async () =>
        {
            var project = await Task.Run(restore);
            await LoadEditorsAsync(project, newSource: false);
            Status = done;
        }, "Échec de la restauration");

    // ------------------------------------------------------------------ File explorer

    /// <summary>
    /// Replaces a raw ROM file (file explorer): history point before and after, then
    /// reloads all the tabs on a fresh project (no cached data can overwrite the file).
    /// </summary>
    public async Task ReplaceRomFileAsync(int fileId, byte[] data, string label)
    {
        if (Project is not { } project || _history is not { } history)
            return;
        await CheckpointAsync("Modifications");
        string? path = FileExplorer?.SelectedNode?.Path;
        int member = FileExplorer?.SelectedMember?.Index ?? -1;
        await RunBusy("Remplacement du fichier…", async () =>
        {
            var fresh = await Task.Run(() =>
            {
                project.Flush();
                project.Rom.SetFile(fileId, data);
                if (!history.Commit(project, label))
                    return null;
                return history.GoTo(history.Index);
            });
            if (fresh is null)
            {
                Status = "Fichier identique : rien n'a changé.";
                return;
            }
            await LoadEditorsAsync(fresh, newSource: false);
            RefreshHistory();
            // Find the file again in the new explorer.
            if (FileExplorer is { } explorer && path is not null && explorer.Search(path).FirstOrDefault(n => n.Path == path) is { } node)
            {
                explorer.SelectedNode = node;
                if (member >= 0 && member < explorer.Members.Count)
                    explorer.SelectedMember = explorer.Members[member];
            }
            Status = $"{label} (Ctrl+Z pour annuler).";
        }, "Échec du remplacement");
    }

    // ------------------------------------------------------------------ Project randomization

    private async Task<RandomizerResult> RandomizeProjectAsync(RandomizerSettings settings)
    {
        if (Project is not { } project || _history is not { } history)
            throw new InvalidOperationException("Aucun projet ouvert.");
        await CheckpointAsync("Modifications");
        IsBusy = true;
        Status = "Randomisation du projet…";
        try
        {
            var result = await Task.Run(() =>
            {
                var r = new Randomizer(RandomizerViewModel.ExtraSteps?.Invoke()) { Prepare = RandomizerViewModel.Prepare }
                    .Run(project, settings);
                history.Commit(project, $"Randomisation (graine {settings.Seed})");
                return r;
            });
            await LoadEditorsAsync(project, newSource: false);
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
            return false;
        await CheckpointAsync("Modifications");
        bool ok = false;
        await RunBusy("Enregistrement du projet…", async () =>
        {
            string? settings = null;
            try { settings = Randomizer?.Build().ToJson(); }
            catch (FormatException) { }
            var manifest = await Task.Run(() => ProjectFile.Save(path, project, _manifest, ProjectNotes, settings));
            _manifest = manifest;
            ProjectPath = path;
            _savedState = _history?.Current;
            RefreshHistory();
            Status = $"Projet enregistré : {Path.GetFileName(path)} ({manifest.ModifiedFileCount} fichier(s) modifié(s)).";
            ok = true;
        }, "Échec de l'enregistrement du projet");
        return ok;
    }

    /// <summary>Checks the project (after carrying over the editors' changes).</summary>
    public async Task<List<ValidationIssue>> ValidateAsync()
    {
        if (Project is not { } project)
            return [];
        await CheckpointAsync("Modifications");
        Status = "Vérification…";
        var issues = await Task.Run(() => RomValidator.Validate(project));
        int errors = issues.Count(i => i.Severity == ValidationSeverity.Error);
        int warnings = issues.Count(i => i.Severity == ValidationSeverity.Warning);
        Status = errors + warnings == 0 ? "Vérification : aucun problème." : $"Vérification : {errors} erreur(s), {warnings} avertissement(s).";
        return issues;
    }

    public async Task SaveRomAsync(string path)
    {
        if (Project is not { } project)
            return;
        await CheckpointAsync("Modifications");
        await RunBusy("Reconstruction de la ROM…", async () =>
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
            return null;
        await CheckpointAsync("Modifications");
        var dir = Path.Combine(Path.GetTempPath(), "PokeDsStudio", "test");
        var name = Path.GetFileNameWithoutExtension(ProjectPath ?? project.SourcePath);
        string? result = null;
        await RunBusy("Préparation de la ROM de test…", async () =>
        {
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"{name} (test).nds");
            try { await Task.Run(() => project.Save(path)); }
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
            return;
        await CheckpointAsync("Modifications");
        await RunBusy("Génération du rapport…", async () =>
        {
            var title = Path.GetFileNameWithoutExtension(ProjectPath ?? project.SourcePath);
            var html = await Task.Run(() => RomReport.Generate(project, new RomReportOptions { Title = title }));
            await File.WriteAllTextAsync(path, html);
            Status = $"Rapport enregistré : {path}";
        }, "Échec du rapport");
    }

    private async Task RunBusy(string message, Func<Task> action, string failure)
    {
        IsBusy = true;
        Status = message;
        try { await action(); }
        catch (Exception ex) { Status = $"{failure} : {ex.Message}"; }
        finally { IsBusy = false; }
    }
}
