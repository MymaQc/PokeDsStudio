using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PokeDsStudio.Core.Scripts;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Command of a script, as shown in the list, with its editable parameters.</summary>
public sealed partial class ScriptLineViewModel : ObservableObject
{
    private readonly ScriptCommandInfo? _info;
    private IReadOnlyList<ScriptArgumentViewModel>? _arguments;
    private ScriptMovementViewModel? _movement;

    public ScriptLineViewModel(ScriptEditorViewModel owner, ScriptCommandNode node, int number, string label, bool isAfterGap, string issue)
    {
        Owner = owner;
        Node = node;
        Number = number;
        Label = label;
        IsAfterGap = isAfterGap;
        Issue = issue;
        _info = owner.Library.Catalog.Find(node.Opcode);
    }

    internal ScriptEditorViewModel Owner { get; }

    public ScriptCommandNode Node { get; }

    /// <summary>Number in the file (1 for the first command): jumps refer to it.</summary>
    public int Number { get; }

    /// <summary>Scripts and jumps that lead to this command.</summary>
    public string Label { get; }

    public bool HasLabel
    {
        get
        {
            return Label.Length > 0;
        }
    }

    /// <summary>The previous line of the list is not the previous command of the file.</summary>
    public bool IsAfterGap { get; }

    public string Issue { get; }

    public bool HasIssue
    {
        get
        {
            return Issue.Length > 0;
        }
    }

    public string Title
    {
        get
        {
            return _info?.Name ?? $"Commande 0x{Node.Opcode:X4}";
        }
    }

    public string OpcodeText
    {
        get
        {
            return $"Commande 0x{Node.Opcode:X4} · {_info?.Category ?? "rôle inconnu"}";
        }
    }

    /// <summary>Parameters on one line.</summary>
    public string Details
    {
        get
        {
            return string.Join(" · ", Arguments.Select(a => a.Summary).Where(s => s.Length > 0));
        }
    }

    public IReadOnlyList<ScriptArgumentViewModel> Arguments
    {
        get
        {
            return _arguments ??= [.. Node.Parameters.Select((_, i) => new ScriptArgumentViewModel(this, i, Argument(i)))];
        }
    }

    private ScriptArgument Argument(int index)
    {
        if (_info is not null && index < _info.Arguments.Count)
        {
            return _info.Arguments[index];
        }

        ScriptArgumentType type = index == Node.TargetIndex ? ScriptArgumentType.Line
            : Node.Parameters[index].Kind == ScriptParameterKind.Variable ? ScriptArgumentType.Variable
            : ScriptArgumentType.Number;
        return new ScriptArgument($"valeur {index + 1}", type);
    }

    /// <summary>Steps of the movement this command plays.</summary>
    public ScriptMovementViewModel? Movement
    {
        get
        {
            return Node.Target is ScriptMovementNode m ? _movement ??= new ScriptMovementViewModel(this, m) : null;
        }
    }

    internal void Refresh()
    {
        OnPropertyChanged(nameof(Details));
        Owner.NotifyState();
    }
}

/// <summary>Editable parameter of a command.</summary>
public sealed partial class ScriptArgumentViewModel(ScriptLineViewModel line, int index, ScriptArgument argument) : ObservableObject
{
    private ScriptEditorViewModel Owner
    {
        get
        {
            return line.Owner;
        }
    }

    private ScriptParameter Parameter
    {
        get
        {
            return line.Node.Parameters[index];
        }
    }

    private int Raw
    {
        get
        {
            return line.Node.Values[index];
        }
    }

    public string Name { get; } = argument.Name;

    private bool IsAddress
    {
        get
        {
            return index == line.Node.TargetIndex;
        }
    }

    /// <summary>Movements have their own editor.</summary>
    public bool IsVisible
    {
        get
        {
            return argument.Type != ScriptArgumentType.Movement;
        }
    }

    /// <summary>The addresses of a locked file cannot be changed.</summary>
    public bool IsEnabled
    {
        get
        {
            return !IsAddress || Owner.CanRestructure;
        }
    }

    /// <summary>Typed value: decimal, hexadecimal ("0x800C") for a variable, line number for a jump.</summary>
    public string Value
    {
        get
        {
            return IsAddress
                ? Owner.NumberOf(line.Node.Target).ToString(CultureInfo.InvariantCulture)
                : ScriptNames.Format(argument.Type, Parameter, Raw);
        }
        set
        {
            if (value == Value)
            {
                return;
            }

            if (IsAddress)
            {
                if (ScriptNames.Parse(value, 4) is { } number && Owner.CommandAt(number) is { } target)
                {
                    Owner.Change(() => line.Node.Target = target, line.Node);
                }
            }
            else if (ScriptNames.Parse(value, Parameter.Size) is { } typed)
            {
                Set(typed);
            }
        }
    }

    private void Set(int value)
    {
        if (value == Raw)
        {
            return;
        }

        int count = line.Node.Parameters.Length;
        if (!Owner.Document.SetValue(line.Node, index, value))
        {
            Owner.Message = Owner.Document.LockReason ?? "";
            return;
        }

        if (line.Node.Parameters.Length != count)
        {
            Owner.Change(() => { }, line.Node); // the number of parameters depends on this value
            return;
        }

        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(Choice));
        OnPropertyChanged(nameof(Meaning));
        OnPropertyChanged(nameof(HasText));
        OnPropertyChanged(nameof(Text));
        line.Refresh();
    }

    public IReadOnlyList<ScriptChoice>? Choices
    {
        get
        {
            return Owner.Names.Choices(argument.Type);
        }
    }

    public bool HasChoices
    {
        get
        {
            return Choices is not null;
        }
    }

    public ScriptChoice? Choice
    {
        get
        {
            return ScriptNames.IsVariable(Parameter, Raw) ? null : Choices?.FirstOrDefault(c => c.Value == Raw);
        }
        set
        {
            if (value is not null)
            {
                Set(value.Value);
            }
        }
    }

    /// <summary>Short help next to the value.</summary>
    public string Meaning
    {
        get
        {
            if (IsAddress)
            {
                return line.Node.Target is ScriptCommandNode target
                    ? $"→ {Owner.Library.Catalog.Find(target.Opcode)?.Name ?? $"Commande 0x{target.Opcode:X4}"}"
                    : "aucune destination";
            }

            bool isVariable = ScriptNames.IsVariable(Parameter, Raw);
            if (argument.Type == ScriptArgumentType.Flag && !isVariable)
            {
                int uses = Owner.Library.FlagUses.GetValueOrDefault(Raw);
                return uses == 0 ? "aucun script ne s'en sert" : $"utilisé {uses} fois (scripts et cartes)";
            }

            return isVariable || argument.Type is ScriptArgumentType.Object or ScriptArgumentType.Color
                ? Owner.Names.Describe(argument, Parameter, Raw)
                : "";
        }
    }

    /// <summary>Value in the list of commands.</summary>
    public string Summary
    {
        get
        {
            if (argument.Type == ScriptArgumentType.Movement)
            {
                return line.Node.Target is ScriptMovementNode m ? ScriptMovementViewModel.Describe(m) : "aucun déplacement";
            }

            if (IsAddress)
            {
                return Owner.NumberOf(line.Node.Target) is > 0 and int n ? $"ligne {n}" : "aucune destination";
            }

            if (HasText)
            {
                return $"« {Text.Replace(@"\n", " ").Replace(@"\r", " ").Replace(@"\f", " ")} »";
            }

            string value = Owner.Names.Describe(argument, Parameter, Raw);
            return argument.Type is ScriptArgumentType.Number or ScriptArgumentType.Bool or ScriptArgumentType.Slot ? $"{Name} {value}" : value;
        }
    }

    // ------------------------------------------------------------------ Text of a message

    public bool HasText
    {
        get
        {
            return argument.Type == ScriptArgumentType.Message && !ScriptNames.IsVariable(Parameter, Raw) && Owner.TextOf(Raw) is not null;
        }
    }

    public string Text
    {
        get
        {
            return HasText ? Owner.TextOf(Raw)! : "";
        }
        set
        {
            if (!HasText || value == Text)
            {
                return;
            }

            Owner.Texts[Raw] = value;
            OnPropertyChanged();
            line.Refresh();
        }
    }

    /// <summary>Uses a new line of text, without changing the other commands that show the current one.</summary>
    [RelayCommand]
    private void NewText()
    {
        Set(Owner.AddText("Nouveau texte"));
    }
}

/// <summary>Editable steps of a movement.</summary>
public sealed partial class ScriptMovementViewModel : ObservableObject
{
    private readonly ScriptLineViewModel _line;
    private readonly ScriptMovementNode _node;

    public ScriptMovementViewModel(ScriptLineViewModel line, ScriptMovementNode node)
    {
        _line = line;
        _node = node;
        foreach (ScriptMovementStep step in node.Steps)
        {
            Steps.Add(new ScriptStepViewModel(this, step));
        }
    }

    public ObservableCollection<ScriptStepViewModel> Steps { get; } = [];

    public static IReadOnlyList<ScriptChoice> Actions { get; } = [.. ScriptMovements.Known.Select(k => new ScriptChoice(k.Code, k.Name))];

    public bool CanEdit
    {
        get
        {
            return _line.Owner.CanRestructure;
        }
    }

    private int OtherUses
    {
        get
        {
            return _line.Owner.Document.Commands.Count(c => c.Target == _node) - 1;
        }
    }

    public bool IsShared
    {
        get
        {
            return OtherUses > 0;
        }
    }

    public string SharedText
    {
        get
        {
            return $"Ce déplacement sert aussi à {OtherUses} autre(s) commande(s), qui changeront avec celle-ci.";
        }
    }

    public static string Describe(ScriptMovementNode node)
    {
        IEnumerable<string> steps = node.Steps.Take(4).Select(s => s.Count == 1 ? ScriptMovements.Name(s.Code) : $"{ScriptMovements.Name(s.Code)} ×{s.Count}");
        return string.Join(", ", steps) + (node.Steps.Count > 4 ? "…" : "");
    }

    internal void Changed()
    {
        _line.Refresh();
    }

    [RelayCommand]
    private void AddStep()
    {
        var step = new ScriptMovementStep(12, 1);
        _node.Steps.Add(step);
        Steps.Add(new ScriptStepViewModel(this, step));
        Changed();
    }

    internal void Remove(ScriptStepViewModel step)
    {
        _node.Steps.Remove(step.Step);
        Steps.Remove(step);
        Changed();
    }

    /// <summary>Gives this command its own movement, so that the others keep theirs.</summary>
    [RelayCommand]
    private void Separate()
    {
        ScriptEditorViewModel owner = _line.Owner;
        ScriptMovementNode copy = owner.NewMovement();
        copy.Steps.Clear();
        copy.Steps.AddRange(_node.Steps.Select(s => new ScriptMovementStep(s.Code, s.Count)));
        owner.Change(() => _line.Node.Target = copy, _line.Node);
    }
}

/// <summary>Step of a movement.</summary>
public sealed partial class ScriptStepViewModel(ScriptMovementViewModel owner, ScriptMovementStep step) : ObservableObject
{
    internal ScriptMovementStep Step { get; } = step;

    public ScriptMovementViewModel Owner { get; } = owner;

    public ScriptChoice? Action
    {
        get
        {
            return ScriptMovementViewModel.Actions.FirstOrDefault(a => a.Value == Step.Code);
        }
        set
        {
            if (value is not null)
            {
                SetCode(value.Value);
            }
        }
    }

    /// <summary>Number of the action, for the ones that have no name.</summary>
    public decimal? Code
    {
        get
        {
            return Step.Code;
        }
        set
        {
            SetCode((int)Math.Clamp(value ?? 0, 0, ScriptMovementNode.EndCode - 1));
        }
    }

    private void SetCode(int code)
    {
        if (code == Step.Code)
        {
            return;
        }

        Step.Code = code;
        OnPropertyChanged(nameof(Code));
        OnPropertyChanged(nameof(Action));
        Owner.Changed();
    }

    public decimal? Count
    {
        get
        {
            return Step.Count;
        }
        set
        {
            int count = (int)Math.Clamp(value ?? 1, 0, 0xFFFF);
            if (count == Step.Count)
            {
                return;
            }

            Step.Count = count;
            OnPropertyChanged();
            Owner.Changed();
        }
    }

    [RelayCommand]
    private void Remove()
    {
        Owner.Remove(this);
    }
}
