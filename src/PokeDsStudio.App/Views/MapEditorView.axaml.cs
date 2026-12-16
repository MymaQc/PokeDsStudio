using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using PokeDsStudio.App.ViewModels;

namespace PokeDsStudio.App.Views;

/// <summary>View of the Maps tab: selection, drag and drop and keyboard movement of the markers.</summary>
public partial class MapEditorView : UserControl
{
    private MapMarkerViewModel? _dragged;

    /// <summary>Marker tile grabbed by the mouse (for multi-tile triggers).</summary>
    private (int X, int Y) _grab;

    public MapEditorView()
    {
        InitializeComponent();
        Surface.PointerPressed += OnPointerPressed;
        Surface.PointerMoved += OnPointerMoved;
        Surface.PointerReleased += OnPointerReleased;
        Surface.PointerExited += (_, _) => ViewModel?.Hover(-1, -1);
        Surface.KeyDown += OnSurfaceKeyDown;
    }

    private MapEditorViewModel? ViewModel
    {
        get
        {
            return DataContext as MapEditorViewModel;
        }
    }

    private (int X, int Y)? TileAt(PointerEventArgs e)
    {
        if (ViewModel is not { Layout: not null } vm)
        {
            return null;
        }

        Point p = e.GetPosition(Surface);
        return ((int)Math.Floor(p.X / vm.TileSize), (int)Math.Floor(p.Y / vm.TileSize));
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel is not { Layout: { } layout } vm || !e.GetCurrentPoint(Surface).Properties.IsLeftButtonPressed)
        {
            return;
        }

        Surface.Focus();
        if ((e.Source as StyledElement)?.DataContext is not MapMarkerViewModel marker)
        {
            return;
        }

        vm.SelectedMarker = marker;
        e.Handled = true;
        if (!marker.CanMove || TileAt(e) is not { } tile)
        {
            return;
        }

        _dragged = marker;
        _grab = (layout.OriginX + tile.X - marker.X, layout.OriginY + tile.Y - marker.Y);
        e.Pointer.Capture(Surface);
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (ViewModel is not { Layout: { } layout } vm || TileAt(e) is not { } tile)
        {
            return;
        }

        vm.Hover(tile.X, tile.Y);
        if (_dragged is null)
        {
            return;
        }
        // The marker stays within the displayed zone.
        int x = Math.Clamp(layout.OriginX + tile.X - _grab.X, layout.OriginX, layout.OriginX + layout.TilesWide - 1);
        int y = Math.Clamp(layout.OriginY + tile.Y - _grab.Y, layout.OriginY, layout.OriginY + layout.TilesHigh - 1);
        _dragged.MoveTo(x, y);
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragged is null)
        {
            return;
        }

        _dragged = null;
        e.Pointer.Capture(null);
    }

    /// <summary>Arrow keys: move the selected event by one tile.</summary>
    private void OnSurfaceKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel?.SelectedMarker is not { CanMove: true } m)
        {
            return;
        }

        (int dx, int dy) = e.Key switch
        {
            Key.Left => (-1, 0),
            Key.Right => (1, 0),
            Key.Up => (0, -1),
            Key.Down => (0, 1),
            _ => (0, 0),
        };
        if (dx == 0 && dy == 0)
        {
            return;
        }

        m.MoveTo(m.X + dx, m.Y + dy);
        e.Handled = true;
    }

    private void OnOpenEncounters(object? sender, RoutedEventArgs e)
    {
        ViewModel?.ShowEncounters();
    }

    private void OnOpenScript(object? sender, RoutedEventArgs e)
    {
        ViewModel?.ShowScript();
    }

    private void OnDuplicate(object? sender, RoutedEventArgs e)
    {
        ViewModel?.DuplicateSelected();
    }

    private void OnDelete(object? sender, RoutedEventArgs e)
    {
        ViewModel?.DeleteSelected();
    }

    private void OnActivateWarp(object? sender, RoutedEventArgs e)
    {
        ViewModel?.ActivateWarp();
    }

    private void OnCreatePassage(object? sender, RoutedEventArgs e)
    {
        ViewModel?.CreatePassage();
        ScrollToSelected();
    }

    private void OnPlaceFieldItem(object? sender, RoutedEventArgs e)
    {
        ViewModel?.PlaceFieldItem();
        ScrollToSelected();
    }

    /// <summary>Scrolls the view to the selected event.</summary>
    private void ScrollToSelected()
    {
        if (ViewModel?.SelectedMarker is { IsVisible: true } placed)
        {
            MapScroll.Offset = new Vector(Math.Max(0, placed.Left - MapScroll.Viewport.Width / 2),
                Math.Max(0, placed.Top - MapScroll.Viewport.Height / 2));
        }
    }

    private void OnGoToDestination(object? sender, RoutedEventArgs e)
    {
        if (ViewModel?.SelectedMarker is not { } warp)
        {
            return;
        }

        warp.GoToDestination();
        // Scrolls the view to the arrival warp.
        if (ViewModel.SelectedMarker is { IsVisible: true } arrival)
        {
            MapScroll.Offset = new Vector(Math.Max(0, arrival.Left - MapScroll.Viewport.Width / 2),
                Math.Max(0, arrival.Top - MapScroll.Viewport.Height / 2));
        }
    }
}
