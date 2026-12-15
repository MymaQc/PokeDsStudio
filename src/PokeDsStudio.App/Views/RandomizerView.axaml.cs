using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PokeDsStudio.App.ViewModels;

namespace PokeDsStudio.App.Views;

public partial class RandomizerView : UserControl
{
    private static readonly FilePickerFileType s_ndsFiles = new("ROM Nintendo DS") { Patterns = ["*.nds"] };
    private static readonly FilePickerFileType s_jsonFiles = new("Réglages PokeDsStudio") { Patterns = ["*.json"] };

    public RandomizerView()
    {
        InitializeComponent();
    }

    private RandomizerViewModel? ViewModel
    {
        get
        {
            return DataContext as RandomizerViewModel;
        }
    }

    private IStorageProvider? Storage
    {
        get
        {
            return TopLevel.GetTopLevel(this)?.StorageProvider;
        }
    }

    private void OnNewSeed(object? sender, RoutedEventArgs e)
    {
        ViewModel?.NewSeed();
    }

    private void OnApplyShareCode(object? sender, RoutedEventArgs e)
    {
        ViewModel?.ApplyShareCode();
    }

    private async void OnLoadSettingsAsync(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null || Storage is null)
        {
            return;
        }

        IReadOnlyList<IStorageFile> files = await Storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Ouvrir des réglages",
            FileTypeFilter = [s_jsonFiles],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            ViewModel.LoadJson(path);
        }
    }

    private async void OnSaveSettingsAsync(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null || Storage is null)
        {
            return;
        }

        IStorageFile? file = await Storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Enregistrer les réglages",
            SuggestedFileName = "reglages-randomizer.json",
            DefaultExtension = "json",
            FileTypeChoices = [s_jsonFiles],
        });
        if (file?.TryGetLocalPath() is { } path)
        {
            ViewModel.SaveJson(path);
        }
    }

    private async void OnRandomizeProjectAsync(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm)
        {
            await vm.RandomizeProjectAsync();
        }
    }

    private async void OnRandomizeBatchAsync(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null || Storage is null)
        {
            return;
        }

        IReadOnlyList<IStorageFolder> folders = await Storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = $"Dossier où créer les {ViewModel.BatchCount} ROM randomisées",
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } folder)
        {
            await ViewModel.RandomizeBatchAsync(folder);
        }
    }

    private async void OnRandomizeAsync(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null || Storage is null)
        {
            return;
        }

        IStorageFile? file = await Storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Enregistrer la ROM randomisée",
            SuggestedFileName = Path.GetFileNameWithoutExtension(ViewModel.SourceName) + $" (randomisée {ViewModel.Seed}).nds",
            DefaultExtension = "nds",
            FileTypeChoices = [s_ndsFiles],
        });
        if (file?.TryGetLocalPath() is not { } path)
        {
            return;
        }

        await ViewModel.RandomizeAsync(path);
    }
}
