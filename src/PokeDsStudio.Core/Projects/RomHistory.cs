using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Core.Projects;

/// <summary>
/// Undo history based on restore points: each point is a <see cref="RomState"/>
/// (only the modified files are kept, and shared between points when they have not changed).
/// <para>
/// Going back to a point reloads the source ROM from disk, reapplies the state to it and returns a new
/// <see cref="RomProject"/>: the editors must then be rebuilt from it.
/// </para>
/// </summary>
public sealed class RomHistory
{
    /// <summary>Maximum number of points kept (the oldest are forgotten).</summary>
    public const int MaxPoints = 50;

    private readonly List<(string Label, RomState State)> _points = [];
    private readonly string _sourcePath;

    /// <param name="project">Project in its initial state (source ROM, or a project file that was just opened).</param>
    public RomHistory(RomProject project, string label = "Ouverture")
    {
        _sourcePath = project.SourcePath;
        project.Flush();
        _points.Add((label, Capture(project, null)));
    }

    public int Index { get; private set; }
    public int Count => _points.Count;
    public IReadOnlyList<string> Labels => _points.Select(p => p.Label).ToList();
    public RomState Current => _points[Index].State;

    public bool CanUndo => Index > 0;
    public bool CanRedo => Index < _points.Count - 1;
    /// <summary>What <see cref="Undo"/> would undo (label of the current point).</summary>
    public string? UndoLabel => CanUndo ? _points[Index].Label : null;
    /// <summary>What <see cref="Redo"/> would redo.</summary>
    public string? RedoLabel => CanRedo ? _points[Index + 1].Label : null;

    /// <summary>Incremented on every new point: used to tell whether the project changed since a save.</summary>
    public long Version { get; private set; }

    /// <summary>
    /// Creates a point if <paramref name="project"/> differs from the current point (the "redo" points
    /// are then discarded). Returns false if nothing changed.
    /// </summary>
    public bool Commit(RomProject project, string label)
    {
        project.Flush();
        var state = Capture(project, Current);
        if (state.ContentEquals(Current))
            return false;
        _points.RemoveRange(Index + 1, _points.Count - Index - 1);
        _points.Add((label, state));
        while (_points.Count > MaxPoints)
            _points.RemoveAt(0);
        Index = _points.Count - 1;
        Version++;
        return true;
    }

    public RomProject Undo() => CanUndo ? GoTo(Index - 1) : throw new InvalidOperationException("Rien à annuler.");
    public RomProject Redo() => CanRedo ? GoTo(Index + 1) : throw new InvalidOperationException("Rien à rétablir.");

    /// <summary>Goes back to point <paramref name="index"/> and returns the matching project.</summary>
    public RomProject GoTo(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _points.Count);
        var rom = NdsRom.Load(_sourcePath);
        _points[index].State.ApplyTo(rom);
        Index = index;
        Version++;
        return RomProject.FromRom(_sourcePath, rom);
    }

    private RomState Capture(RomProject project, RomState? previous)
    {
        // A file that was rewritten but is identical to the source is not a change (compared on disk, on demand).
        using var source = File.Exists(_sourcePath) ? new SourceRomReader(_sourcePath) : null;
        return RomState.Capture(project.Rom, previous, source is null ? null : source.Read);
    }
}
