using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PokeDsStudio.App.ViewModels;

namespace PokeDsStudio.App.Views;

public partial class PokemonEditorView : UserControl
{
    private static readonly FilePickerFileType s_pngFiles = new("Image PNG") { Patterns = ["*.png"] };

    public PokemonEditorView()
    {
        InitializeComponent();
    }

    private PokemonEditorViewModel? ViewModel
    {
        get
        {
            return DataContext as PokemonEditorViewModel;
        }
    }

    private IStorageProvider? Storage
    {
        get
        {
            return TopLevel.GetTopLevel(this)?.StorageProvider;
        }
    }

    private async void OnExportSpriteAsync(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { Selected: { } selected } vm || Storage is null)
        {
            return;
        }

        IStorageFile? file = await Storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Exporter le sprite en PNG",
            SuggestedFileName = $"{selected.Index:D3} {selected.Name} {(vm.IsSpriteBack ? "dos" : "face")}{(vm.ShowShiny ? " chromatique" : "")}.png",
            DefaultExtension = "png",
            FileTypeChoices = [s_pngFiles],
        });
        if (file?.TryGetLocalPath() is { } path)
        {
            vm.ExportSprite(path);
        }
    }

    private async void OnExportSheetAsync(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { Selected: { } selected } vm || Storage is null)
        {
            return;
        }

        IStorageFile? file = await Storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Exporter la planche animée en PNG",
            SuggestedFileName = $"{selected.Index:D3} {selected.Name} {(vm.IsSpriteBack ? "dos" : "face")} planche.png",
            DefaultExtension = "png",
            FileTypeChoices = [s_pngFiles],
        });
        if (file?.TryGetLocalPath() is { } path)
        {
            vm.ExportAnimatedSheet(path);
        }
    }

    private async void OnImportSpriteAsync(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { Selected: not null } vm || Storage is null)
        {
            return;
        }

        IReadOnlyList<IStorageFile> files = await Storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Importer un sprite PNG",
            FileTypeFilter = [s_pngFiles],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            vm.ImportSprite(path);
        }
    }
}
