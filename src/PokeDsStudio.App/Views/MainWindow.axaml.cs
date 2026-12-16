using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PokeDsStudio.App.ViewModels;
using PokeDsStudio.Core.Projects;

namespace PokeDsStudio.App.Views;

public partial class MainWindow : Window
{
    private static readonly FilePickerFileType s_ndsFiles = new("ROM Nintendo DS") { Patterns = ["*.nds"] };
    private static readonly FilePickerFileType s_projectFiles = new("Projet PokeDsStudio") { Patterns = ["*" + ProjectFile.Extension] };
    private static readonly FilePickerFileType s_openableFiles = new("ROM ou projet") { Patterns = ["*.nds", "*" + ProjectFile.Extension] };
    private static readonly FilePickerFileType s_htmlFiles = new("Page web") { Patterns = ["*.html"] };

    private bool _isCloseConfirmed;

    public MainWindow()
    {
        InitializeComponent();
        // Global shortcuts: bubbling only, to let a text box handle
        // Ctrl+Z itself (undoing the input in progress).
        AddHandler(KeyDownEvent, OnKeyDownAsync, RoutingStrategies.Bubble);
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

    private MainWindowViewModel ViewModel
    {
        get
        {
            return (MainWindowViewModel)DataContext!;
        }
    }

    // ------------------------------------------------------------------ Keyboard

    private async void OnKeyDownAsync(object? sender, KeyEventArgs e)
    {
        if (!e.Handled && e.Key == Key.F5 && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            OnTestInEmulatorAsync(null, e);
            return;
        }

        if (e.Handled || !e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            return;
        }

        bool isShiftPressed = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        switch (e.Key)
        {
            case Key.Z when isShiftPressed:
            case Key.Y:
            {
                e.Handled = true;
                await ViewModel.RedoAsync();
                break;
            }
            case Key.Z:
            {
                e.Handled = true;
                await ViewModel.UndoAsync();
                break;
            }
            case Key.S:
            {
                e.Handled = true;
                await SaveProjectAsync(isSaveAs: isShiftPressed);
                break;
            }
            case Key.O:
            {
                e.Handled = true;
                OnOpenAsync(null, e);
                break;
            }
            case Key.E:
            {
                e.Handled = true;
                OnSaveRomAsync(null, e);
                break;
            }
        }
    }

    // ------------------------------------------------------------------ Tabs and history

    /// <summary>Leaving a tab creates a restore point (if there were changes).</summary>
    private async void OnTabChangedAsync(object? sender, SelectionChangedEventArgs e)
    {
        // SelectionChanged also bubbles up from lists inside the tabs: only keep the one from the tabs.
        if (!ReferenceEquals(e.Source, Tabs) || DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        if (e.RemovedItems.Count > 0 && e.RemovedItems[0] is TabItem { Header: string header })
        {
            await vm.CheckpointAsync($"Modifications : {header}");
        }

        if (e.AddedItems.Count > 0 && e.AddedItems[0] is TabItem { Header: "Scripts" })
        {
            vm.ActivateScripts();
        }

        if (e.AddedItems.Count > 0 && e.AddedItems[0] is TabItem { Header: "Automatisation" })
        {
            vm.ActivateAutomation();
        }

        // The Comparison tab updates each time it is opened.
        if (e.AddedItems.Count > 0 && e.AddedItems[0] is TabItem { Header: "Comparaison" } && vm.Comparison is { } comparison)
        {
            await comparison.RefreshAsync();
        }
    }

    /// <summary>Shows the tab whose header is <paramref name="header"/>.</summary>
    private void SelectTab(string header)
    {
        foreach (TabItem item in Tabs.Items.OfType<TabItem>())
        {
            if (item.Header is string h && h == header && item.IsEnabled)
            {
                Tabs.SelectedItem = item;
            }
        }
    }

    private async void OnUndoAsync(object? sender, RoutedEventArgs e)
    {
        await ViewModel.UndoAsync();
    }

    private async void OnRedoAsync(object? sender, RoutedEventArgs e)
    {
        await ViewModel.RedoAsync();
    }

    private async void OnGoToHistoryAsync(object? sender, RoutedEventArgs e)
    {
        if (HistoryList.SelectedIndex >= 0)
        {
            await ViewModel.GoToHistoryAsync(HistoryList.SelectedIndex);
        }
    }

    // ------------------------------------------------------------------ File

    private async void OnOpenAsync(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.IsBusy || !await ConfirmDiscardAsync())
        {
            return;
        }

        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Ouvrir une ROM Pokémon DS ou un projet PokeDsStudio",
            FileTypeFilter = [s_openableFiles, s_ndsFiles, s_projectFiles, FilePickerFileTypes.All],
            AllowMultiple = false,
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path)
        {
            return;
        }

        if (path.EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase))
        {
            await ViewModel.OpenProjectAsync(path);
        }
        else
        {
            await ViewModel.OpenRomAsync(path);
        }
    }

    private async void OnSaveProjectAsync(object? sender, RoutedEventArgs e)
    {
        await SaveProjectAsync(isSaveAs: false);
    }

    private async void OnSaveProjectAsAsync(object? sender, RoutedEventArgs e)
    {
        await SaveProjectAsync(isSaveAs: true);
    }

    private async Task<bool> SaveProjectAsync(bool isSaveAs)
    {
        if (ViewModel.Project is not { } project || ViewModel.IsBusy)
        {
            return false;
        }

        string? path = isSaveAs ? null : ViewModel.ProjectPath;
        if (path is null)
        {
            IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Enregistrer le projet",
                SuggestedFileName = Path.GetFileNameWithoutExtension(ViewModel.ProjectPath ?? project.SourcePath) + ProjectFile.Extension,
                DefaultExtension = ProjectFile.Extension.TrimStart('.'),
                FileTypeChoices = [s_projectFiles],
            });
            path = file?.TryGetLocalPath();
            if (path is null)
            {
                return false;
            }
        }

        return await ViewModel.SaveProjectAsync(path);
    }

    private async void OnTransferProjectAsync(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.Project is not { } project || ViewModel.IsBusy)
        {
            return;
        }

        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = $"Projet à appliquer à {project.Game.DisplayName}",
            FileTypeFilter = [s_projectFiles],
            AllowMultiple = false,
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path)
        {
            return;
        }

        bool shouldTransferTexts = !ViewModel.IsOtherLanguage(path) || await MessageDialog.ShowAsync(this, "Textes du projet",
            "Ce projet a été fait dans une autre langue. Les textes qu'il modifie resteront dans cette langue. Les appliquer aussi ?",
            null, "Appliquer les textes", "Garder les textes de la ROM");
        if (await ViewModel.TransferProjectAsync(path, shouldTransferTexts) is { } report)
        {
            await MessageDialog.ShowAsync(this, "Projet appliqué",
                report.Lines.Count == 0 ? "Ce projet ne change rien."
                    : $"{report.AppliedCount} changement(s) appliqué(s), {report.SkippedCount} à refaire à la main.",
                report.Describe(), "Fermer");
        }
    }

    private async void OnSaveRomAsync(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.Project is null || ViewModel.IsBusy)
        {
            return;
        }

        // Check before export: warn on errors or warnings.
        List<ValidationIssue> issues = await ViewModel.ValidateAsync();
        var serious = issues.Where(i => i.Severity != ValidationSeverity.Info).ToList();
        if (serious.Count > 0)
        {
            bool hasErrors = serious.Any(i => i.Severity == ValidationSeverity.Error);
            bool shouldContinue = await MessageDialog.ShowAsync(this, "Vérification avant export",
                hasErrors
                    ? "Des problèmes pourraient faire planter ou bloquer le jeu. Exporter quand même ?"
                    : "Quelques points méritent votre attention. Exporter quand même ?",
                serious.Select(i => i.ToString()).ToList(), "Exporter quand même", "Annuler");
            if (!shouldContinue)
            {
                return;
            }
        }

        string source = ViewModel.Project.SourcePath;
        IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Exporter la ROM modifiée",
            SuggestedFileName = Path.GetFileNameWithoutExtension(ViewModel.ProjectPath ?? source) + " (modifiée).nds",
            DefaultExtension = "nds",
            FileTypeChoices = [s_ndsFiles],
        });
        if (file?.TryGetLocalPath() is not { } path)
        {
            return;
        }

        if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(source), StringComparison.OrdinalIgnoreCase))
        {
            ViewModel.Status = "Par sécurité, choisissez un autre fichier que la ROM d'origine.";
            return;
        }

        await ViewModel.SaveRomAsync(path);
    }

    // ------------------------------------------------------------------ Emulator

    private static readonly FilePickerFileType s_programFiles = new("Programme") { Patterns = OperatingSystem.IsWindows() ? ["*.exe"] : ["*"] };

    /// <summary>Asks which emulator to use and remembers it in the preferences.</summary>
    private async Task<string?> ChooseEmulatorAsync()
    {
        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choisir l'émulateur Nintendo DS (melonDS, DeSmuME…)",
            AllowMultiple = false,
            FileTypeFilter = [s_programFiles],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path)
        {
            return null;
        }

        Preferences.Current.EmulatorPath = path;
        Preferences.Current.Save();
        ViewModel.Status = $"Émulateur : {path}";
        return path;
    }

    private async void OnChooseEmulatorAsync(object? sender, RoutedEventArgs e)
    {
        await ChooseEmulatorAsync();
    }

    /// <summary>Exports a test ROM (without a dialog) and opens it in the chosen emulator.</summary>
    private async void OnTestInEmulatorAsync(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.Project is null || ViewModel.IsBusy)
        {
            return;
        }

        string? emulator = Preferences.Current.EmulatorPath;
        if (emulator is null || !File.Exists(emulator))
        {
            emulator = await ChooseEmulatorAsync();
            if (emulator is null)
            {
                return;
            }
        }

        if (await ViewModel.ExportTestRomAsync() is not { } rom)
        {
            return;
        }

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

    private async void OnSaveReportAsync(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.Project is not { } project || ViewModel.IsBusy)
        {
            return;
        }

        IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Enregistrer le rapport HTML",
            SuggestedFileName = Path.GetFileNameWithoutExtension(ViewModel.ProjectPath ?? project.SourcePath) + " (rapport).html",
            DefaultExtension = "html",
            FileTypeChoices = [s_htmlFiles],
        });
        if (file?.TryGetLocalPath() is { } path)
        {
            await ViewModel.SaveReportAsync(path);
        }
    }

    private async void OnValidateAsync(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.Project is null || ViewModel.IsBusy)
        {
            return;
        }

        List<ValidationIssue> issues = await ViewModel.ValidateAsync();
        int problems = issues.Count(i => i.Severity != ValidationSeverity.Info);
        await MessageDialog.ShowAsync(this, "Vérification du projet",
            problems == 0 ? "Aucun problème détecté. Quelques informations :" : $"{problems} point(s) à vérifier :",
            issues.Select(i => i.ToString()).ToList(), "Fermer");
    }

    private void OnQuit(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    // ------------------------------------------------------------------ Unsaved changes

    /// <summary>Offers to save the project before leaving it. Returns false to cancel the action.</summary>
    private async Task<bool> ConfirmDiscardAsync()
    {
        if (DataContext is not MainWindowViewModel vm || vm.Project is null)
        {
            return true;
        }

        await vm.CheckpointAsync("Modifications");
        if (!vm.HasUnsavedChanges)
        {
            return true;
        }

        bool shouldSave = await MessageDialog.ShowAsync(this, "Modifications non enregistrées",
            "Le projet contient des modifications qui ne sont pas enregistrées. Enregistrer le projet d'abord ?",
            null, "Enregistrer le projet", "Continuer sans enregistrer");
        return !shouldSave || await SaveProjectAsync(isSaveAs: false);
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_isCloseConfirmed || DataContext is not MainWindowViewModel { Project: not null })
        {
            return;
        }

        e.Cancel = true;
        if (await ConfirmDiscardAsync())
        {
            _isCloseConfirmed = true;
            Close();
        }
    }

    private async Task<string?> LocateSourceRomAsync(ProjectManifest manifest, string message)
    {
        bool shouldPick = await MessageDialog.ShowAsync(this, "ROM d'origine du projet",
            $"{message}\n\nLe projet ne contient pas la ROM : il faut votre ROM d'origine « {manifest.SourceFileName} » ({manifest.GameName}).",
            null, "Choisir la ROM…", "Annuler");
        if (!shouldPick)
        {
            return null;
        }

        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = $"ROM d'origine : {manifest.SourceFileName}",
            FileTypeFilter = [s_ndsFiles, FilePickerFileTypes.All],
            AllowMultiple = false,
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }
}
