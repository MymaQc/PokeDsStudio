using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PokeDsStudio.App.ViewModels;
using PokeDsStudio.Core.Projects;

namespace PokeDsStudio.App.Views;

public partial class MainWindow : Window
{
    private static readonly FilePickerFileType NdsFiles = new("ROM Nintendo DS") { Patterns = ["*.nds"] };
    private static readonly FilePickerFileType ProjectFiles = new("Projet PokeDsStudio") { Patterns = ["*" + ProjectFile.Extension] };
    private static readonly FilePickerFileType OpenableFiles = new("ROM ou projet") { Patterns = ["*.nds", "*" + ProjectFile.Extension] };
    private static readonly FilePickerFileType HtmlFiles = new("Page web") { Patterns = ["*.html"] };

    private bool _closeConfirmed;

    public MainWindow()
    {
        InitializeComponent();
        // Global shortcuts: bubbling only, to let a text box handle
        // Ctrl+Z itself (undoing the input in progress).
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Bubble);
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainWindowViewModel vm)
            {
                vm.LocateSourceRom = LocateSourceRomAsync;
                vm.TabRequested -= SelectTab;
                vm.TabRequested += SelectTab;
            }
        };
    }

    private MainWindowViewModel ViewModel => (MainWindowViewModel)DataContext!;

    // ------------------------------------------------------------------ Keyboard

    private async void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (!e.Handled && e.Key == Key.F5 && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            OnTestInEmulator(null, e);
            return;
        }
        if (e.Handled || !e.KeyModifiers.HasFlag(KeyModifiers.Control))
            return;
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        switch (e.Key)
        {
            case Key.Z when shift:
            case Key.Y:
                e.Handled = true;
                await ViewModel.RedoAsync();
                break;
            case Key.Z:
                e.Handled = true;
                await ViewModel.UndoAsync();
                break;
            case Key.S:
                e.Handled = true;
                await SaveProjectAsync(saveAs: shift);
                break;
            case Key.O:
                e.Handled = true;
                OnOpen(null, e);
                break;
            case Key.E:
                e.Handled = true;
                OnSaveRom(null, e);
                break;
        }
    }

    // ------------------------------------------------------------------ Tabs and history

    /// <summary>Leaving a tab creates a restore point (if there were changes).</summary>
    private async void OnTabChanged(object? sender, SelectionChangedEventArgs e)
    {
        // SelectionChanged also bubbles up from lists inside the tabs: only keep the one from the tabs.
        if (!ReferenceEquals(e.Source, Tabs) || DataContext is not MainWindowViewModel vm)
            return;
        if (e.RemovedItems.Count > 0 && e.RemovedItems[0] is TabItem { Header: string header })
            await vm.CheckpointAsync($"Modifications : {header}");
        // The Comparison tab updates each time it is opened.
        if (e.AddedItems.Count > 0 && e.AddedItems[0] is TabItem { Header: "Comparaison" } && vm.Comparison is { } comparison)
            await comparison.RefreshAsync();
    }

    /// <summary>Shows the tab whose header is <paramref name="header"/>.</summary>
    private void SelectTab(string header)
    {
        foreach (var item in Tabs.Items.OfType<TabItem>())
            if (item.Header is string h && h == header && item.IsEnabled)
                Tabs.SelectedItem = item;
    }

    private async void OnUndo(object? sender, RoutedEventArgs e) => await ViewModel.UndoAsync();
    private async void OnRedo(object? sender, RoutedEventArgs e) => await ViewModel.RedoAsync();

    private async void OnGoToHistory(object? sender, RoutedEventArgs e)
    {
        if (HistoryList.SelectedIndex >= 0)
            await ViewModel.GoToHistoryAsync(HistoryList.SelectedIndex);
    }

    // ------------------------------------------------------------------ File

    private async void OnOpen(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.IsBusy || !await ConfirmDiscardAsync())
            return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Ouvrir une ROM Pokémon DS ou un projet PokeDsStudio",
            FileTypeFilter = [OpenableFiles, NdsFiles, ProjectFiles, FilePickerFileTypes.All],
            AllowMultiple = false,
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path)
            return;
        if (path.EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase))
            await ViewModel.OpenProjectAsync(path);
        else
            await ViewModel.OpenRomAsync(path);
    }

    private async void OnSaveProject(object? sender, RoutedEventArgs e) => await SaveProjectAsync(saveAs: false);
    private async void OnSaveProjectAs(object? sender, RoutedEventArgs e) => await SaveProjectAsync(saveAs: true);

    private async Task<bool> SaveProjectAsync(bool saveAs)
    {
        if (ViewModel.Project is not { } project || ViewModel.IsBusy)
            return false;
        var path = saveAs ? null : ViewModel.ProjectPath;
        if (path is null)
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Enregistrer le projet",
                SuggestedFileName = Path.GetFileNameWithoutExtension(ViewModel.ProjectPath ?? project.SourcePath) + ProjectFile.Extension,
                DefaultExtension = ProjectFile.Extension.TrimStart('.'),
                FileTypeChoices = [ProjectFiles],
            });
            path = file?.TryGetLocalPath();
            if (path is null)
                return false;
        }
        return await ViewModel.SaveProjectAsync(path);
    }

    private async void OnSaveRom(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.Project is null || ViewModel.IsBusy)
            return;

        // Check before export: warn on errors or warnings.
        var issues = await ViewModel.ValidateAsync();
        var serious = issues.Where(i => i.Severity != ValidationSeverity.Info).ToList();
        if (serious.Count > 0)
        {
            bool errors = serious.Any(i => i.Severity == ValidationSeverity.Error);
            bool go = await MessageDialog.ShowAsync(this, "Vérification avant export",
                errors
                    ? "Des problèmes pourraient faire planter ou bloquer le jeu. Exporter quand même ?"
                    : "Quelques points méritent votre attention. Exporter quand même ?",
                serious.Select(i => i.ToString()).ToList(), "Exporter quand même", "Annuler");
            if (!go)
                return;
        }

        var source = ViewModel.Project.SourcePath;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Exporter la ROM modifiée",
            SuggestedFileName = Path.GetFileNameWithoutExtension(ViewModel.ProjectPath ?? source) + " (modifiée).nds",
            DefaultExtension = "nds",
            FileTypeChoices = [NdsFiles],
        });
        if (file?.TryGetLocalPath() is not { } path)
            return;
        if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(source), StringComparison.OrdinalIgnoreCase))
        {
            ViewModel.Status = "Par sécurité, choisissez un autre fichier que la ROM d'origine.";
            return;
        }
        await ViewModel.SaveRomAsync(path);
    }

    // ------------------------------------------------------------------ Emulator

    private static readonly FilePickerFileType ProgramFiles = new("Programme") { Patterns = OperatingSystem.IsWindows() ? ["*.exe"] : ["*"] };

    /// <summary>Asks which emulator to use and remembers it in the preferences.</summary>
    private async Task<string?> ChooseEmulatorAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choisir l'émulateur Nintendo DS (melonDS, DeSmuME…)",
            AllowMultiple = false,
            FileTypeFilter = [ProgramFiles],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path)
            return null;
        Preferences.Current.EmulatorPath = path;
        Preferences.Current.Save();
        ViewModel.Status = $"Émulateur : {path}";
        return path;
    }

    private async void OnChooseEmulator(object? sender, RoutedEventArgs e) => await ChooseEmulatorAsync();

    /// <summary>Exports a test ROM (without a dialog) and opens it in the chosen emulator.</summary>
    private async void OnTestInEmulator(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.Project is null || ViewModel.IsBusy)
            return;
        var emulator = Preferences.Current.EmulatorPath;
        if (emulator is null || !File.Exists(emulator))
        {
            emulator = await ChooseEmulatorAsync();
            if (emulator is null)
                return;
        }
        if (await ViewModel.ExportTestRomAsync() is not { } rom)
            return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = emulator,
                ArgumentList = { rom },
                WorkingDirectory = Path.GetDirectoryName(emulator)!,
                UseShellExecute = false,
            });
            ViewModel.Status = $"Lancé dans {Path.GetFileNameWithoutExtension(emulator)} : {Path.GetFileName(rom)}";
        }
        catch (Exception ex)
        {
            ViewModel.Status = $"Impossible de lancer l'émulateur : {ex.Message}";
        }
    }

    private async void OnSaveReport(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.Project is not { } project || ViewModel.IsBusy)
            return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Enregistrer le rapport HTML",
            SuggestedFileName = Path.GetFileNameWithoutExtension(ViewModel.ProjectPath ?? project.SourcePath) + " (rapport).html",
            DefaultExtension = "html",
            FileTypeChoices = [HtmlFiles],
        });
        if (file?.TryGetLocalPath() is { } path)
            await ViewModel.SaveReportAsync(path);
    }

    private async void OnValidate(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.Project is null || ViewModel.IsBusy)
            return;
        var issues = await ViewModel.ValidateAsync();
        int problems = issues.Count(i => i.Severity != ValidationSeverity.Info);
        await MessageDialog.ShowAsync(this, "Vérification du projet",
            problems == 0 ? "Aucun problème détecté. Quelques informations :" : $"{problems} point(s) à vérifier :",
            issues.Select(i => i.ToString()).ToList(), "Fermer");
    }

    private void OnQuit(object? sender, RoutedEventArgs e) => Close();

    // ------------------------------------------------------------------ Unsaved changes

    /// <summary>Offers to save the project before leaving it. Returns false to cancel the action.</summary>
    private async Task<bool> ConfirmDiscardAsync()
    {
        if (DataContext is not MainWindowViewModel vm || vm.Project is null)
            return true;
        await vm.CheckpointAsync("Modifications");
        if (!vm.HasUnsavedChanges)
            return true;
        bool save = await MessageDialog.ShowAsync(this, "Modifications non enregistrées",
            "Le projet contient des modifications qui ne sont pas enregistrées. Enregistrer le projet d'abord ?",
            null, "Enregistrer le projet", "Continuer sans enregistrer");
        return !save || await SaveProjectAsync(saveAs: false);
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closeConfirmed || DataContext is not MainWindowViewModel { Project: not null })
            return;
        e.Cancel = true;
        if (await ConfirmDiscardAsync())
        {
            _closeConfirmed = true;
            Close();
        }
    }

    private async Task<string?> LocateSourceRomAsync(ProjectManifest manifest, string message)
    {
        bool pick = await MessageDialog.ShowAsync(this, "ROM d'origine du projet",
            $"{message}\n\nLe projet ne contient pas la ROM : il faut votre ROM d'origine « {manifest.SourceFileName} » ({manifest.GameName}).",
            null, "Choisir la ROM…", "Annuler");
        if (!pick)
            return null;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = $"ROM d'origine : {manifest.SourceFileName}",
            FileTypeFilter = [NdsFiles, FilePickerFileTypes.All],
            AllowMultiple = false,
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }
}
