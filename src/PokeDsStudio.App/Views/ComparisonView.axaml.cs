using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PokeDsStudio.App.ViewModels;

namespace PokeDsStudio.App.Views;

public partial class ComparisonView : UserControl
{
    public ComparisonView()
    {
        InitializeComponent();
    }

    private ComparisonViewModel? ViewModel
    {
        get
        {
            return DataContext as ComparisonViewModel;
        }
    }

    private async void OnRefreshAsync(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm)
        {
            await vm.RefreshAsync();
        }
    }

    private async void OnExportAsync(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        if (!vm.HasResult)
        {
            await vm.RefreshAsync();
        }

        IStorageFile? file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Enregistrer la comparaison",
            SuggestedFileName = "comparaison.md",
            DefaultExtension = "md",
            FileTypeChoices = [new FilePickerFileType("Markdown") { Patterns = ["*.md"] }],
        });
        if (file?.TryGetLocalPath() is { } path)
        {
            await File.WriteAllTextAsync(path, vm.ToMarkdown());
        }
    }
}
