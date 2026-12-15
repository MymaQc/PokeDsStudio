using System.Globalization;
using PokeDsStudio.Core.Text;

namespace PokeDsStudio.Core.Moves;

/// <summary>
/// Move names and descriptions. The descriptions bank precedes the names bank in every game tested
/// (verified by its structure: same number of lines, multi-line texts). A copy of the names in
/// UPPERCASE exists for some screens: it is kept up to date when it matches the old name.
/// </summary>
public sealed class MoveTexts
{
    private readonly RomProject _project;
    private readonly int _namesBank;
    private readonly int? _descriptionsBank;
    private readonly int? _upperBank;

    /// <summary>Length of the longest original name (beyond it, the name may be cut off on screen).</summary>
    public int MaxNameLength { get; }

    /// <summary>True if the ROM has a move descriptions text bank.</summary>
    public bool HasDescriptions
    {
        get
        {
            return _descriptionsBank is not null;
        }
    }

    private MoveTexts(RomProject project)
    {
        _project = project;
        _namesBank = project.TextBanks.MoveNames;
        TextBank names = project.GetText(_namesBank);
        int count = names.Count;
        MaxNameLength = names.Lines.Max(l => l.Length);

        int expected = _namesBank - 1;
        if (IsDescriptions(expected, count))
        {
            _descriptionsBank = expected;
        }
        else
        {
            _descriptionsBank = Enumerable.Range(0, project.GetNarc(Games.GameFile.TextSystem).Count)
                .Where(b => IsDescriptions(b, count)).Cast<int?>().FirstOrDefault();
        }

        // Uppercase copy: same number of lines, and each name appears in it in uppercase.
        _upperBank = Enumerable.Range(0, project.GetNarc(Games.GameFile.TextSystem).Count)
            .Where(b => b != _namesBank && TryText(b) is { } t && t.Count == count
                && Enumerable.Range(1, Math.Min(50, count - 1)).All(i => t.Lines[i] == Upper(names.Lines[i])))
            .Cast<int?>().FirstOrDefault();
    }

    /// <summary>Loads the move names and descriptions of a ROM project.</summary>
    public static MoveTexts Load(RomProject project)
    {
        return new(project);
    }

    private TextBank? TryText(int bank)
    {
        try
        {
            return _project.GetText(bank);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private bool IsDescriptions(int bank, int count)
    {
        return bank >= 0 && TryText(bank) is { } t && t.Count == count
            && t.Lines.Count(l => l.Contains(@"\n")) > count / 2 && t.Lines.Skip(1).Average(l => l.Length) > 30;
    }

    private static string Upper(string s)
    {
        return s.ToUpper(CultureInfo.InvariantCulture);
    }

    /// <summary>Returns the name of a move.</summary>
    public string Name(int move)
    {
        return Get(_namesBank, move);
    }

    /// <summary>Returns the description of a move, or an empty string if there are no descriptions.</summary>
    public string Description(int move)
    {
        return _descriptionsBank is { } b ? Get(b, move) : "";
    }

    private string Get(int bank, int index)
    {
        TextBank t = _project.GetText(bank);
        return index >= 0 && index < t.Count ? t.Lines[index] : "";
    }

    /// <summary>Changes the name of a move in the text bank; ignored for move 0 or out of range.</summary>
    public void SetName(int move, string name)
    {
        TextBank names = _project.GetText(_namesBank);
        if (move <= 0 || move >= names.Count || names.Lines[move] == name)
        {
            return;
        }

        string old = names.Lines[move];
        names.Lines[move] = name;
        _project.MarkTextDirty(_namesBank);
        if (_upperBank is { } ub)
        {
            TextBank upper = _project.GetText(ub);
            if (upper.Lines[move] == Upper(old))
            {
                upper.Lines[move] = Upper(name);
                _project.MarkTextDirty(ub);
            }
        }
    }

    /// <summary>Changes the description of a move; ignored for move 0, out of range or without a bank.</summary>
    public void SetDescription(int move, string description)
    {
        if (_descriptionsBank is not { } b)
        {
            return;
        }

        TextBank t = _project.GetText(b);
        if (move <= 0 || move >= t.Count || t.Lines[move] == description)
        {
            return;
        }

        t.Lines[move] = description;
        _project.MarkTextDirty(b);
    }
}
