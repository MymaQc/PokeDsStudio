using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PokeDsStudio.App.ViewModels;

namespace PokeDsStudio.App.Views;

public partial class PokemonEditorView : UserControl
{
    private static readonly FilePickerFileType PngFiles = new("Image PNG") { Patterns = ["*.png"] };

    public PokemonEditorView() => InitializeComponent();

    private PokemonEditorViewModel? ViewModel => DataContext as PokemonEditorViewModel;
    private IStorageProvider? Storage => TopLevel.GetTopLevel(this)?.StorageProvider;

    private async void OnExportSprite(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { Selected: { } selected } vm || Storage is null)
            return;
        var file = await Storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Exporter le sprite en PNG",
            SuggestedFileName = $"{selected.Index:D3} {selected.Name} {(vm.SpriteBack ? "dos" : "face")}{(vm.ShowShiny ? " chromatique" : "")}.png",
            DefaultExtension = "png",
            FileTypeChoices = [PngFiles],
        });
        if (file?.TryGetLocalPath() is { } path)
            vm.ExportSprite(path);
    }

    private async void OnExportSheet(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { Selected: { } selected } vm || Storage is null)
            return;
        var file = await Storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Exporter la planche animée en PNG",
            SuggestedFileName = $"{selected.Index:D3} {selected.Name} {(vm.SpriteBack ? "dos" : "face")} planche.png",
            DefaultExtension = "png",
            FileTypeChoices = [PngFiles],
        });
        if (file?.TryGetLocalPath() is { } path)
            vm.ExportAnimatedSheet(path);
    }

    private async void OnImportSprite(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { Selected: not null } vm || Storage is null)
            return;
        var files = await Storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Importer un sprite PNG",
            FileTypeFilter = [PngFiles],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            vm.ImportSprite(path);
    }
}
