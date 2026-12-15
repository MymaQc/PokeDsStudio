using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PokeDsStudio.App.ViewModels;

namespace PokeDsStudio.App.Views;

public partial class FileExplorerView : UserControl
{
    public FileExplorerView() => InitializeComponent();

    private FileExplorerViewModel? ViewModel => DataContext as FileExplorerViewModel;

    private async void OnExtract(object? sender, RoutedEventArgs e)
    {
        if (ViewModel?.CurrentData() is not { } current || TopLevel.GetTopLevel(this) is not { } top)
            return;
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Extraire le fichier",
            SuggestedFileName = current.SuggestedName,
        });
        if (file?.TryGetLocalPath() is { } path)
            await File.WriteAllBytesAsync(path, current.Data);
    }

    private async void OnReplace(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { HasFile: true } vm || TopLevel.GetTopLevel(this) is not { } top)
            return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = vm.HasMember ? "Remplacer le fichier de l'archive par…" : "Remplacer le fichier par…",
            AllowMultiple = false,
        });
        if (files.Count == 1 && files[0].TryGetLocalPath() is { } path)
            await vm.ReplaceCurrentAsync(await File.ReadAllBytesAsync(path));
    }
}
