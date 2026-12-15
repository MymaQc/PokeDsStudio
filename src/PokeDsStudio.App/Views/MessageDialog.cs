using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PokeDsStudio.App.Views;

/// <summary>
/// Simple dialog box: a message, an optional list (detected problems…) and one or two
/// buttons. <see cref="ShowAsync"/> returns true if the user chose the main button.
/// </summary>
public sealed class MessageDialog : Window
{
    private bool _isConfirmed;

    private MessageDialog(string title, string message, IReadOnlyList<string>? items, string primary, string? secondary)
    {
        Title = title;
        Width = 640;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 640;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        if (secondary is not null)
        {
            var cancel = new Button { Content = secondary, IsCancel = true };
            cancel.Click += (_, _) => Close();
            buttons.Children.Add(cancel);
        }

        var ok = new Button { Content = primary, IsDefault = true, Classes = { "accent" } };
        ok.Click += (_, _) =>
        {
            _isConfirmed = true;
            Close();
        };
        buttons.Children.Add(ok);

        var root = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        var body = new StackPanel { Spacing = 12, Margin = new Thickness(0, 0, 0, 16) };
        body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        if (items is { Count: > 0 })
        {
            var list = new StackPanel { Spacing = 6 };
            foreach (string item in items)
            {
                list.Children.Add(new TextBlock { Text = item, TextWrapping = TextWrapping.Wrap });
            }

            body.Children.Add(new ScrollViewer { Content = list, MaxHeight = 420 });
        }

        root.Children.Add(body);
        Content = root;
    }

    public static async Task<bool> ShowAsync(Window owner, string title, string message,
        IReadOnlyList<string>? items = null, string primary = "OK", string? secondary = null)
    {
        var dialog = new MessageDialog(title, message, items, primary, secondary);
        await dialog.ShowDialog(owner);
        return dialog._isConfirmed;
    }
}
