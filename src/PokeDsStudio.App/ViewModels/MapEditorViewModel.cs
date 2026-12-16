using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Maps;

namespace PokeDsStudio.App.ViewModels;

/// <summary>
/// "Cartes" tab: top-down view of the maps (movement permissions) with their events
/// (NPCs, items, signposts, warps, triggers), movable with the mouse or keyboard.
/// </summary>
public partial class MapEditorViewModel : ObservableObject
{
    /// <summary>Maximum size of the map image, in pixels (width or height).</summary>
    private const int MaxImageSize = 4096;

    /// <summary>Target size (in pixels) for the initial display of a map.</summary>
    private const int FitSize = 480;

    private readonly RomProject _project;
    private readonly List<MapEntryViewModel> _all;
    private List<EncounterZone>? _zones;
    private Dictionary<int, FieldItem>? _visibleItems;
    private Dictionary<int, FieldItem>? _hiddenItems;
    private bool _isFitting;

    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private MapEntryViewModel? _selected;
    [ObservableProperty] private MapMarkerViewModel? _selectedMarker;
    [ObservableProperty] private Bitmap? _terrainImage;
    [ObservableProperty] private int _zoom = 12;
    [ObservableProperty] private string _hoverInfo = "";

    public MapWorld World { get; }
    public ObservableCollection<MapEntryViewModel> Maps { get; }

    /// <summary>Events of the selected map (markers of the view and list).</summary>
    public ObservableCollection<MapMarkerViewModel> Markers { get; } = [];
    public IReadOnlyList<LegendEntry> TerrainLegend { get; }
    public IReadOnlyList<LegendEntry> MarkerLegend { get; }
    public string Summary { get; }

    /// <summary>Opens the Encounters tab on an encounter file (provided by the main window).</summary>
    public Action<int>? OpenEncounters { get; set; }

    /// <summary>Opens the Scripts tab on a script: file, then number in the file (provided by the main window).</summary>
    public Action<int, int>? OpenScript { get; set; }

    /// <summary>The selected event runs a script of the area (and not a script shared by every area).</summary>
    public bool CanOpenScript
    {
        get
        {
            return OpenScript is not null && Selected is not null && SelectedMarker is { Event.Script: > 0 and < 2000 };
        }
    }

    public void ShowScript()
    {
        if (CanOpenScript)
        {
            OpenScript!(Selected!.Header.ScriptFile, SelectedMarker!.Event.Script);
        }
    }

    public MapLayout? Layout { get; private set; }

    /// <summary>Size of a tile on screen (zoom limited for large zones).</summary>
    public int TileSize
    {
        get
        {
            return Layout is null ? Zoom : Math.Max(2, Math.Min(Zoom, MaxImageSize / Math.Max(Layout.TilesWide, Layout.TilesHigh)));
        }
    }

    public double CanvasWidth
    {
        get
        {
            return (Layout?.TilesWide ?? 0) * TileSize;
        }
    }

    public double CanvasHeight
    {
        get
        {
            return (Layout?.TilesHigh ?? 0) * TileSize;
        }
    }

    public bool HasLayout
    {
        get
        {
            return Layout is not null;
        }
    }

    public bool HasNoLayout
    {
        get
        {
            return Selected is not null && Layout is null;
        }
    }

    public bool HasSelectedMarker
    {
        get
        {
            return SelectedMarker is not null;
        }
    }

    public MapEditorViewModel(RomProject project, MapWorld world)
    {
        _project = project;
        World = world;
        _all = world.Headers.Select(h => new MapEntryViewModel(this, h)).ToList();
        Maps = new ObservableCollection<MapEntryViewModel>(_all);
        Summary = $"{world.Headers.Count} cartes, {world.EventFileCount} fichiers d'événements";
        TerrainLegend =
        [
            new(TerrainColor(TileKind.Floor), "Sol praticable"),
            new(TerrainColor(TileKind.Obstacle), "Obstacle (mur, arbre…)"),
            new(TerrainColor(TileKind.Grass), "Hautes herbes"),
            new(TerrainColor(TileKind.Water), "Eau"),
            new(TerrainColor(TileKind.Ledge), "Rebord (saut)"),
            new(TerrainColor(TileKind.Door), "Porte / escalier"),
            new(TerrainColor(TileKind.Special), project.Game.Generation == 5 ? "Sol à rencontres (grotte, sable…)" : "Sol particulier (sable, neige, glace, grotte…)"),
        ];
        MarkerLegend = MapMarkerViewModel.Styles.Values
            .Select(s => new LegendEntry(s.Color, $"{s.Glyph}  {s.Label}")).ToList();
        // First "interesting" map: an outdoor location with characters.
        Selected = _all.FirstOrDefault(m => world.GetMatrix(m.Header.Matrix) is { HasHeaders: true }
                                            && world.GetEvents(m.Header.EventFile)?.OfKind(MapEventKind.Npc).Count() >= 3)
                                            ?? _all.FirstOrDefault();
    }

    // ------------------------------------------------------------------ Map list

    partial void OnFilterChanged(string value)
    {
        MapEntryViewModel? keep = Selected;
        Maps.Clear();
        foreach (MapEntryViewModel m in _all.Where(m => m.Matches(value)))
        {
            Maps.Add(m);
        }

        if (keep is not null && Maps.Contains(keep))
        {
            Selected = keep;
        }
    }

    partial void OnSelectedChanged(MapEntryViewModel? value)
    {
        Markers.Clear();
        SelectedMarker = null;
        Layout = value is null ? null : World.GetLayout(value.Header);
        // Zoom adapted to the size of the zone (without redrawing twice).
        if (Layout is { } l)
        {
            _isFitting = true;
            Zoom = Math.Clamp(FitSize / Math.Max(l.TilesWide, l.TilesHigh), 3, 16);
            _isFitting = false;
        }

        if (value is not null && World.GetEvents(value.Header.EventFile) is { } events)
        {
            foreach (MapEvent e in events.Events)
            {
                Markers.Add(new MapMarkerViewModel(this, e));
            }
        }

        RenderTerrain();
        OnPropertyChanged(nameof(Layout));
        OnPropertyChanged(nameof(HasLayout));
        OnPropertyChanged(nameof(HasNoLayout));
        OnPropertyChanged(nameof(MapTitle));
        OnPropertyChanged(nameof(MapDetails));
        OnPropertyChanged(nameof(EventCounts));
        OnPropertyChanged(nameof(HasWild));
        OnPropertyChanged(nameof(WildSummary));
        OnPropertyChanged(nameof(CanOpenEncounters));
        OnPropertyChanged(nameof(OffMapCount));
        OnPropertyChanged(nameof(FieldItemChoices));
        OnPropertyChanged(nameof(CanPlaceFieldItem));
        OnPropertyChanged(nameof(CanCreatePassage));
        EditMessage = "";
    }

    partial void OnSelectedMarkerChanged(MapMarkerViewModel? oldValue, MapMarkerViewModel? newValue)
    {
        oldValue?.RefreshSelection();
        newValue?.RefreshSelection();
        OnPropertyChanged(nameof(HasSelectedMarker));
        RefreshEditState();
    }

    partial void OnZoomChanged(int value)
    {
        if (_isFitting)
        {
            return;
        }

        RenderTerrain();
        foreach (MapMarkerViewModel m in Markers)
        {
            m.RefreshPosition();
        }
    }

    public string MapTitle
    {
        get
        {
            return Selected?.Name ?? "Aucune carte";
        }
    }

    public string MapDetails
    {
        get
        {
            if (Selected?.Header is not { } h)
            {
                return "";
            }

            var parts = new List<string> { $"En-tête n°{h.Index}" };
            if (h.InternalName is { Length: > 0 } n)
            {
                parts.Add(n);
            }

            parts.Add($"matrice n°{h.Matrix}");
            parts.Add($"événements n°{h.EventFile}");
            parts.Add($"scripts n°{h.ScriptFile}");
            if (Layout is { } l)
            {
                parts.Add($"{l.BlocksWide}×{l.BlocksHigh} bloc(s) de 32×32 cases");
            }

            return string.Join(" · ", parts);
        }
    }

    public string EventCounts
    {
        get
        {
            int Count(MapEventKind k)
            {
                return Markers.Count(m => m.Event.Kind == k);
            }

            return $"{Count(MapEventKind.Npc)} personnage(s), {Count(MapEventKind.Sign)} panneau(x)/objet(s) de décor, " +
                $"{Count(MapEventKind.Warp)} téléporteur(s), {Count(MapEventKind.Trigger)} déclencheur(s)";
        }
    }

    /// <summary>Events whose position is outside the displayed zone (or on a rail).</summary>
    public int OffMapCount
    {
        get
        {
            return Markers.Count(m => !m.IsVisible);
        }
    }

    // ------------------------------------------------------------------ Encounters

    public bool HasWild
    {
        get
        {
            return Selected?.Header.WildEncounters >= 0;
        }
    }

    public string WildSummary
    {
        get
        {
            if (Selected?.Header is not { } h)
            {
                return "";
            }

            if (h.WildEncounters < 0)
            {
                return "Aucune rencontre sauvage sur cette carte.";
            }

            try
            {
                _zones ??= _project.LoadEncounters(shouldIncludeLocationNames: false);
            }
            catch (Exception)
            {
                _zones = [];
            }

            EncounterZone? zone = _zones.FirstOrDefault(z => z.Index == h.WildEncounters);
            if (zone is null || !zone.HasEncounters)
            {
                return $"Fichier de rencontres n°{h.WildEncounters} (vide).";
            }

            IReadOnlyList<string> names = _project.PokemonNames;
            var species = zone.AllSlots.Select(s => s.Species).Where(s => s > 0 && s < names.Count).Distinct()
                .Select(s => names[s]).ToList();
            string shown = string.Join(", ", species.Take(8)) + (species.Count > 8 ? $"… (+{species.Count - 8})" : "");
            return $"Fichier de rencontres n°{h.WildEncounters} : {shown}";
        }
    }

    public bool CanOpenEncounters
    {
        get
        {
            return HasWild && OpenEncounters is not null;
        }
    }

    public void ShowEncounters()
    {
        if (Selected?.Header is { WildEncounters: >= 0 } h)
        {
            OpenEncounters?.Invoke(h.WildEncounters);
        }
    }

    // ------------------------------------------------------------------ Found items

    /// <summary>Item picked up through a script 7000+n (Poké Ball) or 8000+n (hidden item), if known.</summary>
    internal string? ItemLabel(int script)
    {
        if (_visibleItems is null)
        {
            _visibleItems = [];
            _hiddenItems = [];
            try
            {
                if (FieldItemData.IsSupported(_project))
                {
                    foreach (FieldItem it in _project.LoadFieldItems(shouldIncludeLocations: false))
                    {
                        (it.IsHidden ? _hiddenItems : _visibleItems)[it.Index] = it;
                    }
                }
            }
            catch (Exception) { /* item names are optional*/ }
        }

        FieldItem? item = script switch
        {
            >= 7000 and < 8000 => _visibleItems.GetValueOrDefault(script - 7000),
            >= 8000 and < 9000 => _hiddenItems!.GetValueOrDefault(script - 8000),
            _ => null,
        };
        if (item is null)
        {
            return null;
        }

        string name = item.Item < _project.ItemNames.Count ? _project.ItemNames[item.Item] : $"objet n°{item.Item}";
        return item.Quantity > 1 ? $"{name} ×{item.Quantity}" : name;
    }

    // ------------------------------------------------------------------ Navigation

    internal string HeaderLabel(int index)
    {
        return World.Header(index) is { } h ? $"{World.LocationName(h)} (en-tête n°{index}{(h.InternalName is { Length: > 0 } n ? $", {n}" : "")})" : $"en-tête n°{index} (inexistant)";
    }

    /// <summary>Opens the destination map of a warp and selects the arrival warp.</summary>
    public void GoToDestination(MapMarkerViewModel warp)
    {
        int target = warp.Event.DestinationHeader;
        int arrival = warp.Event.DestinationWarp;
        MapEntryViewModel? entry = _all.FirstOrDefault(m => m.Header.Index == target);
        if (entry is null)
        {
            return;
        }

        if (!Maps.Contains(entry))
        {
            Filter = "";
        }

        Selected = entry;
        SelectedMarker = Markers.Where(m => m.Event.Kind == MapEventKind.Warp).ElementAtOrDefault(arrival);
    }

    // ------------------------------------------------------------------ Modification

    public int ModifiedCount
    {
        get
        {
            return World.ModifiedCount;
        }
    }

    internal void NotifyModified()
    {
        OnPropertyChanged(nameof(ModifiedCount));
        OnPropertyChanged(nameof(IsInactiveWarp));
        Selected?.RefreshModified();
    }

    public void ApplyChanges()
    {
        World.SaveEvents();
        NotifyModified();
        RenderTerrain(); // the tiles of the created passages are written into the terrain
        // Encounters may have changed in their tab (applied just before): summary re-read on demand.
        _zones = null;
        OnPropertyChanged(nameof(WildSummary));
    }

    /// <summary>Information text about the hovered tile (coordinates in tiles within the displayed zone).</summary>
    public void Hover(int tx, int ty)
    {
        if (Layout is not { } l || tx < 0 || ty < 0 || tx >= l.TilesWide || ty >= l.TilesHigh)
        {
            HoverInfo = "";
            return;
        }

        int bx = tx / MapLayout.BlockSize;
        int by = ty / MapLayout.BlockSize;
        int map = l.MapAt(bx, by);
        MapTerrain? terrain = map >= 0 ? World.GetTerrain(map) : null;
        int lx = tx % MapLayout.BlockSize;
        int ly = ty % MapLayout.BlockSize;
        string kind = terrain is null ? "aucune donnée" : KindName(terrain.KindAt(lx, ly));
        string raw = terrain is null || lx >= terrain.Width || ly >= terrain.Height ? ""
            : World.Generation == 5
                ? $" (type 0x{terrain.Raw[ly * terrain.Width + lx] & 0xFFFF:X2}, attributs 0x{terrain.Raw[ly * terrain.Width + lx] >> 16:X2})"
                : $" (comportement 0x{terrain.Raw[ly * terrain.Width + lx] & 0xFF:X2}{((terrain.Raw[ly * terrain.Width + lx] & 0x8000) != 0 ? ", bloquant" : "")})";
        HoverInfo = $"Case ({l.OriginX + tx}, {l.OriginY + ty}) · bloc n°{map} : {kind}{raw}";
    }

    private static string KindName(TileKind k)
    {
        return k switch
        {
            TileKind.Floor => "sol",
            TileKind.Obstacle => "obstacle",
            TileKind.Grass => "hautes herbes",
            TileKind.Water => "eau",
            TileKind.Ledge => "rebord",
            TileKind.Door => "porte / escalier",
            TileKind.Special => "sol particulier",
            _ => "vide",
        };
    }

    // ------------------------------------------------------------------ Terrain rendering

    internal static Color TerrainColor(TileKind k)
    {
        return k switch
        {
            TileKind.Floor => Color.Parse("#D8D0BC"),
            TileKind.Obstacle => Color.Parse("#5F6570"),
            TileKind.Grass => Color.Parse("#58A64A"),
            TileKind.Water => Color.Parse("#4C8FD6"),
            TileKind.Ledge => Color.Parse("#E2B33C"),
            TileKind.Door => Color.Parse("#A0522D"),
            TileKind.Special => Color.Parse("#C9B98A"),
            _ => s_empty,
        };
    }

    private void RenderTerrain()
    {
        Bitmap? old = TerrainImage;
        TerrainImage = Layout is { } l ? Render(l, TileSize) : null;
        old?.Dispose();
        OnPropertyChanged(nameof(TileSize));
        OnPropertyChanged(nameof(CanvasWidth));
        OnPropertyChanged(nameof(CanvasHeight));
    }

    private static readonly Color s_empty = Color.FromArgb(0, 0, 0, 0);
    private static readonly Color s_unknown = Color.Parse("#9AA0A6");
    private static readonly Color s_neighbour = Color.Parse("#8A8A8A");
    private static readonly uint s_blockLine = Bgra(Color.FromArgb(255, 40, 40, 48));

    private Bitmap Render(MapLayout l, int ts)
    {
        int w = l.TilesWide * ts;
        int h = l.TilesHigh * ts;
        int[] pixels = new int[w * h];
        var palette = new Dictionary<(TileKind, bool), (uint Fill, uint Grid)>();
        (uint, uint) Paint(TileKind kind, bool isOwn, bool isKnown)
        {
            if (palette.TryGetValue((isKnown ? kind : (TileKind)255, isOwn), out (uint Fill, uint Grid) p))
            {
                return p;
            }

            Color c = isKnown ? TerrainColor(kind) : s_unknown;
            if (!isOwn && c.A > 0)
            {
                c = Mix(c, s_neighbour, 0.55);
            }

            p = (Bgra(c), c.A == 0 ? 0u : Bgra(Mix(c, Colors.Black, 0.12)));
            palette[(isKnown ? kind : (TileKind)255, isOwn)] = p;
            return p;
        }

        for (int by = 0; by < l.BlocksHigh; by++)
        {
            for (int bx = 0; bx < l.BlocksWide; bx++)
            {
                int map = l.MapAt(bx, by);
                if (map < 0)
                {
                    continue; // empty block: transparent
                }

                MapTerrain? terrain = World.GetTerrain(map);
                bool isOwn = l.IsOwn(bx, by);
                for (int ty = 0; ty < MapLayout.BlockSize; ty++)
                {
                    for (int tx = 0; tx < MapLayout.BlockSize; tx++)
                    {
                        (uint fill, uint grid) = Paint(terrain?.KindAt(tx, ty) ?? TileKind.None, isOwn, terrain is not null);
                        FillTile(pixels, w, (bx * MapLayout.BlockSize + tx) * ts, (by * MapLayout.BlockSize + ty) * ts, ts,
                            fill, grid, tx == MapLayout.BlockSize - 1, ty == MapLayout.BlockSize - 1);
                    }
                }
            }
        }

        var bitmap = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using (ILockedFramebuffer fb = bitmap.Lock())
        {
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(pixels, y * w, fb.Address + y * fb.RowBytes, w);
            }
        }

        return bitmap;
    }

    /// <summary>Fills a tile, with a grid line (stronger on block borders).</summary>
    private static void FillTile(int[] px, int stride, int x0, int y0, int ts, uint fill, uint grid, bool isRightBlocked, bool isBottomBlocked)
    {
        bool hasLines = ts >= 6;
        for (int y = 0; y < ts; y++)
        {
            int row = (y0 + y) * stride + x0;
            for (int x = 0; x < ts; x++)
            {
                uint v = fill;
                if ((isRightBlocked && x == ts - 1) || (isBottomBlocked && y == ts - 1))
                {
                    v = s_blockLine;
                }
                else if (hasLines && (x == ts - 1 || y == ts - 1))
                {
                    v = grid;
                }

                px[row + x] = (int)v;
            }
        }
    }

    private static Color Mix(Color a, Color b, double t)
    {
        return Color.FromArgb(a.A,
            (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    }

    private static uint Bgra(Color c)
    {
        return (uint)(c.A << 24 | c.R << 16 | c.G << 8 | c.B);
    }
}

/// <summary>Row of an event's record.</summary>
public sealed record PropertyRow(string Name, string Value);

/// <summary>Legend entry: color and label.</summary>
public sealed record LegendEntry(Color Color, string Label)
{
    public IBrush Brush { get; } = new ImmutableSolidColorBrush(Color);
}

/// <summary>A map of the list (one header).</summary>
public partial class MapEntryViewModel : ObservableObject
{
    private readonly MapEditorViewModel _owner;

    public MapHeader Header { get; }
    public string Name { get; }

    public string Number
    {
        get
        {
            return $"n°{Header.Index}";
        }
    }

    public string Details { get; }

    public MapEntryViewModel(MapEditorViewModel owner, MapHeader header)
    {
        _owner = owner;
        Header = header;
        Name = owner.World.LocationName(header);
        Details = header.InternalName is { Length: > 0 } n ? $"{n} · événements n°{header.EventFile}" : $"événements n°{header.EventFile}";
    }

    public bool IsModified
    {
        get
        {
            return _owner.World.IsModified(Header.EventFile);
        }
    }

    public string ModifiedMark
    {
        get
        {
            return IsModified ? "●" : "";
        }
    }

    internal void RefreshModified()
    {
        OnPropertyChanged(nameof(IsModified));
        OnPropertyChanged(nameof(ModifiedMark));
    }

    public bool Matches(string filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return true;
        }

        filter = filter.Trim();
        return Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || (Header.InternalName?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false)
            || Header.Index.ToString() == filter.TrimStart('n', '°', '#');
    }
}

/// <summary>An event of the map: marker on the view, list row and properties record.</summary>
public partial class MapMarkerViewModel : ObservableObject
{
    /// <summary>Marker categories (color, letter, legend label).</summary>
    public enum Category
    {
        Npc,
        Trainer,
        Item,
        HiddenItem,
        Sign,
        Warp,
        Trigger,
    }

    public sealed record Style(Color Color, string Glyph, string Label, bool HasDarkText = false);

    public static readonly IReadOnlyDictionary<Category, Style> Styles = new Dictionary<Category, Style>
    {
        [Category.Npc] = new(Color.Parse("#1E78D6"), "P", "Personnage (PNJ)"),
        [Category.Trainer] = new(Color.Parse("#D63A3A"), "D", "Dresseur"),
        [Category.Item] = new(Color.Parse("#F2C428"), "O", "Objet (Poké Ball au sol)", true),
        [Category.HiddenItem] = new(Color.Parse("#E8892B"), "C", "Objet caché"),
        [Category.Sign] = new(Color.Parse("#2E9E4F"), "!", "Panneau / décor interactif"),
        [Category.Warp] = new(Color.Parse("#8E3FC0"), "T", "Téléporteur (porte, sortie)"),
        [Category.Trigger] = new(Color.Parse("#E5603A"), "Z", "Zone de déclenchement"),
    };

    private readonly MapEditorViewModel _owner;

    public MapEvent Event { get; }
    public Category Kind { get; }

    public Style Look
    {
        get
        {
            return Styles[Kind];
        }
    }

    public IBrush Fill { get; }

    public IBrush GlyphBrush
    {
        get
        {
            return Look.HasDarkText ? Brushes.Black : Brushes.White;
        }
    }

    public string Glyph
    {
        get
        {
            return Look.Glyph;
        }
    }

    public MapMarkerViewModel(MapEditorViewModel owner, MapEvent e)
    {
        _owner = owner;
        Event = e;
        Kind = e.Kind switch
        {
            MapEventKind.Npc when e.Script is >= 7000 and < 8000 => Category.Item,
            MapEventKind.Npc when e.Type == 1 || e.SightRange > 0 && e.Script is >= 3000 and < 5000 => Category.Trainer,
            MapEventKind.Npc => Category.Npc,
            MapEventKind.Sign when e.Script is >= 8000 and < 9000 => Category.HiddenItem,
            MapEventKind.Sign => Category.Sign,
            MapEventKind.Warp => Category.Warp,
            _ => Category.Trigger,
        };
        Color c = Look.Color;
        Fill = new ImmutableSolidColorBrush(Kind == Category.Trigger ? Color.FromArgb(110, c.R, c.G, c.B) : c);
    }

    // --- Position on the view ---

    private int TileSize
    {
        get
        {
            return _owner.TileSize;
        }
    }

    private MapLayout? Layout
    {
        get
        {
            return _owner.Layout;
        }
    }

    public bool IsVisible
    {
        get
        {
            return Event.CanMove && Layout is { } l && l.Contains(Event.X, Event.Y);
        }
    }

    public double Left
    {
        get
        {
            return Layout is { } l ? (Event.X - l.OriginX) * TileSize : 0;
        }
    }

    public double Top
    {
        get
        {
            return Layout is { } l ? (Event.Y - l.OriginY) * TileSize : 0;
        }
    }

    public double Width
    {
        get
        {
            return Math.Max(1, Event.Width) * TileSize;
        }
    }

    public double Height
    {
        get
        {
            return Math.Max(1, Event.Height) * TileSize;
        }
    }

    public double GlyphSize
    {
        get
        {
            return Math.Max(7, TileSize * 0.7);
        }
    }

    public CornerRadius Corner
    {
        get
        {
            return Kind is Category.Npc or Category.Trainer or Category.Item
                ? new CornerRadius(TileSize / 2.0) : new CornerRadius(Kind == Category.Trigger ? 0 : 2);
        }
    }

    public bool IsSelected
    {
        get
        {
            return ReferenceEquals(_owner.SelectedMarker, this);
        }
    }

    private static readonly IBrush s_selectedOutline = new ImmutableSolidColorBrush(Color.Parse("#00E5FF"));
    private static readonly IBrush s_normalOutline = new ImmutableSolidColorBrush(Color.FromArgb(200, 20, 20, 24));

    public IBrush Outline
    {
        get
        {
            return IsSelected ? s_selectedOutline : s_normalOutline;
        }
    }

    public Thickness OutlineThickness
    {
        get
        {
            return IsSelected ? new Thickness(Math.Max(2, TileSize / 4.0)) : new Thickness(1);
        }
    }

    public int ZIndex
    {
        get
        {
            return IsSelected ? 10 : Kind == Category.Trigger ? 0 : 1;
        }
    }

    internal void RefreshSelection()
    {
        OnPropertyChanged(nameof(IsSelected));
        OnPropertyChanged(nameof(Outline));
        OnPropertyChanged(nameof(OutlineThickness));
        OnPropertyChanged(nameof(ZIndex));
    }

    internal void RefreshPosition()
    {
        OnPropertyChanged(nameof(Left));
        OnPropertyChanged(nameof(Top));
        OnPropertyChanged(nameof(Width));
        OnPropertyChanged(nameof(Height));
        OnPropertyChanged(nameof(GlyphSize));
        OnPropertyChanged(nameof(Corner));
        OnPropertyChanged(nameof(OutlineThickness));
        OnPropertyChanged(nameof(IsVisible));
        OnPropertyChanged(nameof(PositionText));
    }

    // --- Editing ---

    public bool CanMove
    {
        get
        {
            return Event.CanMove;
        }
    }

    public int MaxCoordinate
    {
        get
        {
            return Event.MaxCoordinate;
        }
    }

    public int X
    {
        get
        {
            return Event.X;
        }
        set
        {
            MoveTo(value, Event.Y);
        }
    }

    public int Y
    {
        get
        {
            return Event.Y;
        }
        set
        {
            MoveTo(Event.X, value);
        }
    }

    /// <summary>Moves the event (absolute coordinates, in tiles).</summary>
    public void MoveTo(int x, int y)
    {
        if (!CanMove)
        {
            return;
        }

        x = Math.Clamp(x, 0, Event.MaxCoordinate);
        y = Math.Clamp(y, 0, Event.MaxCoordinate);
        if (x == Event.X && y == Event.Y)
        {
            return;
        }

        Event.X = x;
        Event.Y = y;
        OnPropertyChanged(nameof(X));
        OnPropertyChanged(nameof(Y));
        RefreshPosition();
        _owner.NotifyModified();
    }

    // --- Record ---

    public string Title
    {
        get
        {
            return Kind switch
            {
                Category.Item => $"Poké Ball n°{Event.Script - 7000}" + (_owner.ItemLabel(Event.Script) is { } it ? $" : {it}" : ""),
                Category.HiddenItem => $"Objet caché n°{Event.Script - 8000}" + (_owner.ItemLabel(Event.Script) is { } it ? $" : {it}" : ""),
                Category.Trainer => $"Dresseur (PNJ n°{Event.NpcId})",
                Category.Npc => $"Personnage n°{Event.NpcId}",
                Category.Sign => $"Panneau / décor n°{Event.Index}",
                Category.Warp => $"Téléporteur n°{Event.Index}",
                _ => $"Déclencheur n°{Event.Index}",
            };
        }
    }

    public string KindLabel
    {
        get
        {
            return Look.Label;
        }
    }

    public string PositionText
    {
        get
        {
            return !Event.CanMove ? "sur rail"
                : IsVisible ? $"({Event.X}, {Event.Y})" : $"({Event.X}, {Event.Y}) · hors de la zone affichée";
        }
    }

    public string ListLabel
    {
        get
        {
            return Kind == Category.Warp
                ? $"{Title} → {(_owner.World.Header(Event.DestinationHeader) is { } h ? _owner.World.LocationName(h) : "?")}"
                : Title;
        }
    }

    public bool IsWarp
    {
        get
        {
            return Kind == Category.Warp;
        }
    }

    public string DestinationText
    {
        get
        {
            return IsWarp
                ? $"{_owner.HeaderLabel(Event.DestinationHeader)}, arrivée sur son téléporteur n°{Event.DestinationWarp}"
                : "";
        }
    }

    public bool CanGoToDestination
    {
        get
        {
            return IsWarp && _owner.World.Header(Event.DestinationHeader) is not null;
        }
    }

    public void GoToDestination()
    {
        _owner.GoToDestination(this);
    }

    public string RailNote
    {
        get
        {
            return Event.CanMove ? "" : "Événement « sur rail » (Gen 5) : sa position ne suit pas la grille et n'est pas modifiable ici.";
        }
    }

    public bool IsOnRail
    {
        get
        {
            return !Event.CanMove;
        }
    }

    /// <summary>Read-only properties (label, value).</summary>
    public IReadOnlyList<PropertyRow> Properties
    {
        get
        {
            var list = new List<PropertyRow>();
            void Add(string k, string v)
            {
                list.Add(new(k, v));
            }

            switch (Event.Kind)
            {
                case MapEventKind.Npc:
                {
                    Add("N° de personnage", Event.NpcId.ToString());
                    Add("Type", Event.Type == 1 ? "1 (dresseur)" : Event.Type.ToString());
                    if (Event.Flag != 0)
                    {
                        Add("Drapeau (hexa)", $"0x{Event.Flag:X}");
                    }

                    break;
                }
                case MapEventKind.Sign:
                {
                    Add("Type", Event.Type.ToString());
                    break;
                }
                case MapEventKind.Warp:
                {
                    Add("Mène à", _owner.HeaderLabel(Event.DestinationHeader));
                    if (Event.Width > 1 || Event.Height > 1)
                    {
                        Add("Taille", $"{Event.Width}×{Event.Height} cases");
                    }

                    break;
                }
                case MapEventKind.Trigger:
                {
                    Add("Taille", $"{Event.Width}×{Event.Height} cases");
                    Add("Variable (hexa)", $"0x{Event.Variable:X4}");
                    break;
                }
            }

            return list;
        }
    }
}
