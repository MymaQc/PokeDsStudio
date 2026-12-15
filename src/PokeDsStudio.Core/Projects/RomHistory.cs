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
    /// <param name="label">Label of the first point.</param>
    public RomHistory(RomProject project, string label = "Ouverture")
    {
        _sourcePath = project.SourcePath;
        project.Flush();
        _points.Add((label, Capture(project, null)));
    }

    /// <summary>Position of the current restore point, starting at 0.</summary>
    public int Index { get; private set; }

    /// <summary>Number of restore points.</summary>
    public int Count
    {
        get
        {
            return _points.Count;
        }
    }

    /// <summary>Labels of all restore points, in order.</summary>
    public IReadOnlyList<string> Labels
    {
        get
        {
            return _points.Select(p => p.Label).ToList();
        }
    }

    /// <summary>ROM state of the current restore point.</summary>
    public RomState Current
    {
        get
        {
            return _points[Index].State;
        }
    }

    /// <summary>True if there is an earlier restore point to go back to.</summary>
    public bool CanUndo
    {
        get
        {
            return Index > 0;
        }
    }

    /// <summary>True if there is a later restore point to go forward to.</summary>
    public bool CanRedo
    {
        get
        {
            return Index < _points.Count - 1;
        }
    }

    /// <summary>What <see cref="Undo"/> would undo (label of the current point).</summary>
    public string? UndoLabel
    {
        get
        {
            return CanUndo ? _points[Index].Label : null;
        }
    }

    /// <summary>What <see cref="Redo"/> would redo.</summary>
    public string? RedoLabel
    {
        get
        {
            return CanRedo ? _points[Index + 1].Label : null;
        }
    }

    /// <summary>Incremented on every new point: used to tell whether the project changed since a save.</summary>
    public long Version { get; private set; }

    /// <summary>
    /// Creates a point if <paramref name="project"/> differs from the current point (the "redo" points
    /// are then discarded). Returns false if nothing changed.
    /// </summary>
    public bool Commit(RomProject project, string label)
    {
        project.Flush();
        RomState state = Capture(project, Current);
        if (state.ContentEquals(Current))
        {
            return false;
        }

        _points.RemoveRange(Index + 1, _points.Count - Index - 1);
        _points.Add((label, state));
        while (_points.Count > MaxPoints)
        {
            _points.RemoveAt(0);
        }

        Index = _points.Count - 1;
        Version++;
        return true;
    }

    /// <summary>Goes back one restore point and returns the reloaded project; throws if there is none.</summary>
    public RomProject Undo()
    {
        return CanUndo ? GoTo(Index - 1) : throw new InvalidOperationException("Rien à annuler.");
    }

    /// <summary>Goes forward one restore point and returns the reloaded project; throws if there is none.</summary>
    public RomProject Redo()
    {
        return CanRedo ? GoTo(Index + 1) : throw new InvalidOperationException("Rien à rétablir.");
    }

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
        using (SourceRomReader? source = File.Exists(_sourcePath) ? new SourceRomReader(_sourcePath) : null)
        {
            return RomState.Capture(project.Rom, previous, source is null ? null : source.Read);
        }
    }
}
