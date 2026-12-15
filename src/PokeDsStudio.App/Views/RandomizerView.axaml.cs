using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PokeDsStudio.App.ViewModels;

namespace PokeDsStudio.App.Views;

public partial class RandomizerView : UserControl
{
    private static readonly FilePickerFileType NdsFiles = new("ROM Nintendo DS") { Patterns = ["*.nds"] };
    private static readonly FilePickerFileType JsonFiles = new("Réglages PokeDsStudio") { Patterns = ["*.json"] };

    public RandomizerView() => InitializeComponent();

    private RandomizerViewModel? ViewModel => DataContext as RandomizerViewModel;
    private IStorageProvider? Storage => TopLevel.GetTopLevel(this)?.StorageProvider;

    private void OnNewSeed(object? sender, RoutedEventArgs e) => ViewModel?.NewSeed();
    private void OnApplyShareCode(object? sender, RoutedEventArgs e) => ViewModel?.ApplyShareCode();

    private async void OnLoadSettings(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null || Storage is null)
            return;
        var files = await Storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Ouvrir des réglages",
            FileTypeFilter = [JsonFiles],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            ViewModel.LoadJson(path);
    }

    private async void OnSaveSettings(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null || Storage is null)
            return;
        var file = await Storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Enregistrer les réglages",
            SuggestedFileName = "reglages-randomizer.json",
            DefaultExtension = "json",
            FileTypeChoices = [JsonFiles],
        });
        if (file?.TryGetLocalPath() is { } path)
            ViewModel.SaveJson(path);
    }

    private async void OnRandomizeProject(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm)
            await vm.RandomizeProjectAsync();
    }

    private async void OnRandomizeBatch(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null || Storage is null)
            return;
        var folders = await Storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = $"Dossier où créer les {ViewModel.BatchCount} ROM randomisées",
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } folder)
            await ViewModel.RandomizeBatchAsync(folder);
    }

    private async void OnRandomize(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null || Storage is null)
            return;
        var file = await Storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Enregistrer la ROM randomisée",
            SuggestedFileName = Path.GetFileNameWithoutExtension(ViewModel.SourceName) + $" (randomisée {ViewModel.Seed}).nds",
            DefaultExtension = "nds",
            FileTypeChoices = [NdsFiles],
        });
        if (file?.TryGetLocalPath() is not { } path)
            return;
        await ViewModel.RandomizeAsync(path);
    }
}
