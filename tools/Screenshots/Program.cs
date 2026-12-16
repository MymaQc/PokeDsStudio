// Captures each PokeDsStudio tab as a PNG, with no visible window and without stealing focus.
// Usage: pokeds-screenshots <rom.nds> <output-folder> [width] [height]
// POKEDS_TABS="Retouches,Cartes": only those tabs (lighter).
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using PokeDsStudio.App;
using PokeDsStudio.App.ViewModels;
using PokeDsStudio.App.Views;
using PokeDsStudio.Core.Battle;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Core.Trainers;
using PokeDsStudio.Nds.Graphics;

Console.OutputEncoding = System.Text.Encoding.UTF8;
if (args.Length < 2)
{
    Console.WriteLine("Usage: pokeds-screenshots <rom.nds> <output-folder> [width] [height]");
    return 1;
}

string rom = args[0];
string outDir = args[1];

// The preferences and the scripts of the user are neither read nor changed.
string sandbox = Path.Combine(Path.GetTempPath(), "PokeDsStudio-checks");
if (Directory.Exists(sandbox))
{
    Directory.Delete(sandbox, recursive: true);
}

Directory.CreateDirectory(sandbox);
Environment.SetEnvironmentVariable("POKEDS_PREFERENCES", Path.Combine(sandbox, "preferences.json"));
Environment.SetEnvironmentVariable("POKEDS_SCRIPTS_DIR", Path.Combine(sandbox, "scripts"));
int width = args.Length > 2 ? int.Parse(args[2]) : 1280;
int height = args.Length > 3 ? int.Parse(args[3]) : 800;
Directory.CreateDirectory(outDir);

AppBuilder.Configure<App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont()
    .SetupWithoutStarting();
SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext());

void Pump(int ms = 200)
{
    DateTime end = DateTime.UtcNow.AddMilliseconds(ms);
    while (DateTime.UtcNow < end)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(10);
    }
}

void Wait(Task task)
{
    while (!task.IsCompleted)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(10);
    }

    task.GetAwaiter().GetResult();
}

var vm = new MainWindowViewModel();
var window = new MainWindow { DataContext = vm, Width = width, Height = height };
window.Show();

if (Environment.GetEnvironmentVariable("POKEDS_SCENARIO") == "1")
{
    return Scenario.Run(vm, window, rom, outDir, Wait, Pump);
}

Wait(vm.OpenRomAsync(rom));
Console.WriteLine(vm.Status);
Pump();

TabControl tabs = window.GetVisualDescendantsOfType<TabControl>().First();
string[]? only = Environment.GetEnvironmentVariable("POKEDS_TABS")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
bool Wanted(string header)
{
    return only is null || only.Contains(header, StringComparer.OrdinalIgnoreCase);
}

for (int i = 0; i < tabs.ItemCount; i++)
{
    if (tabs.Items[i] is not TabItem { IsEnabled: true } item || !Wanted($"{item.Header}"))
    {
        continue;
    }

    tabs.SelectedIndex = i;
    Pump(600);
    WriteableBitmap? frame = window.CaptureRenderedFrame();
    string name = $"{i:00}-{item.Header}".Replace(' ', '_').Replace('/', '-');
    string path = Path.Combine(outDir, name + ".png");
    frame?.Save(path);
    Console.WriteLine(path);

    // Inner tabs (Tutors, Facilities…): one more screenshot per inner tab.
    if (item.Content is Avalonia.Visual content && content.GetVisualDescendantsOfType<TabControl>().FirstOrDefault() is { } inner)
    {
        for (int k = 1; k < inner.ItemCount; k++)
        {
            // Tab written in the view, or "Special Places" table (tabs created from the data).
            string? header = inner.Items[k] switch
            {
                TabItem { IsEnabled: true, IsVisible: true } t => t.Header?.ToString(),
                PlaceTableViewModel t => t.Name,
                _ => null,
            };
            if (header is null)
            {
                continue;
            }

            inner.SelectedIndex = k;
            Pump(600);
            string innerPath = Path.Combine(outDir, $"{name}-{k}-{header}".Replace(' ', '_').Replace('/', '-') + ".png");
            window.CaptureRenderedFrame()?.Save(innerPath);
            Console.WriteLine(innerPath);
        }

        inner.SelectedIndex = 0;
    }
}

// Maps tab: a selected event, then a warp's destination, then the dark theme.
if (vm.MapEditor is { } maps && Wanted("Cartes"))
{
    for (int i = 0; i < tabs.ItemCount; i++)
    {
        if (tabs.Items[i] is TabItem { Header: "Cartes" })
        {
            tabs.SelectedIndex = i;
        }
    }

    maps.SelectedMarker = maps.Markers.FirstOrDefault(m => m.IsVisible && m.Kind == MapMarkerViewModel.Category.Npc)
        ?? maps.Markers.FirstOrDefault(m => m.IsVisible);
    Pump(600);
    SaveFrame("cartes-selection");
    if (maps.Markers.FirstOrDefault(m => m.IsVisible && m.IsWarp && m.CanGoToDestination) is { } warp)
    {
        maps.SelectedMarker = warp;
        warp.GoToDestination();
        Pump(600);
        SaveFrame("cartes-destination");
    }

    Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
    Pump(600);
    SaveFrame("cartes-sombre");
    Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Default;
}
// Pokémon tab: three-way comparison, in the light theme with hover, then in the dark theme.
if (vm.PokemonEditor is { } pokemonTab && Wanted("Pokémon"))
{
    for (int i = 0; i < tabs.ItemCount; i++)
    {
        if (tabs.Items[i] is TabItem { Header: "Pokémon" })
        {
            tabs.SelectedIndex = i;
        }
    }

    pokemonTab.ShowCompare = true;
    pokemonTab.CompareSlots[0].Index = 6;
    pokemonTab.CompareSlots[1].Index = 130;
    pokemonTab.CompareSlots[2].Index = 248;
    Pump(600);
    if (window.GetVisualDescendantsOfType<StatChart>().FirstOrDefault() is { } stats
        && stats.TranslatePoint(new Point(stats.Bounds.Width / 2, 60), window) is { } over)
    {
        window.MouseMove(over);
    }

    Pump(300);
    SaveFrame("pokemon-comparaison");
    Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
    Pump(600);
    SaveFrame("pokemon-comparaison-sombre");
    Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Default;
    pokemonTab.ShowCompare = false;
}
// Trainers tab: progression alert and expanded sprite.
if (vm.TrainerEditor is { } spriteTab && Wanted("Dresseurs"))
{
    for (int i = 0; i < tabs.ItemCount; i++)
    {
        if (tabs.Items[i] is TabItem { Header: "Dresseurs" })
        {
            tabs.SelectedIndex = i;
        }
    }

    Wait(spriteTab.LoadProgressionAsync());
    Pump(3000);
    spriteTab.Selected!.Team[0].Level = 90;
    if (window.GetVisualDescendantsOfType<Expander>().FirstOrDefault() is { } expander)
    {
        expander.IsExpanded = true;
    }

    Pump(900);
    SaveFrame("dresseurs-alerte-sprite");
    spriteTab.IsSpriteBack = true;
    spriteTab.IsAlertFilterOn = true;
    Pump(900);
    SaveFrame("dresseurs-dos");
    spriteTab.IsSpriteBack = false;
    spriteTab.IsAlertFilterOn = false;
}
// Trainers tab: difficulty curve with adjustment preview and hover, in the light theme then the dark theme.
if (vm.TrainerEditor is { } trainerTab && Wanted("Dresseurs"))
{
    for (int i = 0; i < tabs.ItemCount; i++)
    {
        if (tabs.Items[i] is TabItem { Header: "Dresseurs" })
        {
            tabs.SelectedIndex = i;
        }
    }

    trainerTab.ShowCurve = true;
    trainerTab.CurveEndPercent = 130;
    Pump(600);
    if (window.GetVisualDescendantsOfType<DifficultyChart>().FirstOrDefault() is { } chart
        && chart.TranslatePoint(new Point(chart.Bounds.Width / 2, 80), window) is { } at)
    {
        window.MouseMove(at);
    }

    Pump(300);
    SaveFrame("dresseurs-courbe");
    Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
    Pump(600);
    SaveFrame("dresseurs-courbe-sombre");
    Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Default;
}
// Scripts tab: a message, a movement, a new event, then a locked file, the last ones in the dark theme.
if (vm.ScriptEditor is { } scripts && Wanted("Scripts"))
{
    for (int i = 0; i < tabs.ItemCount; i++)
    {
        if (tabs.Items[i] is TabItem { Header: "Scripts" })
        {
            tabs.SelectedIndex = i;
        }
    }

    foreach (ScriptFileEntry file in scripts.Files.Where(f => f.Info.Maps.Count > 0).ToList())
    {
        scripts.SelectedFile = file;
        if (scripts.CanRestructure && scripts.Scripts.FirstOrDefault(s => s.Label.Contains("personnage")) is { } npc)
        {
            scripts.SelectedScript = npc;
            if (scripts.Lines.Any(l => l.Arguments.Any(a => a.HasText)) && scripts.Lines.Any(l => l.Movement is not null))
            {
                break;
            }
        }
    }

    scripts.SelectedLine = scripts.Lines.FirstOrDefault(l => l.Arguments.Any(a => a.HasText));
    Pump(600);
    SaveFrame("scripts-message");
    scripts.SelectedLine = scripts.Lines.FirstOrDefault(l => l.Movement is not null);
    Pump(600);
    SaveFrame("scripts-deplacement");
    Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
    scripts.SelectedTemplate = scripts.Templates[5];
    scripts.AddScriptCommand.Execute(null);
    Pump(600);
    SaveFrame("scripts-nouveau-sombre");
    scripts.RevertCommand.Execute(null);
    foreach (ScriptFileEntry file in scripts.Files.ToList())
    {
        scripts.SelectedFile = file;
        if (!scripts.CanRestructure)
        {
            Pump(600);
            SaveFrame("scripts-verrouille-sombre");
            break;
        }
    }

    Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Default;
}
// Tweaks tab: starting items filled in.
if (vm.TweaksEditor is { } tweaks && Wanted("Retouches"))
{
    for (int i = 0; i < tabs.ItemCount; i++)
    {
        if (tabs.Items[i] is TabItem { Header: "Retouches" })
        {
            tabs.SelectedIndex = i;
        }
    }

    tweaks.StartingItemList.AddCommand.Execute(null);
    tweaks.StartingItemList.AddCommand.Execute(null);
    Pump(300);
    if (window.GetVisualDescendantsOfType<StartingItemsView>().FirstOrDefault() is { } list)
    {
        list.BringIntoView();
    }

    Pump(300);
    SaveFrame("retouches-debut");
}

window.Close();
return 0;

void SaveFrame(string name)
{
    string path = Path.Combine(outDir, name + ".png");
    window.CaptureRenderedFrame()?.Save(path);
    Console.WriteLine(path);
}

internal static class VisualExtensions
{
    public static IEnumerable<T> GetVisualDescendantsOfType<T>(this Avalonia.Visual root)
    {
        return Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root).OfType<T>();
    }
}

/// <summary>
/// End-to-end scenario (POKEDS_SCENARIO=1): edit, tab switch, undo/redo,
/// project randomization, saving and reopening the project. Writes OK/FAILED for each step.
/// </summary>
internal static class Scenario
{
    /// <summary>Choice made in a list: the 26th item, or the second-to-last of a short list.</summary>
    private static int Pick(int count)
    {
        return Math.Min(25, count - 2);
    }

    public static int Run(MainWindowViewModel vm, MainWindow window, string rom, string outDir, Action<Task> wait, Action<int> pump)
    {
        int failures = 0;
        void Check(bool isValid, string what)
        {
            Console.WriteLine($"{(isValid ? "OK    " : "FAILED ")} {what}");
            if (!isValid)
            {
                failures++;
            }
        }

        TabControl tabs = window.GetVisualDescendantsOfType<TabControl>().First();
        // Waits for a condition to become true (loaded machine: restore points are asynchronous).
        void WaitFor(Func<bool> condition)
        {
            for (int k = 0; k < 100 && !condition(); k++)
            {
                pump(50);
            }
        }

        void SelectTab(string header)
        {
            for (int i = 0; i < tabs.ItemCount; i++)
            {
                if (tabs.Items[i] is TabItem { Header: string h } && h == header)
                {
                    tabs.SelectedIndex = i;
                }
            }

            pump(400);
            // The restore point is created asynchronously.
            for (int k = 0; k < 100 && vm.IsBusy; k++)
            {
                pump(50);
            }
        }

        wait(vm.OpenRomAsync(rom));
        pump(300);
        Check(vm.Project is not null, $"opening: {vm.Status}");
        Check(!vm.CanUndo && vm.HistoryLabels.Count == 1, "initial history: 1 point");

        // Browsing all the tabs without modifying anything must not create any restore point.
        foreach (string h in new[] { "Pokémon", "Textes", "Évolutions et attaques", "Dresseurs", "Rencontres", "Cartes", "Capacités",
            "CT / CS", "Objets", "Objets trouvés", "Boutiques", "Pokémon fixes", "Échanges", "Tuteurs", "Table des types",
            "Retouches", "Randomizer", "Comparaison", "Accueil" })
        {
            SelectTab(h);
        }

        Check(vm.HistoryLabels.Count == 1, $"browsing the tabs without changes: {vm.HistoryLabels.Count} point(s) ({string.Join(" | ", vm.HistoryLabels)})");
        Check(!vm.HasUnsavedChanges, "no unsaved changes");

        // Edit in the Pokémon editor, then tab switch.
        SelectTab("Pokémon");
        int original = vm.PokemonEditor!.Entries[25].Hp;
        vm.PokemonEditor.Entries[25].Hp = 222;
        SelectTab("Textes");
        Check(vm.HistoryLabels.Count == 2 && vm.CanUndo, $"change → point created: {string.Join(" | ", vm.HistoryLabels)}");
        Check(vm.HasUnsavedChanges && vm.WindowTitle.EndsWith("•"), $"title: {vm.WindowTitle}");

        wait(vm.UndoAsync());
        Check(vm.PokemonEditor!.Entries[25].Hp == original, $"undo: Pikachu HP = {vm.PokemonEditor.Entries[25].Hp} (expected {original})");
        Check(!vm.HasUnsavedChanges, "after undo: no changes left");
        wait(vm.RedoAsync());
        Check(vm.PokemonEditor!.Entries[25].Hp == 222, $"redo: Pikachu HP = {vm.PokemonEditor.Entries[25].Hp}");

        // Project randomization: keeps the manual edit, can be undone.
        RandomizerViewModel r = vm.Randomizer!;
        r.Seed = "12345";
        r.WildPokemon = 1;
        r.TrainerPokemon = 1;
        wait(r.RandomizeProjectAsync());
        Check(r.Log.Contains("Pokémon sauvages"), $"project randomization: {r.Message}");
        Check(vm.PokemonEditor!.Entries[25].Hp == 222, "the manual change survives the randomization");
        Check(vm.HistoryLabels.Count == 3 && vm.HistoryLabels[^1].StartsWith("Randomisation"), $"history: {string.Join(" | ", vm.HistoryLabels)}");
        Check(ReferenceEquals(vm.Randomizer, r) && r.Log.Length > 0, "the Randomizer tab keeps its log");

        // Code tweak: shiny rate.
        SelectTab("Retouches");
        Check(vm.TweaksEditor?.SelectedShiny?.Odds == 8192, $"original shiny rate: {vm.TweaksEditor?.ShinyStatus}");
        vm.TweaksEditor!.SelectedShiny = vm.TweaksEditor.ShinyOptions.First(o => o.Odds == 4096);
        SelectTab("Textes");
        WaitFor(() => vm.HistoryLabels.Count == 4 && !vm.IsBusy);
        Check(vm.HistoryLabels.Count == 4 && PokeDsStudio.Core.Pokemon.ShinyRate.GetOdds(vm.Project!) == 4096,
            $"shiny rate changed: {string.Join(" | ", vm.HistoryLabels)}");

        // Experience rate, type chart, move name, Pokédex.
        SelectTab("Retouches");
        vm.TweaksEditor!.SelectedExperience = vm.TweaksEditor.ExperienceOptions.First(o => o.Percent == 200);
        // Code tweaks: each one only if the game supports it (reusable TMs and caps: Gen 4).
        TweaksEditorViewModel tw = vm.TweaksEditor;
        bool isInstantTextSupported = tw.IsInstantTextSupported;
        bool areTmsSupported = tw.AreReusableTmsSupported;
        bool isDexSupported = tw.IsNationalDexSupported;
        bool areCapsSupported = tw.AreLevelCapsSupported;
        if (isInstantTextSupported)
        {
            tw.IsInstantTextEnabled = true;
        }

        if (areTmsSupported)
        {
            tw.AreReusableTmsEnabled = true;
        }

        if (isDexSupported)
        {
            tw.IsNationalDexEnabled = true;
        }

        if (areCapsSupported)
        {
            tw.AreLevelCapsEnabled = true;
            tw.LevelCaps[0].Level = 15;
        }

        Check(tw.StartingItemList.IsSupported && tw.IsFrequentPokerusSupported, "starting items and Pokérus supported");
        tw.StartingItemList.AddCommand.Execute(null);
        tw.StartingItemList.AddCommand.Execute(null);
        tw.StartingItemList.AddCommand.Execute(null);
        tw.StartingItemList.Entries[1].RemoveCommand.Execute(null);
        tw.StartingItemList.Entries[1].Item = 1;
        tw.StartingItemList.Entries[1].Quantity = 5;
        tw.IsFrequentPokerusEnabled = true;
        // Zones: renamed location, scenery, weather (calendar in Gen 5).
        SelectTab("Zones");
        ZoneEntryViewModel zoneVm = vm.ZoneEditor!.Zones.First(z => z.HasCalendar || !vm.ZoneEditor.Zones.Any(o => o.HasCalendar));
        int zoneId = vm.ZoneEditor.Zones.IndexOf(zoneVm);
        ZoneChoice weather2 = vm.ZoneEditor.Weathers.First(w => w.Value == 2);
        if (zoneVm.HasCalendar)
        {
            zoneVm.YearWeather = weather2;
        }
        else
        {
            zoneVm.Weather = weather2;
        }

        zoneVm.Background = vm.ZoneEditor.Backgrounds.First(w => w.Value == 5);
        zoneVm.PlaceText = "Testville";
        // Special places (DP, HGSS): one value changed in each table.
        if (vm.SpecialPlaces is { } places)
        {
            SelectTab("Lieux spéciaux");
            foreach (PlaceTableViewModel table in places.Tables)
            {
                places.SelectedTable = table;
                pump(200);
                PlaceFieldViewModel field = table.Groups[0].Sections[0].Rows[0].Fields[0];
                if (field.IsNumber)
                {
                    field.Number = 7;
                }
                else
                {
                    field.Index = Pick(field.Choices.Count);
                }

                Check(table.ModifiedCount == 1, $"special places: {table.Name} ({table.ModifiedCount} changed, choice {field.Index} of {field.Choices?.Count})");
            }
        }

        SelectTab("Table des types");
        TypeCellViewModel normalVsGhost = vm.TypeChartEditor!.Cells.First(c => c.IsCell && c.Text == "0");
        normalVsGhost.Click();
        SelectTab("Capacités");
        MoveEntryViewModel tackle = vm.MoveEditor!.Entries.First(m => m.Index == 33);
        tackle.Name = "Charge Max";
        SelectTab("Pokémon");
        PokemonEntryViewModel pika = vm.PokemonEditor!.Entries.First(e => e.Index == 25);
        bool hasDex = pika.HasDex;
        if (hasDex)
        {
            pika.DexHeight = 1.2m;
        }

        SelectTab("Comparaison");
        for (int k = 0; k < 200 && vm.Comparison!.IsBusy; k++)
        {
            pump(50);
        }

        var groups = vm.Comparison!.Groups.Select(g => g.Name).ToList();
        Check(PokeDsStudio.Core.Tweaks.ExperienceRate.GetPercent(vm.Project!) == 200, "experience speed ×2");
        Check(groups.Contains("Pokémon") && groups.Contains("Retouches du jeu") && groups.Contains("Capacités") && groups.Contains("Dresseurs"),
            $"comparison: {vm.Comparison.Summary} ({string.Join(", ", groups)})");
        window.CaptureRenderedFrame()?.Save(Path.Combine(outDir, "scenario-comparaison.png"));
        TypeChart chartNow = PokeDsStudio.Core.Battle.TypeChart.Load(vm.Project!)!;
        Check(chartNow.UsedEntries == 109, $"type chart changed: {chartNow.UsedEntries} combinations");
        Check(!hasDex || PokeDsStudio.Core.Pokemon.Pokedex.Load(vm.Project!)!.Entries[25].Height == 12,
            "Pokédex: Pikachu's height is 1.2 m");
        Check(PokeDsStudio.Core.Moves.MoveTexts.Load(vm.Project!).Name(33) == "Charge Max", "move name changed");

        // Saving then reopening the project.
        string projectPath = Path.Combine(outDir, "scenario.pdsproj");
        vm.ProjectNotes = "Test project";
        bool wasSaved = false;
        wait(Task.Run(async () => { }));
        Task<bool> saveTask = vm.SaveProjectAsync(projectPath);
        wait(saveTask);
        wasSaved = saveTask.Result;
        Check(wasSaved && File.Exists(projectPath), $"saving: {vm.Status}");
        Check(!vm.HasUnsavedChanges && !vm.WindowTitle.EndsWith("•"), $"title after saving: {vm.WindowTitle}");
        string wildBefore = string.Join(",", vm.Project!.LoadEncounters(false).SelectMany(z => z.AllSlots).Take(20).Select(x => x.Species));

        wait(vm.OpenRomAsync(rom));
        Check(vm.PokemonEditor!.Entries[25].Hp == original, "ROM reopened: original data");
        wait(vm.OpenProjectAsync(projectPath));
        Check(vm.PokemonEditor!.Entries[25].Hp == 222, $"project reopened: Pikachu HP = {vm.PokemonEditor.Entries[25].Hp} ({vm.Status})");
        string wildAfter = string.Join(",", vm.Project!.LoadEncounters(false).SelectMany(z => z.AllSlots).Take(20).Select(x => x.Species));
        Check(wildAfter == wildBefore, "project reopened: randomized encounters present");
        Check(vm.TweaksEditor?.SelectedShiny?.Odds == 4096, $"project reopened: {vm.TweaksEditor?.ShinyStatus}");
        Check(vm.TweaksEditor?.SelectedExperience?.Percent == 200, "project reopened: experience ×2");
        Check((!isInstantTextSupported || vm.TweaksEditor!.IsInstantTextEnabled) && (!areTmsSupported || vm.TweaksEditor!.AreReusableTmsEnabled)
            && (!isDexSupported || vm.TweaksEditor!.IsNationalDexEnabled),
            "project reopened: instant text, reusable TMs, National Pokédex");
        Check(!areCapsSupported || vm.TweaksEditor!.AreLevelCapsEnabled && vm.TweaksEditor.LevelCaps[0].Level == 15,
            "project reopened: level caps");
        Check(vm.TweaksEditor!.IsFrequentPokerusEnabled && vm.TweaksEditor.StartingItemList.Items.SequenceEqual(
                [new PokeDsStudio.Core.Items.StartingItem(50, 99), new PokeDsStudio.Core.Items.StartingItem(1, 5)]),
            "project reopened: 99 Rare Candies, 5 Master Balls and Pokérus");
        Check(vm.MoveEditor!.Entries.First(m => m.Index == 33).Name == "Charge Max", "project reopened: move name");
        ZoneEntryViewModel zoneAgain = vm.ZoneEditor!.Zones[zoneId];
        Check(zoneAgain.Title == "Testville" && zoneAgain.Background?.Value == 5 && (zoneAgain.HasCalendar ? zoneAgain.YearWeather : zoneAgain.Weather)?.Value == 2,
            $"project reopened: area {zoneAgain.Number} {zoneAgain.Title} ({zoneAgain.Subtitle})");
        foreach (PlaceTableViewModel table in vm.SpecialPlaces?.Tables ?? [])
        {
            Check(table.Groups[0].Sections[0].Rows[0].Fields[0] is var f && (f.IsNumber ? f.Number == 7 : f.Index == Pick(f.Choices.Count)), $"project reopened: {table.Name}");
        }

        Check(!hasDex || vm.PokemonEditor!.Entries.First(e => e.Index == 25).DexHeight == 1.2m, "project reopened: Pikachu's height");
        Check(vm.ProjectNotes == "Test project" && vm.Randomizer!.Seed == "12345", "notes and randomizer settings restored");
        Check(vm.HistoryLabels.Count == 1 && !vm.HasUnsavedChanges, "project reopened: new history, nothing to save");
        foreach (string h in new[] { "Pokémon", "Dresseurs", "Rencontres", "Accueil" })
        {
            SelectTab(h);
        }

        Check(vm.HistoryLabels.Count == 1, $"project reopened, browsing the tabs: {vm.HistoryLabels.Count} point(s)");

        // Difficulty curve (Trainers tab): adjustment, undo, then saved adjustment.
        if (vm.TrainerEditor is { } trainerEditor)
        {
            SelectTab("Dresseurs");
            int[] Levels()
            {
                return [.. PokeDsStudio.Core.Trainers.TrainerData.LoadTrainers(vm.Project!).SelectMany(t => t.Team).Select(m => m.Level)];
            }

            int[] levels = Levels();
            trainerEditor.ShowCurve = true;
            trainerEditor.CurveEndPercent = 150;
            int bossPreview = trainerEditor.CurvePreview![^1].BossLevel;
            trainerEditor.ApplyCurveCommand.Execute(null);
            Check(trainerEditor.Curve![^1].BossLevel == bossPreview && trainerEditor.CurvePreview is null, $"difficulty curve applied (League: {bossPreview})");
            trainerEditor.UndoCurveCommand.Execute(null);
            wait(vm.CheckpointAsync("Courbe annulée"));
            Check(Levels().SequenceEqual(levels), "difficulty curve undone: original levels");
            trainerEditor.CurveEndPercent = 150;
            trainerEditor.ApplyCurveCommand.Execute(null);
            wait(vm.CheckpointAsync("Courbe de difficulté"));
            Check(!Levels().SequenceEqual(levels), "difficulty curve saved in the project");
            trainerEditor.ShowCurve = false;
        }

        // AI: level, behavior, then the same AI for everyone.
        if (vm.TrainerEditor is { } aiEditor)
        {
            SelectTab("Dresseurs");
            TrainerEntryViewModel first = aiEditor.Entries.First(t => TrainerAi.CanChange(t.Data));
            aiEditor.Selected = first;
            first.AiLevel = TrainerAi.Levels[^1];
            first.AiFlags[^2].IsChecked = true;
            uint flags = first.Data.AiFlags;
            first.CopyAiToAllCommand.Execute(null);
            pump(200);
            window.CaptureRenderedFrame()?.Save(Path.Combine(outDir, "scenario-ai.png"));
            wait(vm.CheckpointAsync("IA"));
            var after = PokeDsStudio.Core.Trainers.TrainerData.LoadTrainers(vm.Project!).Where(TrainerAi.CanChange).ToList();
            Check(after.All(t => (t.AiFlags & ~TrainerAi.DoubleFlag) == (flags & ~TrainerAi.DoubleFlag)),
                $"trainer AI: {TrainerAi.Describe(flags, vm.Project!.Game.Generation)} for {after.Count} trainers ({aiEditor.AiMessage})");
            wait(vm.UndoAsync());
        }

        // Imported trainer sprite, progression alert, comparison.
        if (vm.TrainerEditor is { } look)
        {
            SelectTab("Dresseurs");
            look.Selected = look.Entries.First(t => t.Data.Team.Count > 0);
            string png = Path.Combine(outDir, "scenario-sprite.png");
            var source = new PokeDsStudio.Core.Trainers.TrainerSpriteEditor(vm.Project!);
            int other = look.TrainerSprites.SpriteIndexOf(look.Selected.Data.Class) == 5 ? 6 : 5;
            File.WriteAllBytes(png, source.ExportPng(false, other));
            look.ImportSprite(png);
            Check(look.SpriteStatus.Contains("importé"), $"trainer sprite: {look.SpriteStatus}");
            wait(vm.CheckpointAsync("Sprite de dresseur"));
            RgbaImage front = new PokeDsStudio.Core.Trainers.TrainerSprites(vm.Project!).GetFront(look.Selected.Data.Class)!;
            Check(front.Pixels.SequenceEqual(source.GetPicture(false, other)!.Pixels), "trainer sprite saved in the project");
            wait(look.LoadProgressionAsync());
            look.IsRematchFilterOn = true;
            TrainerEntryViewModel? rematch = look.Entries.LastOrDefault(t => t.PlaceText.StartsWith("Lieu"));
            look.Selected = rematch;
            pump(200);
            window.CaptureRenderedFrame()?.Save(Path.Combine(outDir, "scenario-rematch.png"));
            Check(rematch is { HasOtherTeams: true }, $"{look.RematchLabel}: {rematch?.Display} {rematch?.Summary}");
            if (rematch is not null)
            {
                rematch.CurrentTeam = rematch.OtherTeams[0];
                Check(look.Selected == rematch.OtherTeams[0].Trainer && !look.IsRematchFilterOn, $"first team of the same trainer: {look.Selected?.Summary}");
            }

            look.IsRematchFilterOn = false;
            look.Selected = look.Entries.First(t => t.Data.Team.Count > 0);
            look.Selected.Team[0].Level = 100;
            int early = look.Selected.Data.Index;
            Check(look.Entries.Any(t => t.HasAlert), $"progression warning: {look.AlertLabel}, trainer {early}");
        }

        if (vm.PokemonEditor is { } compare)
        {
            SelectTab("Pokémon");
            compare.ShowCompare = true;
            compare.CompareSlots[0].Index = 1;
            compare.CompareSlots[1].Index = 4;
            Check(compare.CompareSeries.Count == 2 && compare.CompareRows.Any(r => r.Label == "Faiblesses" && r.B.Length > 1),
                $"stat comparison: {string.Join(" ; ", compare.CompareRows.Select(r => $"{r.Label} {r.A} | {r.B}"))}");
            compare.ShowCompare = false;
        }

        // Pickup (Field Items tab): first current item → Rare Candy.
        if (vm.FieldItemEditor is { HasPickup: true } fieldEditor)
        {
            SelectTab("Objets trouvés");
            fieldEditor.PickupCommon[0].Item = 50;
            wait(vm.CheckpointAsync("Ramassage"));
            Check(PokeDsStudio.Core.Items.PickupItems.LoadWithSource(vm.Project!)?.Common[0] == 50, "Pickup changed");
            window.CaptureRenderedFrame()?.Save(Path.Combine(outDir, "scenario-pickup.png"));
        }
        else
        {
            Check(false, "Pickup not found");
        }

        // Hidden Grottoes (B2W2, Encounters tab): first Pokémon of grotto #1 → Pikachu.
        if (vm.EncounterEditor is { } encEditor && encEditor.Zones.LastOrDefault(z => z.GrottoIndex == 0) is { } grotto)
        {
            SelectTab("Rencontres");
            encEditor.Selected = grotto;
            wait(Task.Delay(100));
            encEditor.Sections[0].Slots[0].SpeciesIndex = 25;
            window.CaptureRenderedFrame()?.Save(Path.Combine(outDir, "scenario-grotto.png"));
            wait(vm.CheckpointAsync("Trouée Cachée"));
            var hg = HiddenGrottoes.Load(vm.Project!);
            Check(hg?.Grottoes[0].Groups[0, 0].Slots[0].Species == 25 && hg.Grottoes[0].Groups[0, 0].Slots[1].Species != 25,
                "Hidden Grotto changed (a single slot)");
        }
        else if (vm.Project!.Game.Family == PokeDsStudio.Core.Games.GameFamily.Black2White2)
        {
            Check(false, "Hidden Grottoes missing from the Encounters tab");
        }

        // Maps: move a character, restore point, undo.
        if (vm.MapEditor is { } maps && maps.Markers.FirstOrDefault(m => m.IsVisible && m.CanMove) is { } marker)
        {
            SelectTab("Cartes");
            int file = maps.Selected!.Header.EventFile;
            int x0 = marker.X;
            int Read()
            {
                return PokeDsStudio.Core.Maps.MapEventFile.Parse(
                        vm.Project!.GetNarc(PokeDsStudio.Core.Games.GameFile.MapEvents)[file], vm.Project.Game.Generation)
                    .Events.First(e => e.Kind == marker.Event.Kind && e.Index == marker.Event.Index).X;
            }

            marker.MoveTo(x0 + 1, marker.Y);
            int points = vm.HistoryLabels.Count;
            SelectTab("Accueil");
            Check(vm.HistoryLabels.Count == points + 1 && Read() == x0 + 1, $"map: character moved ({string.Join(" | ", vm.HistoryLabels)})");
            wait(vm.UndoAsync());
            Check(Read() == x0 && vm.MapEditor!.Selected is not null, "map: move undone");

            // Duplicate a character, delete the copy, place a hidden item from another map, then undo.
            SelectTab("Cartes");
            maps = vm.MapEditor!;
            int Count()
            {
                return PokeDsStudio.Core.Maps.MapEventFile.Parse(
                    vm.Project!.GetNarc(PokeDsStudio.Core.Games.GameFile.MapEvents)[maps.Selected!.Header.EventFile],
                    vm.Project.Game.Generation).Events.Count;
            }

            int n0 = Count();
            if (maps.Markers.FirstOrDefault(m => m.IsVisible && m.Kind == MapMarkerViewModel.Category.Npc) is { } npc)
            {
                maps.SelectedMarker = npc;
                if (maps.CanDuplicate)
                {
                    maps.DuplicateSelected();
                    MapMarkerViewModel copy = maps.SelectedMarker;
                    Check(copy is not null && copy != npc && maps.Markers.Count(m => m.Event.Kind == npc.Event.Kind) > 0,
                        $"map: copy added ({maps.EditMessage})");
                    // Editable field: sprite of the copy.
                    EventField sprite = copy!.Fields.First(f => f.Name == "Sprite");
                    sprite.Value = sprite.Value == 1 ? 2 : 1;
                    maps.DeleteSelected();
                    Check(!maps.Markers.Contains(copy), $"map: copy deleted ({maps.EditMessage})");
                }
            }

            if (maps.FieldItemChoices.FirstOrDefault() is { } choice)
            {
                maps.SelectedFieldItem = choice;
                if (maps.CanPlaceFieldItem)
                {
                    maps.PlaceFieldItem();
                    Check(maps.SelectedMarker is { Kind: MapMarkerViewModel.Category.Item or MapMarkerViewModel.Category.HiddenItem },
                        $"map: item placed ({maps.EditMessage})");
                    window.CaptureRenderedFrame()?.Save(Path.Combine(outDir, "scenario-map-item.png"));
                    SelectTab("Accueil");
                    Check(Count() == n0 + 1, $"map: item saved ({Count()} events, {n0} before)");
                    wait(vm.UndoAsync());
                    Check(Count() == n0, "map: placement undone");
                }
            }
        }
        else
        {
            Check(false, "Maps tab unavailable");
        }

        // Scripts: new event from a template, commands added, moved and deleted, then undo.
        ScriptScenario(vm, window, outDir, SelectTab, wait, pump, Check);
        TransferScenario(vm, outDir, wait, Check);
        AutomationScenario(vm, window, outDir, SelectTab, wait, pump, Check);

        // File explorer: replace an archive file (Pikachu's stats), see the effect, then undo.
        SelectTab("Fichiers");
        FileExplorerViewModel explorer = vm.FileExplorer!;
        string personalPath = vm.Project!.Paths[PokeDsStudio.Core.Games.GameFile.PokemonPersonal];
        explorer.Filter = personalPath;
        pump(100);
        explorer.SelectedNode = explorer.SearchResults.FirstOrDefault(n => n.Path == personalPath);
        pump(100);
        Check(explorer.IsNarc && explorer.Members.Count > 400, $"explorer: {explorer.Description}");
        explorer.SelectedMember = explorer.Members[25];
        pump(100);
        Check(explorer.Hex.Length > 0, "explorer: hex preview");
        window.CaptureRenderedFrame()?.Save(Path.Combine(outDir, "scenario-files.png"));
        byte[] pikaBytes = (byte[])explorer.CurrentData()!.Value.Data.Clone();
        int pikaHp = pikaBytes[0];
        pikaBytes[0] = 123;
        wait(explorer.ReplaceCurrentAsync(pikaBytes));
        pump(200);
        Check(vm.Project!.LoadPersonal()[25].BaseStats[0] == 123, $"file replacement: {vm.Status}");
        Check(vm.FileExplorer?.SelectedMember?.Index == 25, "explorer: selection restored after the replacement");
        wait(vm.UndoAsync());
        Check(vm.Project!.LoadPersonal()[25].BaseStats[0] == pikaHp, "replacement undone (Ctrl+Z)");
        explorer = vm.FileExplorer!;
        explorer.Filter = "";

        // Validation and export.
        Task<List<ValidationIssue>> validateTask = vm.ValidateAsync();
        wait(validateTask);
        Check(!validateTask.Result.Any(i => i.Severity == PokeDsStudio.Core.Projects.ValidationSeverity.Error), $"validation: {vm.Status}");
        string romOut = Path.Combine(outDir, "scenario.nds");
        wait(vm.SaveRomAsync(romOut));
        Check(File.Exists(romOut), $"export: {vm.Status}");
        // Test ROM for the emulator (without launching the emulator here): same content as the export.
        Task<string?> testRomTask = vm.ExportTestRomAsync();
        wait(testRomTask);
        Check(testRomTask.Result is { } testRom && File.Exists(testRom)
            && File.ReadAllBytes(testRom).AsSpan().SequenceEqual(File.ReadAllBytes(romOut)), $"test ROM: {vm.Status}");

        SelectTab("Accueil");
        window.CaptureRenderedFrame()?.Save(Path.Combine(outDir, "scenario-home.png"));
        SelectTab("Randomizer");
        window.CaptureRenderedFrame()?.Save(Path.Combine(outDir, "scenario-randomizer.png"));

        Console.WriteLine(failures == 0 ? "SCENARIO PASSED" : $"SCENARIO: {failures} failure(s)");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>"Automatisation" tab: example, script of the user, compilation error, failure, endless script and
    /// undo.</summary>
    private static void AutomationScenario(MainWindowViewModel vm, MainWindow window, string outDir, Action<string> selectTab,
        Action<Task> wait, Action<int> pump, Action<bool, string> check)
    {
        string folder = AutomationViewModel.Folder;
        selectTab("Automatisation");
        AutomationViewModel tab = vm.Automation!;
        check(tab.Entries.Count(e => e.IsExample) >= 5 && tab.IsReadOnly, $"automation: {tab.Entries.Count} script(s)");

        tab.SelectedEntry = tab.Entries.First(e => e.Name == "Niveaux des dresseurs");
        tab.Arguments = "150";
        PokeDsStudio.Core.Trainers.Trainer before = Trainers().First(t => t.Team.Count > 0 && t.Team[0].Level is > 1 and < 60);
        wait(tab.RunCommand.ExecuteAsync(null));
        pump(300);
        check(Trainers()[before.Index].Team[0].Level == before.Team[0].Level * 150 / 100, $"automation: {vm.Status}");
        check(tab.Output.Contains("Modifié : Dresseurs") && vm.HistoryLabels[^1].StartsWith("Script", StringComparison.Ordinal), $"automation: output ({tab.Output.Split('\n')[^1]})");
        window.CaptureRenderedFrame()?.Save(Path.Combine(outDir, "scenario-automation.png"));

        tab.NewCommand.Execute(null);
        string path = tab.SelectedEntry!.Path!;
        check(!tab.IsReadOnly && File.Exists(path) && path.StartsWith(folder, StringComparison.Ordinal), $"automation: created ({tab.Message})");
        tab.Code = "Print(1);\nPrnt(2);";
        wait(tab.RunCommand.ExecuteAsync(null));
        check(tab.Problems is [{ Line: 2, IsError: true }], $"automation: error located ({tab.Message})");
        window.CaptureRenderedFrame()?.Save(Path.Combine(outDir, "scenario-automation-error.png"));
        check(File.ReadAllText(path) == tab.Code, "automation: saved before the run");

        int points = vm.HistoryLabels.Count;
        tab.Code = "var t = Project.LoadTrainers(); t[5].Team.Clear(); Project.SaveTrainers(t);\nthrow new Exception(\"Raté.\");";
        wait(tab.RunCommand.ExecuteAsync(null));
        check(tab.Message.Contains("ligne 2") && vm.HistoryLabels.Count == points && Trainers()[5].Team.Count > 0, $"automation: failure without effect ({tab.Message})");

        tab.Code = "while (true) { System.Threading.Thread.Sleep(10); }";
        Task endless = tab.RunCommand.ExecuteAsync(null);
        pump(1500);
        check(tab.IsRunning && vm.IsBusy, "automation: running");
        tab.StopCommand.Execute(null);
        wait(endless);
        check(!tab.IsRunning && !vm.IsBusy && vm.HistoryLabels.Count == points, $"automation: stopped ({tab.Message})");

        tab.Name = "Mon essai";
        tab.RenameCommand.Execute(null);
        check(tab.SelectedEntry?.Name == "Mon essai" && File.Exists(tab.SelectedEntry.Path) && !File.Exists(path), $"automation: renamed ({tab.Message})");

        // A file from elsewhere is only run once accepted.
        File.WriteAllText(Path.Combine(folder, "Reçu.csx"), "Print(\"lancé\");");
        tab.Refresh();
        tab.SelectedEntry = tab.Entries.First(e => e.Name == "Reçu");
        int questions = 0;
        bool isAccepted = false;
        tab.ConfirmUntrusted = _ =>
        {
            questions++;
            return Task.FromResult(isAccepted);
        };
        wait(tab.RunCommand.ExecuteAsync(null));
        bool isRefused = !tab.Output.Contains("lancé");
        isAccepted = true;
        wait(tab.RunCommand.ExecuteAsync(null));
        wait(tab.RunCommand.ExecuteAsync(null));
        check(isRefused && tab.Output.Contains("lancé") && questions == 2, $"automation: confirmation of unknown scripts ({questions} questions)");

        tab.Delete();
        tab.SelectedEntry = tab.Entries.First(e => e.Name == "Mon essai");
        tab.Delete();
        check(tab.Entries.All(e => e.IsExample), "automation: deleted");
        wait(vm.UndoAsync());
        check(Trainers()[before.Index].Team[0].Level == before.Team[0].Level, "automation: undone");

        List<PokeDsStudio.Core.Trainers.Trainer> Trainers()
        {
            return PokeDsStudio.Core.Trainers.TrainerData.LoadTrainers(vm.Project!);
        }
    }

    /// <summary>A project made on another copy of the game is applied to the open ROM, shown by the tabs, then
    /// undone.</summary>
    private static void TransferScenario(MainWindowViewModel vm, string outDir, Action<Task> wait, Action<bool, string> check)
    {
        string path = Path.Combine(outDir, "transfer.pdsproj");
        var other = PokeDsStudio.Core.RomProject.Open(vm.Project!.SourcePath);
        List<PokeDsStudio.Core.Pokemon.PokemonPersonal> personal = other.LoadPersonal();
        int before = vm.Project.LoadPersonal()[133].BaseStats[0];
        personal[133].BaseStats[0] = 201;
        other.SavePersonal([personal[133]]);
        PokeDsStudio.Core.Pokemon.Starters.Save(other, [25, 133, 447]);
        ProjectFile.Save(path, other);

        check(!vm.IsOtherLanguage(path), "transfer: same language");
        Task<TransferReport?> transfer = vm.TransferProjectAsync(path, shouldTransferTexts: true);
        wait(transfer);
        check(transfer.Result is { SkippedCount: 0, AppliedCount: > 1 }, $"transfer: {vm.Status}");
        check(vm.Project!.LoadPersonal()[133].BaseStats[0] == 201, "transfer: statistics applied");
        check(vm.StaticEditor is not null && PokeDsStudio.Core.Pokemon.Starters.Load(vm.Project)?.SequenceEqual([25, 133, 447]) == true, "transfer: starters applied");
        check(vm.HistoryLabels[^1].StartsWith("Projet transfer", StringComparison.Ordinal), $"transfer: history point ({vm.HistoryLabels[^1]})");
        wait(vm.UndoAsync());
        check(vm.Project!.LoadPersonal()[133].BaseStats[0] == before, "transfer: undone");
        File.Delete(path);
    }

    /// <summary>
    /// "Scripts" tab: an event is created, edited, written into the project and undone; the other editors must still
    /// read the same data after the commands moved.
    /// </summary>
    private static void ScriptScenario(MainWindowViewModel vm, MainWindow window, string outDir, Action<string> selectTab,
        Action<Task> wait, Action<int> pump, Action<bool, string> check)
    {
        selectTab("Scripts");
        ScriptEditorViewModel editor = vm.ScriptEditor!;
        check(editor.Files.Count > 100 && editor.Lines.Count > 0, $"scripts: {editor.Files.Count} files, {editor.Lines.Count} command(s) shown");
        string items = FieldItems();
        ScriptFileEntry file = editor.Files.First(f => f.Info.TextBank >= 0 && f.Info.ScriptCount > 8 && Opens(f));
        int index = file.Info.Index;
        byte[] original = Bytes();
        int count = editor.Scripts.Count;

        editor.SelectedTemplate = editor.Templates.First(t => t.Template == PokeDsStudio.Core.Scripts.ScriptTemplate.TrainerBattle);
        editor.AddScriptCommand.Execute(null);
        check(editor.Scripts.Count == count + 1 && editor.HasChanges && editor.IssueText.Length == 0, $"scripts: event created ({editor.Message})");
        int added = editor.SelectedScript!.Number;

        ScriptLineViewModel message = editor.Lines.First(l => l.Arguments.Any(a => a.HasText));
        message.Arguments.First(a => a.HasText).Text = "Salut, toi !";
        editor.SelectedLine = message;
        int lines = editor.Lines.Count;
        editor.DuplicateCommand.Execute(null);
        check(editor.Lines.Count == lines + 1 && editor.SelectedLine!.Details.Contains("Salut"), "scripts: command duplicated");
        editor.DeleteCommand.Execute(null);
        check(editor.Lines.Count == lines, "scripts: command deleted");
        editor.SelectedLine = editor.Lines.First(l => l.Arguments.Any(a => a.HasText));
        editor.CommandFilter = "déplac";
        editor.SelectedCommand = editor.Commands.First(c => c.Name == "Déplacer un personnage");
        editor.InsertAfterCommand.Execute(null);
        check(editor.SelectedLine?.Movement is { Steps.Count: 1 }, $"scripts: movement added ({editor.SelectedLine?.Title})");
        editor.SelectedLine!.Movement!.AddStepCommand.Execute(null);
        editor.SelectedLine.Movement.Steps[1].Count = 3;
        int place = editor.SelectedLine.Number;
        editor.MoveUpCommand.Execute(null);
        check(editor.SelectedLine!.Number == place - 1, "scripts: command moved");
        editor.CommandFilter = "";
        pump(200);
        window.CaptureRenderedFrame()?.Save(Path.Combine(outDir, "scenario-scripts.png"));
        string expected = Summary();

        selectTab("Accueil");
        int points = vm.HistoryLabels.Count;
        check(vm.HistoryLabels[^1] == "Modifications : Scripts" && !vm.CanRedo && !Bytes().AsSpan().SequenceEqual(original), $"scripts: written when leaving the tab ({vm.HistoryLabels[^1]})");
        check(FieldItems() == items, "scripts: the items on the ground are unchanged");
        selectTab("Scripts");
        editor = vm.ScriptEditor!;
        check(editor.SelectedFile?.Info.Index == index && editor.SelectedScript?.Number == added && Summary() == expected && !editor.HasChanges,
            $"scripts: same script shown after the reload ({editor.SelectedScript?.Label})");

        wait(vm.UndoAsync());
        check(Bytes().AsSpan().SequenceEqual(original), "scripts: event undone");
        editor = vm.ScriptEditor!;
        selectTab("Accueil");
        selectTab("Scripts");
        check(editor.Scripts.Count == count && vm.HistoryLabels.Count == points && vm.CanRedo, $"scripts: list after the undo ({editor.Scripts.Count} of {count})");
        selectTab("Accueil");

        bool Opens(ScriptFileEntry f)
        {
            editor.SelectedFile = f;
            return editor.CanRestructure;
        }

        byte[] Bytes()
        {
            return vm.Project!.GetNarc(PokeDsStudio.Core.Games.GameFile.Scripts)[index];
        }

        string Summary()
        {
            return string.Join("\n", editor.Lines.Select(l => $"{l.Title} {l.Details}")).Replace('\'', '’');
        }

        string FieldItems()
        {
            return string.Join(" ", vm.Project!.LoadFieldItems(false).Select(i => $"{i.Item}x{i.Quantity}"));
        }
    }
}
