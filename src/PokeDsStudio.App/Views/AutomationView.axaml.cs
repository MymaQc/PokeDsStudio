using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using PokeDsStudio.App.ViewModels;
using PokeDsStudio.Automation;

namespace PokeDsStudio.App.Views;

public partial class AutomationView : UserControl
{
    public AutomationView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is AutomationViewModel vm)
        {
            vm.ConfirmUntrusted = ConfirmUntrustedAsync;
        }
    }

    private async Task<bool> ConfirmUntrustedAsync(string name)
    {
        return TopLevel.GetTopLevel(this) is Window window && await MessageDialog.ShowAsync(window, "Script venu d'ailleurs",
            $"« {name} » n'a pas été écrit dans cette application. Un script a accès à votre ordinateur : lisez-le, et ne l'exécutez que si vous faites confiance à son auteur.",
            null, "Exécuter", "Annuler");
    }

    private void OnOpenFolder(object? sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AutomationViewModel.Folder);
            Process.Start(new ProcessStartInfo(AutomationViewModel.Folder) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            if (DataContext is AutomationViewModel vm)
            {
                vm.Message = $"Dossier introuvable : {ex.Message}";
            }
        }
    }

    private async void OnDeleteAsync(object? sender, RoutedEventArgs e)
    {
        if (DataContext is AutomationViewModel { SelectedEntry: { } entry } vm && TopLevel.GetTopLevel(this) is Window window
            && await MessageDialog.ShowAsync(window, "Supprimer le script", $"Supprimer définitivement « {entry.Name} » ?", null, "Supprimer", "Annuler"))
        {
            vm.Delete();
        }
    }

    /// <summary>Puts the cursor where the compiler found the problem.</summary>
    private void OnProblemSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (ProblemList.SelectedItem is not ScriptProblem problem || CodeBox.Text is not { } text)
        {
            return;
        }

        int position = 0;
        for (int line = 1; line < problem.Line && position >= 0; line++)
        {
            position = text.IndexOf('\n', position) + 1;
        }

        CodeBox.CaretIndex = Math.Min(text.Length, position + problem.Column - 1);
        CodeBox.Focus();
    }
}
