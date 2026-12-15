using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PokeDsStudio.App.ViewModels;

namespace PokeDsStudio.App.Views;

public partial class TrainerEditorView : UserControl
{
    private static readonly FilePickerFileType PngFiles = new("Image PNG") { Patterns = ["*.png"] };

    public TrainerEditorView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => _ = ViewModel?.LoadProgressionAsync();
        DataContextChanged += (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not null)
                _ = ViewModel?.LoadProgressionAsync();
        };
    }

    private TrainerEditorViewModel? ViewModel => DataContext as TrainerEditorViewModel;
    private IStorageProvider? Storage => TopLevel.GetTopLevel(this)?.StorageProvider;

    private void OnExportSprite(object? sender, RoutedEventArgs e) => Export(animatedSheet: false);
    private void OnExportSheet(object? sender, RoutedEventArgs e) => Export(animatedSheet: true);

    private async void Export(bool animatedSheet)
    {
        if (ViewModel is not { } vm || Storage is null)
            return;
        var file = await Storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = animatedSheet ? "Exporter la planche animée en PNG" : "Exporter le sprite en PNG",
            SuggestedFileName = $"{vm.SpriteFileName}{(animatedSheet ? " planche" : "")}.png",
            DefaultExtension = "png",
            FileTypeChoices = [PngFiles],
        });
        if (file?.TryGetLocalPath() is { } path)
            vm.ExportSprite(path, animatedSheet);
    }

    private async void OnImportSprite(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm || Storage is null)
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
