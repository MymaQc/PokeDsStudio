using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core.Maps;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Pickable item from another map, offered to be placed on the displayed map.</summary>
public sealed record FieldItemChoice(int File, MapEvent Event, string Label)
{
    public override string ToString()
    {
        return Label;
    }
}

/// <summary>Maps tab: adding (copy), deleting and placing found items.</summary>
public partial class MapEditorViewModel
{
    [ObservableProperty] private string _editMessage = "";
    [ObservableProperty] private FieldItemChoice? _selectedFieldItem;
    private List<FieldItemChoice>? _fieldItemChoices;

    private int? CurrentFile
    {
        get
        {
            return Selected?.Header.EventFile;
        }
    }

    private MapEventFile? CurrentEvents
    {
        get
        {
            return CurrentFile is { } f ? World.GetEvents(f) : null;
        }
    }

    /// <summary>
    /// Copy possible: event on the grid, free spot in the map. Not for items or trainers: their
    /// copy would share the flag (picked up or defeated only once for both).
    /// </summary>
    public bool CanDuplicate
    {
        get
        {
            return SelectedMarker is { CanMove: true } m && CurrentFile is { } f
                && m.Kind is not (MapMarkerViewModel.Category.Item or MapMarkerViewModel.Category.HiddenItem or MapMarkerViewModel.Category.Trainer)
                && World.CanAdd(f, m.Event.Kind);
        }
    }

    public bool CanDelete
    {
        get
        {
            return SelectedMarker is not null && CurrentEvents is { IsParsed: true };
        }
    }

    public string DuplicateHint
    {
        get
        {
            return SelectedMarker is not { } m ? ""
                : !m.CanMove ? "Les événements sur rail ne peuvent pas être copiés."
                : m.Kind is MapMarkerViewModel.Category.Item or MapMarkerViewModel.Category.HiddenItem
                    ? "Un objet ne se copie pas (la copie partagerait son drapeau) : utilisez « Placer un objet » pour en déplacer un d'une autre carte."
                : m.Kind == MapMarkerViewModel.Category.Trainer ? "Un dresseur ne se copie pas (la copie serait considérée comme déjà battue)."
                : CurrentFile is { } f && !World.CanAdd(f, m.Event.Kind)
                    ? $"Carte pleine : au plus {World.MaxPerMap(m.Event.Kind)} événements de ce type (comme la plus grande carte du jeu)."
                : "";
        }
    }

    public string DeleteWarning
    {
        get
        {
            return SelectedMarker?.Kind switch
            {
                MapMarkerViewModel.Category.Npc => "Un personnage utilisé par une scène (script qui le fait bouger ou parler) peut bloquer cette scène s'il est supprimé.",
                MapMarkerViewModel.Category.Item or MapMarkerViewModel.Category.HiddenItem => "L'objet disparaît du jeu ; pour le changer de place, déplacez-le plutôt.",
                MapMarkerViewModel.Category.Warp => "Passage créé ici : les deux extrémités partent ensemble. Sinon, refusé si d'autres téléporteurs arrivent sur celui-ci ; les arrivées sur les téléporteurs suivants sont renumérotées.",
                _ => "",
            };
        }
    }

    private void RefreshEditState()
    {
        OnPropertyChanged(nameof(CanDuplicate));
        OnPropertyChanged(nameof(CanDelete));
        OnPropertyChanged(nameof(CanOpenScript));
        OnPropertyChanged(nameof(DuplicateHint));
        OnPropertyChanged(nameof(DeleteWarning));
        OnPropertyChanged(nameof(IsInactiveWarp));
    }

    /// <summary>Copies the selected event to the nearest free tile.</summary>
    public void DuplicateSelected()
    {
        if (!CanDuplicate || SelectedMarker is not { } m || CurrentFile is not { } file)
        {
            return;
        }

        (int x, int y) = FindFreeTile(m.X + 1, m.Y) ?? (m.X + 1, m.Y);
        try
        {
            MapEvent copy = World.DuplicateEvent(file, m.Event, x, y);
            ReloadMarkers(copy);
            EditMessage = $"Copie ajoutée en ({x}, {y}).";
        }
        catch (InvalidOperationException ex)
        {
            EditMessage = ex.Message;
        }
    }

    /// <summary>Deletes the selected event (except a warp that is an arrival point).</summary>
    public void DeleteSelected()
    {
        if (SelectedMarker is not { } m || CurrentFile is not { } file)
        {
            return;
        }

        try
        {
            string title = m.Title;
            World.RemoveEvent(file, m.Event);
            ReloadMarkers(null);
            _fieldItemChoices = null;
            OnPropertyChanged(nameof(FieldItemChoices));
            EditMessage = $"{title} supprimé.";
        }
        catch (InvalidOperationException ex)
        {
            EditMessage = ex.Message;
        }
    }

    // ------------------------------------------------------------------ Placing a found item

    /// <summary>Poké Balls and hidden items from the other maps.</summary>
    public IReadOnlyList<FieldItemChoice> FieldItemChoices
    {
        get
        {
            if (_fieldItemChoices is null)
            {
                _fieldItemChoices = [];
                var names = World.Headers.GroupBy(h => h.EventFile).ToDictionary(g => g.Key, g => World.LocationName(g.First()));
                foreach ((int file, MapEvent e) in World.FieldItemEvents())
                {
                    string kind = e.Kind == MapEventKind.Npc ? $"Poké Ball n°{e.Script - 7000}" : $"Objet caché n°{e.Script - 8000}";
                    string item = ItemLabel(e.Script) is { } it ? $" : {it}" : "";
                    string where = names.GetValueOrDefault(file, $"événements n°{file}");
                    _fieldItemChoices.Add(new FieldItemChoice(file, e, $"{kind}{item} — {where}"));
                }
            }

            return CurrentFile is { } f ? _fieldItemChoices.Where(c => c.File != f).ToList() : _fieldItemChoices;
        }
    }

    public bool CanPlaceFieldItem
    {
        get
        {
            return SelectedFieldItem is { } c && CurrentFile is { } f && Layout is not null
                && World.CanAdd(f, c.Event.Kind);
        }
    }

    partial void OnSelectedFieldItemChanged(FieldItemChoice? value)
    {
        OnPropertyChanged(nameof(CanPlaceFieldItem));
    }

    /// <summary>
    /// Moves the chosen item (with its script and flag) to a free tile of the displayed map, near the center:
    /// it leaves its original map, and can then be dragged to the desired spot.
    /// </summary>
    public void PlaceFieldItem()
    {
        if (SelectedFieldItem is not { } choice || CurrentFile is not { } file || Layout is not { } l)
        {
            return;
        }

        if (!World.CanAdd(file, choice.Event.Kind))
        {
            EditMessage = $"Carte pleine : au plus {World.MaxPerMap(choice.Event.Kind)} événements de ce type.";
            return;
        }

        var own = Enumerable.Range(0, l.BlocksWide * l.BlocksHigh).Where(i => l.Own[i]).ToList();
        int cx = l.OriginX + l.TilesWide / 2;
        int cy = l.OriginY + l.TilesHigh / 2;
        if (own.Count > 0)
        {
            cx = l.OriginX + (int)own.Average(i => i % l.BlocksWide * MapLayout.BlockSize + MapLayout.BlockSize / 2);
            cy = l.OriginY + (int)own.Average(i => i / l.BlocksWide * MapLayout.BlockSize + MapLayout.BlockSize / 2);
        }

        (int x, int y) = FindFreeTile(cx, cy) ?? (cx, cy);
        try
        {
            MapEvent placed = World.MoveEventToMap(choice.File, choice.Event, file, x, y);
            _fieldItemChoices = null;
            SelectedFieldItem = null;
            OnPropertyChanged(nameof(FieldItemChoices));
            ReloadMarkers(placed);
            // The original map is also modified.
            _all.FirstOrDefault(m => m.Header.EventFile == choice.File)?.RefreshModified();
            EditMessage = $"{choice.Label.Split(" — ")[0]} placé en ({x}, {y}) ; faites-le glisser à l'endroit voulu.";
        }
        catch (InvalidOperationException ex)
        {
            EditMessage = ex.Message;
        }
    }

    // ------------------------------------------------------------------ Passage between two maps

    /// <summary>Maps to create a passage to (those that have terrain).</summary>
    public IReadOnlyList<MapEntryViewModel> PassageTargets
    {
        get
        {
            return _passageTargets ??=
                _all.Where(m => World.GetMatrix(m.Header.Matrix) is { Width: > 0, Height: > 0 } && World.GetEvents(m.Header.EventFile) is { IsParsed: true })
                    .OrderBy(m => m.Name, StringComparer.CurrentCulture).ThenBy(m => m.Header.Index).ToList();
        }
    }

    private IReadOnlyList<MapEntryViewModel>? _passageTargets;

    [ObservableProperty] private MapEntryViewModel? _passageTarget;

    public bool CanCreatePassage
    {
        get
        {
            return PassageTarget is not null && Layout is not null && Selected is not null;
        }
    }

    partial void OnPassageTargetChanged(MapEntryViewModel? value)
    {
        OnPropertyChanged(nameof(CanCreatePassage));
    }

    /// <summary>
    /// Creates two linked warps: one on the displayed map (near the selected event, otherwise the center), one
    /// near the center of the chosen map. Each can then be dragged to the desired spot.
    /// </summary>
    public void CreatePassage()
    {
        if (PassageTarget is not { } target || Selected is not { } here || Layout is not { } layout)
        {
            return;
        }

        try
        {
            (int x1, int y1) = FreeTileNear(here.Header, layout, SelectedMarker is { IsVisible: true } m ? (m.X, m.Y + 1) : null, null);
            if (World.GetLayout(target.Header) is not { } other)
            {
                EditMessage = $"{target.Name} n'a pas de terrain affichable.";
                return;
            }

            (int x2, int y2) = FreeTileNear(target.Header, other, null, here.Header.EventFile == target.Header.EventFile ? (x1, y1) : null);
            (MapEvent from, MapEvent _) = World.CreatePassage(here.Header, x1, y1, target.Header, x2, y2);
            ReloadMarkers(from);
            target.RefreshModified();
            EditMessage = $"Passage créé : ({x1}, {y1}) ici ↔ ({x2}, {y2}) à {target.Name}. Faites glisser ce téléporteur, puis « Aller à la destination » pour placer l'autre.";
        }
        catch (InvalidOperationException ex)
        {
            EditMessage = ex.Message;
        }
    }

    /// <summary>Walkable, free tile nearest to a point (by default the center of the map's blocks).</summary>
    private (int X, int Y) FreeTileNear(MapHeader header, MapLayout l, (int X, int Y)? near, (int X, int Y)? avoid)
    {
        var own = Enumerable.Range(0, l.BlocksWide * l.BlocksHigh).Where(i => l.Own[i]).ToList();
        (int cx, int cy) = near ?? (own.Count == 0 ? (l.OriginX + l.TilesWide / 2, l.OriginY + l.TilesHigh / 2)
            : (l.OriginX + (int)own.Average(i => i % l.BlocksWide * MapLayout.BlockSize + MapLayout.BlockSize / 2),
            l.OriginY + (int)own.Average(i => i / l.BlocksWide * MapLayout.BlockSize + MapLayout.BlockSize / 2)));
        var taken = (World.GetEvents(header.EventFile)?.Events ?? []).Where(e => e.CanMove && e.Kind != MapEventKind.Trigger)
            .Select(e => (e.X, e.Y)).ToHashSet();
        if (avoid is { } a)
        {
            taken.Add(a);
        }

        var best = Enumerable.Range(0, l.TilesWide * l.TilesHigh)
            .Select(i => (X: l.OriginX + i % l.TilesWide, Y: l.OriginY + i / l.TilesWide))
            .Where(t => !taken.Contains(t) && IsWalkable(l, t.X, t.Y))
            .OrderBy(t => Math.Max(Math.Abs(t.X - cx), Math.Abs(t.Y - cy))).ThenBy(t => t.Y).ThenBy(t => t.X).ToList();
        return best.Count > 0 ? best[0] : throw new InvalidOperationException($"{World.LocationName(header)} : aucune case praticable libre.");
    }

    /// <summary>Warp on an ordinary tile (Gen 4): it only serves as an arrival point, walking onto it does
    /// nothing.</summary>
    public bool IsInactiveWarp
    {
        get
        {
            return SelectedMarker is { IsWarp: true, CanMove: true } m && CurrentFile is { } f && !World.IsWarpActive(f, m.Event);
        }
    }

    public void ActivateWarp()
    {
        if (!IsInactiveWarp || SelectedMarker is not { } m || CurrentFile is not { } file)
        {
            return;
        }

        World.SetPanel(file, m.Event);
        RefreshEditState();
        EditMessage = "La case de ce téléporteur devient une dalle de téléportation : marcher dessus l'emprunte.";
    }

    // ------------------------------------------------------------------ Tools

    /// <summary>Reloads the markers of the displayed map (after adding or deleting).</summary>
    private void ReloadMarkers(MapEvent? select)
    {
        Markers.Clear();
        SelectedMarker = null;
        if (CurrentEvents is { } events)
        {
            foreach (MapEvent e in events.Events)
            {
                Markers.Add(new MapMarkerViewModel(this, e));
            }
        }

        SelectedMarker = select is null ? null : Markers.FirstOrDefault(m => ReferenceEquals(m.Event, select));
        OnPropertyChanged(nameof(EventCounts));
        OnPropertyChanged(nameof(OffMapCount));
        NotifyModified();
        RefreshEditState();
    }

    /// <summary>Walkable map tile with no event, nearest to (x, y) (absolute coordinates).</summary>
    internal (int X, int Y)? FindFreeTile(int x, int y)
    {
        if (Layout is not { } l)
        {
            return null;
        }

        var taken = Markers.Where(m => m.CanMove && m.Event.Kind != MapEventKind.Trigger)
            .Select(m => (m.X, m.Y)).ToHashSet();
        for (int r = 0; r <= 48; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r)
                    {
                        continue;
                    }

                    int ax = x + dx;
                    int ay = y + dy;
                    if (!taken.Contains((ax, ay)) && IsWalkable(l, ax, ay))
                    {
                        return (ax, ay);
                    }
                }
            }
        }

        return null;
    }

    private bool IsWalkable(MapLayout l, int ax, int ay)
    {
        int tx = ax - l.OriginX;
        int ty = ay - l.OriginY;
        if (tx < 0 || ty < 0 || tx >= l.TilesWide || ty >= l.TilesHigh)
        {
            return false;
        }

        int bx = tx / MapLayout.BlockSize;
        int by = ty / MapLayout.BlockSize;
        int map = l.MapAt(bx, by);
        if (!l.IsOwn(bx, by) || map < 0 || World.GetTerrain(map) is not { } t)
        {
            return false;
        }

        return t.KindAt(tx % MapLayout.BlockSize, ty % MapLayout.BlockSize) is TileKind.Floor or TileKind.Grass or TileKind.Special;
    }
}

/// <summary>Editable numeric field of an event (script, sprite, destination…).</summary>
public sealed partial class EventField : ObservableObject
{
    private readonly Func<int> _get;
    private readonly Action<int> _set;
    private readonly Action _changed;

    public EventField(string name, string hint, int max, Func<int> get, Action<int> set, Action changed)
    {
        Name = name;
        Hint = hint;
        Max = max;
        _get = get;
        _set = set;
        _changed = changed;
    }

    public string Name { get; }
    public string Hint { get; }
    public int Max { get; }

    public int Value
    {
        get
        {
            return _get();
        }
        set
        {
            value = Math.Clamp(value, 0, Max);
            if (value == _get())
            {
                return;
            }

            _set(value);
            OnPropertyChanged();
            _changed();
        }
    }
}

public partial class MapMarkerViewModel
{
    /// <summary>Editable fields depending on the event type.</summary>
    public IReadOnlyList<EventField> Fields
    {
        get
        {
            return _fields ??= BuildFields();
        }
    }

    private IReadOnlyList<EventField>? _fields;

    private IReadOnlyList<EventField> BuildFields()
    {
        MapEvent e = Event;
        var list = new List<EventField>();
        void Add(string name, string hint, Func<int> get, Action<int> set, int max = 0xFFFF)
        {
            list.Add(new EventField(name, hint, max, get, set, FieldChanged));
        }

        switch (e.Kind)
        {
            case MapEventKind.Npc:
            {
                Add("Script", "Script lancé quand on lui parle (7000+n : Poké Ball n°n)", () => e.Script, v => e.Script = v);
                Add("Sprite", "Apparence en jeu", () => e.Sprite, v => e.Sprite = v);
                Add("Mouvement", "Façon de se déplacer (immobile, tourne, marche…)", () => e.Movement, v => e.Movement = v);
                Add("Direction", "0 haut, 1 bas, 2 gauche, 3 droite", () => e.Direction, v => e.Direction = v, 3);
                Add("Drapeau", "Drapeau qui le fait disparaître (0 : aucun)", () => e.Flag, v => e.Flag = v);
                Add("Portée de vue", "Dresseurs : nombre de cases", () => e.SightRange, v => e.SightRange = v, 15);
                break;
            }
            case MapEventKind.Sign:
            {
                Add("Script", "Script lancé (8000+n : objet caché n°n)", () => e.Script, v => e.Script = v);
                break;
            }
            case MapEventKind.Warp:
            {
                Add("Destination", "N° d'en-tête de la carte d'arrivée", () => e.DestinationHeader, v => e.DestinationHeader = v,
                    Math.Max(0, _owner.World.Headers.Count - 1));
                Add("Arrivée", "N° du téléporteur d'arrivée dans cette carte", () => e.DestinationWarp, v => e.DestinationWarp = v, 255);
                break;
            }
            case MapEventKind.Trigger:
            {
                Add("Script", "Script lancé en entrant dans la zone", () => e.Script, v => e.Script = v);
                Add("Variable", "Variable surveillée", () => e.Variable, v => e.Variable = v);
                Add("Valeur", "Valeur attendue pour lancer le script", () => e.ExpectedValue, v => e.ExpectedValue = v);
                break;
            }
        }

        return list;
    }

    private void FieldChanged()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(ListLabel));
        OnPropertyChanged(nameof(Properties));
        OnPropertyChanged(nameof(DestinationText));
        OnPropertyChanged(nameof(CanGoToDestination));
        _owner.NotifyModified();
    }
}
