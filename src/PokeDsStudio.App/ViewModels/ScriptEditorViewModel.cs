using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Maps;
using PokeDsStudio.Core.Scripts;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Script file in the list on the left.</summary>
public sealed record ScriptFileEntry(ScriptFileInfo Info)
{
    public string Title
    {
        get
        {
            return Info.Name;
        }
    }

    public string Details
    {
        get
        {
            return $"fichier n°{Info.Index} · {Info.ScriptCount} script(s)";
        }
    }

    public bool Matches(string filter)
    {
        return string.IsNullOrWhiteSpace(filter)
            || Info.Name.Contains(filter.Trim(), StringComparison.CurrentCultureIgnoreCase)
            || Info.Index.ToString() == filter.Trim();
    }
}

/// <summary>Script of the open file (0 = the whole file).</summary>
public sealed record ScriptEntry(int Number, string Label)
{
    public override string ToString()
    {
        return Label;
    }
}

/// <summary>Command offered for insertion.</summary>
public sealed record ScriptCommandChoice(ushort Opcode, string Category, string Name)
{
    public string Number
    {
        get
        {
            return $"0x{Opcode:X4}";
        }
    }
}

/// <summary>Ready-made event offered for a new script (null = empty script).</summary>
public sealed record ScriptTemplateChoice(ScriptTemplate? Template, string Name)
{
    public override string ToString()
    {
        return Name;
    }
}

/// <summary>
/// "Scripts" tab: the events of the game, command by command. The open file is a working copy; it is written into
/// the project when leaving the tab (or with the "Appliquer" button), and the other editors are then reloaded because
/// the commands they point to may have moved.
/// </summary>
public partial class ScriptEditorViewModel : ObservableObject
{
    private readonly RomProject _project;
    private readonly Dictionary<ScriptNode, int> _numbers = [];
    private ScriptLibrary? _library;
    private ScriptNames? _names;
    private List<ScriptFileEntry> _allFiles = [];
    private List<ScriptCommandChoice> _allCommands = [];
    private ScriptDocument? _document;
    private byte[] _original = [];
    private List<string> _originalTexts = [];
    private bool _isRefreshing;

    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private ScriptFileEntry? _selectedFile;
    [ObservableProperty] private ScriptEntry? _selectedScript;
    [ObservableProperty] private ScriptLineViewModel? _selectedLine;
    [ObservableProperty] private string _commandFilter = "";
    [ObservableProperty] private ScriptCommandChoice? _selectedCommand;
    [ObservableProperty] private ScriptTemplateChoice? _selectedTemplate;
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _usedBy = "";

    public ObservableCollection<ScriptFileEntry> Files { get; } = [];
    public ObservableCollection<ScriptEntry> Scripts { get; } = [];
    public ObservableCollection<ScriptLineViewModel> Lines { get; } = [];
    public ObservableCollection<ScriptCommandChoice> Commands { get; } = [];

    public IReadOnlyList<ScriptTemplateChoice> Templates { get; } =
    [
        new(null, "Script vide"),
        .. ScriptTemplateBuilder.All.Select(t => new ScriptTemplateChoice(t.Template, t.Name)),
    ];

    /// <summary>Texts of the area (working copy).</summary>
    public List<string> Texts { get; private set; } = [];

    /// <summary>Writes the open file into the project and reloads the editors (provided by the main window).</summary>
    public Func<Task>? Apply { get; set; }

    public ScriptEditorViewModel(RomProject project)
    {
        _project = project;
        SelectedTemplate = Templates[0];
    }

    internal ScriptNames Names
    {
        get
        {
            return _names!;
        }
    }

    internal ScriptLibrary Library
    {
        get
        {
            return _library!;
        }
    }

    internal ScriptDocument Document
    {
        get
        {
            return _document!;
        }
    }

    // ------------------------------------------------------------------ Opening

    /// <summary>Called when the tab is shown: reads the files the first time, then follows the changes made elsewhere.</summary>
    public void Activate()
    {
        if (_library is null)
        {
            var library = new ScriptLibrary(_project);
            _library = library;
            _names = new ScriptNames(_project, MapWorld.Load(_project));
            _allFiles =
            [
                .. library.Files.Where(f => f.Maps.Count > 0).OrderBy(f => f.Name, StringComparer.CurrentCulture).ThenBy(f => f.Index)
                    .Concat(library.Files.Where(f => f.Maps.Count == 0))
                    .Select(f => new ScriptFileEntry(f)),
            ];
            _allCommands =
            [
                .. library.Catalog.Commands.Select(c => new ScriptCommandChoice(c.Opcode, c.Category, c.Name)),
                .. library.Table.Opcodes.Where(o => library.Catalog.Find(o) is null)
                    .Select(o => new ScriptCommandChoice(o, "Commandes sans nom", $"Commande 0x{o:X4}")),
            ];
            RefreshFiles();
            RefreshCommands();
            SelectedFile ??= Files.FirstOrDefault();
        }
        else if (SelectedFile is { } file && !HasChanges && !_original.AsSpan().SequenceEqual(_library.GetBytes(file.Info.Index)))
        {
            Open(file, SelectedScript?.Number ?? 1);
        }
    }

    /// <summary>Shows a script of a file (number 1 = first script).</summary>
    public void Show(int file, int script)
    {
        Activate();
        Filter = "";
        if (_allFiles.FirstOrDefault(f => f.Info.Index == file) is { } entry)
        {
            SelectedFile = entry;
            SelectedScript = Scripts.FirstOrDefault(s => s.Number == script) ?? SelectedScript;
        }
    }

    /// <summary>File, script and line shown, to find them again after the editors are reloaded.</summary>
    public (int File, int Script, int Line)? Position
    {
        get
        {
            return SelectedFile is { } f ? (f.Info.Index, SelectedScript?.Number ?? 1, SelectedLine?.Number ?? 0) : null;
        }
    }

    /// <summary>Shows a saved <see cref="Position"/> again.</summary>
    public void Restore((int File, int Script, int Line) position)
    {
        Show(position.File, position.Script);
        SelectedLine = Lines.FirstOrDefault(l => l.Number == position.Line) ?? SelectedLine;
    }

    partial void OnFilterChanged(string value)
    {
        RefreshFiles();
    }

    partial void OnCommandFilterChanged(string value)
    {
        RefreshCommands();
    }

    private void RefreshFiles()
    {
        ScriptFileEntry? selected = SelectedFile;
        _isRefreshing = true;
        Files.Clear();
        foreach (ScriptFileEntry f in _allFiles.Where(f => f.Matches(Filter) || f == selected))
        {
            Files.Add(f);
        }

        SelectedFile = selected;
        _isRefreshing = false;
    }

    private void RefreshCommands()
    {
        string filter = CommandFilter.Trim();
        Commands.Clear();
        foreach (ScriptCommandChoice c in _allCommands.Where(c => filter.Length == 0
            || c.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || c.Category.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || c.Number.Contains(filter, StringComparison.OrdinalIgnoreCase)))
        {
            Commands.Add(c);
        }

        SelectedCommand = Commands.FirstOrDefault();
    }

    partial void OnSelectedFileChanged(ScriptFileEntry? oldValue, ScriptFileEntry? newValue)
    {
        if (_isRefreshing || newValue is null || newValue == oldValue)
        {
            return;
        }

        if (HasChanges)
        {
            Message = "Applique ou annule d'abord les modifications de ce fichier.";
            _isRefreshing = true;
            SelectedFile = oldValue;
            _isRefreshing = false;
            return;
        }

        Open(newValue, 1);
    }

    private void Open(ScriptFileEntry file, int script)
    {
        _original = (byte[])Library.GetBytes(file.Info.Index).Clone();
        _document = ScriptDocument.Parse(_original, Library.Table);
        _originalTexts = [.. Library.Texts(file.Info)?.Lines ?? []];
        Texts = [.. _originalTexts];
        Message = _document?.LockReason ?? "";
        RefreshScripts(script);
        NotifyState();
    }

    private void RefreshScripts(int selected)
    {
        SelectedScript = null;
        Scripts.Clear();
        if (_document is null || SelectedFile is not { } file)
        {
            return;
        }

        for (int i = 1; i <= _document.Entries.Count; i++)
        {
            Scripts.Add(new ScriptEntry(i, $"Script {i}{Owners(file.Info, i)}"));
        }

        Scripts.Add(new ScriptEntry(0, "Tout le fichier"));
        SelectedScript = Scripts.FirstOrDefault(s => s.Number == selected) ?? Scripts[0];
    }

    private string Owners(ScriptFileInfo file, int script)
    {
        string[] names = [.. Library.EventsOf(file, script).Select(e => EventName(e.Event)).Distinct()];
        return names.Length == 0 ? "" : $" : {string.Join(", ", names.Take(3))}{(names.Length > 3 ? "…" : "")}";
    }

    private static string EventName(MapEvent e)
    {
        return e.Kind switch
        {
            MapEventKind.Npc => $"personnage {e.NpcId}",
            MapEventKind.Sign => $"panneau {e.Index}",
            _ => $"déclencheur {e.Index}",
        };
    }

    partial void OnSelectedScriptChanged(ScriptEntry? value)
    {
        if (value is null)
        {
            return;
        }

        RefreshLines(null);
        if (value.Number == 0 || SelectedFile is not { } file)
        {
            UsedBy = "";
            return;
        }

        string[] events = [.. Library.EventsOf(file.Info, value.Number).Select(e => $"{EventName(e.Event)} (carte {e.Map.Index})").Distinct()];
        UsedBy = events.Length > 0
            ? $"Lancé par : {string.Join(", ", events.Take(8))}{(events.Length > 8 ? "…" : "")}"
            : "Aucun événement des cartes ne lance ce script : il est lancé par le jeu (entrée dans la zone, autre script…) ou inutilisé.";
    }

    // ------------------------------------------------------------------ Lines

    /// <summary>Rebuilds the list of commands; selects the line of <paramref name="select"/> if it is shown.</summary>
    internal void RefreshLines(ScriptNode? select)
    {
        ScriptNode? selected = select ?? SelectedLine?.Node;
        _isRefreshing = true;
        Lines.Clear();
        _numbers.Clear();
        if (_document is { } document && SelectedScript is { } script)
        {
            foreach (ScriptCommandNode c in document.Commands)
            {
                _numbers[c] = _numbers.Count + 1;
            }

            ILookup<ScriptNode, int> jumps = document.Commands.Where(c => c.Target is ScriptCommandNode).ToLookup(c => c.Target!, c => _numbers[c]);
            ILookup<ScriptNode, int> starts = document.Entries.Select((e, i) => (Node: e, Number: i + 1)).ToLookup(e => e.Node, e => e.Number);
            var issues = document.Check().GroupBy(i => i.Node).ToDictionary(g => g.Key, g => g.First().Message);
            IEnumerable<ScriptNode> shown = script.Number == 0 ? document.Nodes : document.Reachable(document.Entries[script.Number - 1]);
            int previous = 0;
            foreach (ScriptCommandNode c in shown.OfType<ScriptCommandNode>())
            {
                int number = _numbers[c];
                var labels = starts[c].Select(n => $"début du script {n}").ToList();
                if (jumps[c].Any())
                {
                    labels.Add($"depuis la ligne {string.Join(", ", jumps[c].Take(6))}{(jumps[c].Count() > 6 ? "…" : "")}");
                }

                bool isAfterGap = previous > 0 && number != previous + 1;
                Lines.Add(new ScriptLineViewModel(this, c, number, string.Join(" · ", labels), isAfterGap, issues.GetValueOrDefault(c) ?? ""));
                previous = number;
            }
        }

        _isRefreshing = false;
        SelectedLine = Lines.FirstOrDefault(l => l.Node == selected) ?? Lines.FirstOrDefault();
        OnPropertyChanged(nameof(IsScriptUnreadable));
    }

    partial void OnSelectedLineChanged(ScriptLineViewModel? value)
    {
        if (!_isRefreshing)
        {
            NotifyState();
        }
    }

    /// <summary>Number of a command in the file (1 for the first one), or 0.</summary>
    internal int NumberOf(ScriptNode? node)
    {
        return node is not null && _numbers.TryGetValue(node, out int n) ? n : 0;
    }

    /// <summary>Command that has a number, or null.</summary>
    internal ScriptCommandNode? CommandAt(int number)
    {
        return _document?.Commands.ElementAtOrDefault(number - 1);
    }

    /// <summary>Text of a message of the area.</summary>
    internal string? TextOf(int line)
    {
        return line >= 0 && line < Texts.Count ? Texts[line] : null;
    }

    // ------------------------------------------------------------------ State

    public bool HasChanges
    {
        get
        {
            return _document is not null && (!_document.ToBytes().AsSpan().SequenceEqual(_original) || !Texts.SequenceEqual(_originalTexts));
        }
    }

    public bool CanRestructure
    {
        get
        {
            return _document is { CanRestructure: true };
        }
    }

    public bool HasLine
    {
        get
        {
            return SelectedLine is not null && CanRestructure;
        }
    }

    /// <summary>The script starts with commands that could not be decoded (locked files only).</summary>
    public bool IsScriptUnreadable
    {
        get
        {
            return _document is not null && SelectedScript is not null && Lines.Count == 0;
        }
    }

    /// <summary>First problem that prevents the file from being applied, or "".</summary>
    public string IssueText
    {
        get
        {
            return _document?.Check().FirstOrDefault(i => i.Level == ScriptIssueLevel.Error) is { } issue
                ? $"Ligne {NumberOf(issue.Node)} : {issue.Message}"
                : "";
        }
    }

    internal void NotifyState()
    {
        OnPropertyChanged(nameof(HasChanges));
        OnPropertyChanged(nameof(CanRestructure));
        OnPropertyChanged(nameof(HasLine));
        OnPropertyChanged(nameof(IssueText));
        OnPropertyChanged(nameof(IsScriptUnreadable));
    }

    /// <summary>
    /// Writes the open file and its texts into the project. Returns false, with the reason in <see cref="Message"/>,
    /// if nothing was written.
    /// </summary>
    public bool ApplyChanges()
    {
        if (!HasChanges || SelectedFile is not { } file)
        {
            return false;
        }

        if (IssueText.Length > 0)
        {
            Message = $"Scripts non appliqués. {IssueText}";
            return false;
        }

        if (!_original.AsSpan().SequenceEqual(Library.GetBytes(file.Info.Index)))
        {
            Message = "Scripts non appliqués : ce fichier a été modifié dans un autre onglet. Annule les modifications pour le relire.";
            return false;
        }

        Library.Save(file.Info.Index, Document);
        Library.SaveTexts(file.Info, Texts);
        _original = (byte[])Library.GetBytes(file.Info.Index).Clone();
        _originalTexts = [.. Texts];
        Message = "";
        return true;
    }

    // ------------------------------------------------------------------ Commands

    [RelayCommand]
    private async Task ApplyNowAsync()
    {
        if (Apply is not null)
        {
            await Apply();
        }
    }

    [RelayCommand]
    private void Revert()
    {
        if (SelectedFile is { } file)
        {
            Open(file, SelectedScript?.Number ?? 1);
        }
    }

    [RelayCommand]
    private void InsertAfter()
    {
        Insert(isBefore: false);
    }

    [RelayCommand]
    private void InsertBefore()
    {
        Insert(isBefore: true);
    }

    private void Insert(bool isBefore)
    {
        if (!HasLine || SelectedLine is not { } line || SelectedCommand is not { } choice)
        {
            return;
        }

        ScriptCommandNode added = Document.CreateCommand(choice.Opcode);
        FillDefaults(added, line.Node);
        Change(() =>
        {
            if (isBefore)
            {
                Document.InsertBefore(line.Node, added);
            }
            else
            {
                Document.InsertAfter(line.Node, added);
            }
        }, added);
    }

    /// <summary>Gives a new command values that already work: a new text, an answer variable, a movement…</summary>
    private void FillDefaults(ScriptCommandNode command, ScriptNode near)
    {
        ScriptCommandInfo? info = Library.Catalog.Find(command.Opcode);
        for (int i = 0; i < command.Parameters.Length; i++)
        {
            switch (info?.Arguments[i].Type)
            {
                case ScriptArgumentType.Result or ScriptArgumentType.Variable:
                {
                    command.Values[i] = _project.Game.Generation == 5 ? 0x8010 : 0x800C;
                    break;
                }
                case ScriptArgumentType.Message when SelectedFile?.Info.TextBank >= 0:
                {
                    command.Values[i] = AddText("Nouveau texte");
                    break;
                }
                case ScriptArgumentType.Object:
                {
                    command.Values[i] = 255;
                    break;
                }
                case ScriptArgumentType.Condition:
                {
                    command.Values[i] = 1;
                    break;
                }
                case ScriptArgumentType.Level:
                {
                    command.Values[i] = 10;
                    break;
                }
                case ScriptArgumentType.Movement:
                {
                    command.Target = NewMovement();
                    break;
                }
            }
        }

        if (command.TargetIndex >= 0)
        {
            command.Target ??= near;
        }

        // Gen 5: the first value of the message commands is always 1024.
        if (info is { Key: "message_npc" or "message_plain" or "message_gender" or "message_version" })
        {
            command.Values[0] = 1024;
        }
    }

    internal ScriptMovementNode NewMovement()
    {
        var movement = new ScriptMovementNode();
        movement.Steps.Add(new ScriptMovementStep(12, 1));
        Document.Append(movement);
        return movement;
    }

    /// <summary>Adds a line to the texts of the area and returns its number.</summary>
    internal int AddText(string text)
    {
        Texts.Add(text);
        return Texts.Count - 1;
    }

    [RelayCommand]
    private void Duplicate()
    {
        if (!HasLine || SelectedLine is not { } line)
        {
            return;
        }

        ScriptCommandNode copy = Document.CreateCommand(line.Node.Opcode, line.Node.Values);
        copy.Target = line.Node.Target;
        Change(() => Document.InsertAfter(line.Node, copy), copy);
    }

    [RelayCommand]
    private void Delete()
    {
        if (!HasLine || SelectedLine is not { } line)
        {
            return;
        }

        int shown = Lines.IndexOf(line);
        ScriptNode? next = (Lines.ElementAtOrDefault(shown + 1) ?? Lines.ElementAtOrDefault(shown - 1))?.Node;
        Change(() =>
        {
            if (!Document.Remove(line.Node))
            {
                Message = "Impossible de supprimer cette commande : un script ou un saut mène à elle et rien ne la suit.";
            }
        }, next);
    }

    [RelayCommand]
    private void MoveUp()
    {
        if (HasLine && SelectedLine is { } line)
        {
            Change(() => Document.MoveUp(line.Node), line.Node);
        }
    }

    [RelayCommand]
    private void MoveDown()
    {
        if (HasLine && SelectedLine is { } line)
        {
            Change(() => Document.MoveDown(line.Node), line.Node);
        }
    }

    /// <summary>Adds a script at the end of the file, then shows it.</summary>
    [RelayCommand]
    private void AddScript()
    {
        if (!CanRestructure || SelectedFile is not { } file)
        {
            return;
        }

        if (file.Info.TextBank < 0 && SelectedTemplate?.Template is not null)
        {
            Message = "Ce fichier est partagé par toutes les cartes et ses textes ne sont pas connus : seul un script vide peut y être ajouté.";
            return;
        }

        IReadOnlyList<ScriptNode> nodes = SelectedTemplate?.Template is { } template
            ? new ScriptTemplateBuilder(Document, Library.Catalog, _project.Game.Family, AddText, Library.SuggestFreeFlag).Build(template)
            : [Document.CreateCommand(Library.Catalog.Opcode("end"))];
        int number = Document.AddScript(nodes);
        RefreshScripts(number);
        NotifyState();
        Message = $"Script {number} ajouté. Pour le lancer, écris {number} dans la case « Script » d'un personnage ou d'un panneau (onglet Cartes).";
    }

    internal void Change(Action action, ScriptNode? select)
    {
        Message = "";
        action();
        RefreshLines(select);
        NotifyState();
    }
}
