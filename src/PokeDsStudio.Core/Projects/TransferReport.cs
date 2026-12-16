namespace PokeDsStudio.Core.Projects;

/// <summary>What became of a change when a project was applied to another version of the game.</summary>
public enum TransferOutcome
{
    /// <summary>The change was applied as is.</summary>
    Applied,
    /// <summary>Both versions differ there: the change was applied at its new place, or over other values.</summary>
    Adapted,
    /// <summary>The change could not be applied and must be redone by hand.</summary>
    Skipped,
}

/// <summary>One change of the transferred project.</summary>
/// <param name="Category">Kind of data (Dresseurs, Textes…), ready to be displayed.</param>
/// <param name="Detail">Item concerned, followed by the reason if it was not applied.</param>
/// <param name="Outcome">What became of the change.</param>
public sealed record TransferLine(string Category, string Detail, TransferOutcome Outcome);

/// <summary>Readable result of a <see cref="ProjectTransfer"/>.</summary>
public sealed class TransferReport
{
    private readonly List<TransferLine> _lines = [];

    /// <summary>All the changes of the project, in the order they were handled.</summary>
    public IReadOnlyList<TransferLine> Lines
    {
        get
        {
            return _lines;
        }
    }

    /// <summary>Number of changes applied, adapted ones included.</summary>
    public int AppliedCount
    {
        get
        {
            return _lines.Count - SkippedCount;
        }
    }

    /// <summary>Number of changes that must be redone by hand.</summary>
    public int SkippedCount
    {
        get
        {
            return _lines.Count(l => l.Outcome == TransferOutcome.Skipped);
        }
    }

    internal void Add(string category, string detail, TransferOutcome outcome)
    {
        _lines.Add(new TransferLine(category, detail, outcome));
    }

    /// <summary>One line per category, then every change that was not applied.</summary>
    public IReadOnlyList<string> Describe()
    {
        (TransferOutcome Outcome, string Label)[] labels =
        [
            (TransferOutcome.Applied, "appliqué(s)"), (TransferOutcome.Adapted, "adapté(s) à cette version"), (TransferOutcome.Skipped, "à refaire à la main"),
        ];
        var text = new List<string>();
        foreach (IGrouping<string, TransferLine> group in _lines.GroupBy(l => l.Category))
        {
            IEnumerable<string> parts = labels
                .Select(l => (l.Label, Count: group.Count(x => x.Outcome == l.Outcome)))
                .Where(l => l.Count > 0)
                .Select(l => $"{l.Count} {l.Label}");
            text.Add($"{group.Key} : {string.Join(", ", parts)}");
        }

        text.AddRange(_lines.Where(l => l.Outcome == TransferOutcome.Skipped).Select(l => $"À refaire : {l.Category}, {l.Detail}"));
        return text;
    }
}
