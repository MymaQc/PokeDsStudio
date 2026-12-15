using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PokeDsStudio.App.ViewModels;

namespace PokeDsStudio.App.Views;

public partial class TrainerEditorView : UserControl
{
    private static readonly FilePickerFileType s_pngFiles = new("Image PNG") { Patterns = ["*.png"] };

    public TrainerEditorView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => _ = ViewModel?.LoadProgressionAsync();
        DataContextChanged += (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not null)
            {
                _ = ViewModel?.LoadProgressionAsync();
            }
        };
    }

    private TrainerEditorViewModel? ViewModel
    {
        get
        {
            return DataContext as TrainerEditorViewModel;
        }
    }

    private IStorageProvider? Storage
    {
        get
        {
            return TopLevel.GetTopLevel(this)?.StorageProvider;
        }
    }

    private void OnExportSprite(object? sender, RoutedEventArgs e)
    {
        ExportAsync(isAnimatedSheet: false);
    }

    private void OnExportSheet(object? sender, RoutedEventArgs e)
    {
        ExportAsync(isAnimatedSheet: true);
    }

    private async void ExportAsync(bool isAnimatedSheet)
    {
        if (ViewModel is not { } vm || Storage is null)
        {
            return;
        }

        IStorageFile? file = await Storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = isAnimatedSheet ? "Exporter la planche animée en PNG" : "Exporter le sprite en PNG",
            SuggestedFileName = $"{vm.SpriteFileName}{(isAnimatedSheet ? " planche" : "")}.png",
            DefaultExtension = "png",
            FileTypeChoices = [s_pngFiles],
        });
        if (file?.TryGetLocalPath() is { } path)
        {
            vm.ExportSprite(path, isAnimatedSheet);
        }
    }

    private async void OnImportSpriteAsync(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm || Storage is null)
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
