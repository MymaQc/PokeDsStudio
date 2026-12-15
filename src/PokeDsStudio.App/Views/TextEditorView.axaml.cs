using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PokeDsStudio.App.ViewModels;

namespace PokeDsStudio.App.Views;

public partial class TextEditorView : UserControl
{
    private static readonly FilePickerFileType CsvFiles = new("Tableur CSV") { Patterns = ["*.csv"] };

    public TextEditorView() => InitializeComponent();

    private TextEditorViewModel? ViewModel => DataContext as TextEditorViewModel;
    private IStorageProvider? Storage => TopLevel.GetTopLevel(this)?.StorageProvider;

    private void OnSearch(object? sender, RoutedEventArgs e) => ViewModel?.Search();
    private void OnCheckBank(object? sender, RoutedEventArgs e) => ViewModel?.CheckBank();

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            ViewModel?.Search();
    }

    private void OnReplaceAll(object? sender, RoutedEventArgs e) => ViewModel?.ReplaceAll();

    private async void OnExportCsv(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null || Storage is null)
            return;
        var file = await Storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Exporter tous les textes",
            SuggestedFileName = "textes.csv",
            DefaultExtension = "csv",
            FileTypeChoices = [CsvFiles],
        });
        if (file?.TryGetLocalPath() is { } path)
            ViewModel.SearchStatus = Try(() => ViewModel.ExportCsv(path));
    }

    private async void OnImportCsv(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null || Storage is null)
            return;
        var files = await Storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Importer des textes",
            FileTypeFilter = [CsvFiles],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            ViewModel.SearchStatus = Try(() => ViewModel.ImportCsv(path));
    }

    private static string Try(Func<string> action)
    {
        try { return action(); }
        catch (Exception ex) { return $"Erreur : {ex.Message}"; }
    }
}
