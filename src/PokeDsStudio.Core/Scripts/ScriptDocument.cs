using System.Buffers.Binary;

namespace PokeDsStudio.Core.Scripts;

/// <summary>How serious a script problem is.</summary>
public enum ScriptIssueLevel
{
    /// <summary>The game would crash or freeze: the file cannot be applied.</summary>
    Error,
    /// <summary>Probably a mistake, but harmless.</summary>
    Warning,
}

/// <summary>Problem found in an edited script.</summary>
public sealed record ScriptIssue(ScriptIssueLevel Level, ScriptNode Node, string Message);

/// <summary>
/// Script file that can be edited freely: commands can be added, removed and moved, and the addresses (entry points,
/// jumps, calls, movements) are recomputed when the file is written. An unchanged document gives back the same bytes.
/// </summary>
/// <remarks>
/// Layout of a file: one u32 per script (address relative to the end of the u32), the marker 0xFD13, then the commands
/// and the movements in any order. The commands are read byte by byte by the games, the movements by halfwords: a
/// movement is kept on a multiple of 4, like the original ones.
/// </remarks>
public sealed class ScriptDocument
{
    private const ushort TableEnd = 0xFD13;

    private readonly ScriptCommandTable _table;

    private ScriptDocument(ScriptCommandTable table)
    {
        _table = table;
    }

    /// <summary>Commands, movements and other data, in file order.</summary>
    public List<ScriptNode> Nodes { get; } = [];

    /// <summary>First command of each script (script 1 first).</summary>
    public List<ScriptNode> Entries { get; } = [];

    /// <summary>
    /// Why commands cannot be added, removed or moved in this file, or null if they can. The values of the parameters
    /// can always be changed.
    /// </summary>
    public string? LockReason { get; private set; }

    /// <summary>True if commands can be added, removed and moved.</summary>
    public bool CanRestructure
    {
        get
        {
            return LockReason is null;
        }
    }

    /// <summary>Commands only, in file order.</summary>
    public IEnumerable<ScriptCommandNode> Commands
    {
        get
        {
            return Nodes.OfType<ScriptCommandNode>();
        }
    }

    /// <summary>Reads a file, or returns null if it holds no script (level script, empty file).</summary>
    public static ScriptDocument? Parse(byte[] data, ScriptCommandTable table)
    {
        var file = ScriptFile.Parse((byte[])data.Clone(), table);
        if (file.IsCodeless)
        {
            return null;
        }

        var doc = new ScriptDocument(table);
        if (file.Errors > 0)
        {
            doc.LockReason = "Ce fichier contient des commandes propres à un lieu, que le logiciel ne sait pas lire : "
                + "les valeurs peuvent être changées, mais pas la liste des commandes.";
        }

        int start = file.EntryPoints.Count * 4 + 2;
        var pieces = new SortedDictionary<int, ScriptNode>();
        int end = start;
        foreach (ScriptCommand c in file.Commands)
        {
            if (c.Offset < end)
            {
                // Two paths read the same bytes differently: keep the first reading.
                doc.LockReason ??= "Deux scripts de ce fichier se chevauchent : seules les valeurs peuvent être changées.";
                continue;
            }

            pieces[c.Offset] = doc.ToNode(file, c);
            end = c.Offset + c.Length;
        }

        doc.AddMovements(file, pieces);
        doc.Fill(data, pieces, start, Targets(file, pieces));
        doc.Link(file, pieces);
        if (!doc.ToBytes().AsSpan().SequenceEqual(data))
        {
            throw new InvalidDataException("Le fichier de script ne peut pas être réécrit à l'identique.");
        }

        return doc;
    }

    private ScriptCommandNode ToNode(ScriptFile file, ScriptCommand c)
    {
        int[] values = new int[c.ParamSizes.Length];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = file.ReadParam(c, i);
        }

        ScriptParameter[] parameters = _table.Parameters(c.Opcode, values.Length > 0 ? values[0] : 0)!;
        return new ScriptCommandNode(c.Opcode, (ScriptParameter[])parameters.Clone(), values) { TargetIndex = TargetIndexOf(c.Opcode, parameters) };
    }

    private int TargetIndexOf(ushort opcode, ScriptParameter[] parameters)
    {
        (_, int target) = _table.FlowOf(opcode);
        return target >= 0 && target < parameters.Length && parameters[target].Size == 4 ? target : -1;
    }

    /// <summary>Address a command leads to in the original file, or -1.</summary>
    private static int TargetOffset(ScriptFile file, ScriptCommand c, ScriptCommandNode node)
    {
        return node.TargetIndex < 0 ? -1 : c.ParamOffsets[node.TargetIndex] + 4 + file.ReadParam(c, node.TargetIndex);
    }

    /// <summary>Decodes the movements, when they are complete and do not overlap anything.</summary>
    private void AddMovements(ScriptFile file, SortedDictionary<int, ScriptNode> pieces)
    {
        var starts = new SortedSet<int>();
        foreach (ScriptCommand c in file.Commands)
        {
            if (_table.FlowOf(c.Opcode).Flow == ScriptFlow.Movement && pieces.GetValueOrDefault(c.Offset) is ScriptCommandNode node)
            {
                starts.Add(TargetOffset(file, c, node));
            }
        }

        int[] codeStarts = [.. pieces.Keys];
        foreach (int at in starts.Where(s => s >= file.EntryPoints.Count * 4 + 2 && s < file.Data.Length && !pieces.ContainsKey(s)))
        {
            int index = Array.BinarySearch(codeStarts, at);
            int next = ~index < codeStarts.Length ? codeStarts[~index] : file.Data.Length;
            bool isInsideCommand = ~index > 0 && codeStarts[~index - 1] + pieces[codeStarts[~index - 1]].Length > at;
            int otherMovement = starts.GetViewBetween(at + 1, int.MaxValue).FirstOrDefault(int.MaxValue);
            if (!isInsideCommand && ReadMovement(file.Data, at, Math.Min(next, otherMovement)) is { } movement)
            {
                pieces[at] = movement;
            }
        }
    }

    private static ScriptMovementNode? ReadMovement(byte[] data, int at, int end)
    {
        var node = new ScriptMovementNode { IsAligned = at % 4 == 0 };
        for (int p = at; p + 4 <= end; p += 4)
        {
            int code = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(p));
            int count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(p + 2));
            if (code == ScriptMovementNode.EndCode)
            {
                node.EndCount = count;
                return node;
            }

            node.Steps.Add(new ScriptMovementStep(code, count));
        }

        return null;
    }

    /// <summary>Every address a script or a command leads to.</summary>
    private static SortedSet<int> Targets(ScriptFile file, SortedDictionary<int, ScriptNode> pieces)
    {
        var targets = new SortedSet<int>(file.EntryPoints);
        foreach (ScriptCommand c in file.Commands)
        {
            if (pieces.GetValueOrDefault(c.Offset) is ScriptCommandNode { TargetIndex: >= 0 } node)
            {
                targets.Add(TargetOffset(file, c, node));
            }
        }

        return targets;
    }

    /// <summary>Puts the pieces in order and fills the holes with raw data, cut at each target address.</summary>
    private void Fill(byte[] data, SortedDictionary<int, ScriptNode> pieces, int start, SortedSet<int> targets)
    {
        int at = start;
        foreach ((int offset, ScriptNode node) in pieces.ToList())
        {
            AddData(at, offset, node is ScriptMovementNode { IsAligned: true });
            Nodes.Add(node);
            at = offset + node.Length;
        }

        AddData(at, data.Length, false);

        void AddData(int from, int to, bool isBeforeAligned)
        {
            if (to <= from)
            {
                return;
            }

            // Zeros that only put the next movement on a multiple of 4 are recomputed when writing.
            if (isBeforeAligned && to - from < 4 && data.AsSpan(from, to - from).IndexOfAnyExcept((byte)0) < 0)
            {
                return;
            }

            foreach (int cut in (int[])[.. targets.GetViewBetween(from + 1, to), to])
            {
                if (cut == from)
                {
                    continue;
                }

                var raw = new ScriptDataNode(data[from..cut]);
                pieces[from] = raw;
                Nodes.Add(raw);
                from = cut;
            }
        }
    }

    /// <summary>Connects the entry points and the address parameters to their nodes.</summary>
    private void Link(ScriptFile file, SortedDictionary<int, ScriptNode> pieces)
    {
        foreach (int entry in file.EntryPoints)
        {
            Entries.Add(pieces.GetValueOrDefault(entry) ?? throw new InvalidDataException($"Script sans commande à l'adresse 0x{entry:X}."));
        }

        foreach (ScriptCommand c in file.Commands)
        {
            if (pieces.GetValueOrDefault(c.Offset) is not ScriptCommandNode { TargetIndex: >= 0 } node)
            {
                continue;
            }

            int target = TargetOffset(file, c, node);
            node.Target = pieces.GetValueOrDefault(target);
            if (node.Target is null)
            {
                LockReason ??= $"Une adresse de ce fichier (0x{target:X}) n'est pas comprise : seules les valeurs peuvent être changées.";
            }
        }
    }

    /// <summary>Writes the file, with all the addresses recomputed.</summary>
    public byte[] ToBytes()
    {
        int at = Entries.Count * 4 + 2;
        foreach (ScriptNode node in Nodes)
        {
            if (node is ScriptMovementNode { IsAligned: true })
            {
                at = (at + 3) & ~3;
            }

            node.Offset = at;
            at += node.Length;
        }

        byte[] data = new byte[at];
        for (int i = 0; i < Entries.Count; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(i * 4), Entries[i].Offset - (i * 4 + 4));
        }

        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(Entries.Count * 4), TableEnd);
        foreach (ScriptNode node in Nodes)
        {
            node.Write(data.AsSpan(node.Offset, node.Length));
        }

        return data;
    }

    // ------------------------------------------------------------------ Editing

    /// <summary>Creates a command with every value at 0 (not yet in the file).</summary>
    public ScriptCommandNode CreateCommand(ushort opcode, params int[] values)
    {
        ScriptParameter[] parameters = _table.Parameters(opcode, values.Length > 0 ? values[0] : 0)
            ?? throw new ArgumentException($"Commande inconnue : 0x{opcode:X4}.", nameof(opcode));
        int[] all = new int[parameters.Length];
        values.AsSpan(0, Math.Min(values.Length, all.Length)).CopyTo(all);
        return new ScriptCommandNode(opcode, (ScriptParameter[])parameters.Clone(), all) { TargetIndex = TargetIndexOf(opcode, parameters) };
    }

    /// <summary>
    /// Changes a value. The first value of some commands decides how many parameters follow: the list is then rebuilt,
    /// which is refused (false) if the file cannot be restructured.
    /// </summary>
    public bool SetValue(ScriptCommandNode command, int index, int value)
    {
        if (index == 0 && _table.HasVariableParameters(command.Opcode))
        {
            ScriptParameter[] parameters = _table.Parameters(command.Opcode, value)!;
            if (!parameters.AsSpan().SequenceEqual(command.Parameters))
            {
                if (!CanRestructure)
                {
                    return false;
                }

                int[] values = new int[parameters.Length];
                command.Values.AsSpan(0, Math.Min(values.Length, command.Values.Length)).CopyTo(values);
                command.Parameters = (ScriptParameter[])parameters.Clone();
                command.Values = values;
            }
        }

        command.Values[index] = value;
        return true;
    }

    /// <summary>Adds a node after another one.</summary>
    public void InsertAfter(ScriptNode node, ScriptNode added)
    {
        EnsureCanRestructure();
        Nodes.Insert(IndexOf(node) + 1, added);
    }

    /// <summary>Adds a node before another one: the scripts and jumps that led to it now start with the new node.</summary>
    public void InsertBefore(ScriptNode node, ScriptNode added)
    {
        EnsureCanRestructure();
        Nodes.Insert(IndexOf(node), added);
        Redirect(node, added, except: added);
    }

    /// <summary>
    /// Removes a command: the scripts and jumps that led to it now lead to the next one. Returns false if that is
    /// impossible (nothing executable follows).
    /// </summary>
    public bool Remove(ScriptNode node)
    {
        EnsureCanRestructure();
        int index = IndexOf(node);
        if (IsTarget(node, except: node))
        {
            if (index + 1 >= Nodes.Count || Nodes[index + 1].GetType() != node.GetType())
            {
                return false;
            }

            Redirect(node, Nodes[index + 1], except: node);
        }

        Nodes.RemoveAt(index);
        return true;
    }

    /// <summary>
    /// Swaps a command with the one just before it. The jumps keep leading to the same place: a block that starts at
    /// the first command still starts there after the swap.
    /// </summary>
    public bool MoveUp(ScriptNode node)
    {
        EnsureCanRestructure();
        int index = IndexOf(node);
        if (index == 0 || node is not ScriptCommandNode || Nodes[index - 1] is not ScriptCommandNode)
        {
            return false;
        }

        ScriptNode previous = Nodes[index - 1];
        (Nodes[index - 1], Nodes[index]) = (node, previous);
        for (int i = 0; i < Entries.Count; i++)
        {
            Entries[i] = Swap(Entries[i]);
        }

        foreach (ScriptCommandNode c in Commands.Where(c => c.Target is not null))
        {
            c.Target = Swap(c.Target!);
        }

        return true;

        ScriptNode Swap(ScriptNode target)
        {
            return target == node ? previous : target == previous ? node : target;
        }
    }

    /// <summary>Swaps a command with the one just after it (see <see cref="MoveUp"/>).</summary>
    public bool MoveDown(ScriptNode node)
    {
        int index = IndexOf(node);
        return node is ScriptCommandNode && index + 1 < Nodes.Count && Nodes[index + 1] is ScriptCommandNode next && MoveUp(next);
    }

    /// <summary>Adds nodes at the end of the file (new block of commands, new movement).</summary>
    public void Append(params IEnumerable<ScriptNode> nodes)
    {
        EnsureCanRestructure();
        Nodes.AddRange(nodes);
    }

    /// <summary>Adds a script made of the given commands at the end of the file and returns its number (1 for the first).</summary>
    public int AddScript(params IReadOnlyList<ScriptNode> nodes)
    {
        ArgumentOutOfRangeException.ThrowIfZero(nodes.Count);
        Append(nodes);
        Entries.Add(nodes[0]);
        return Entries.Count;
    }

    /// <summary>True if a script, a jump or a movement command leads to this node.</summary>
    public bool IsTarget(ScriptNode node, ScriptNode? except = null)
    {
        return Entries.Contains(node) || Commands.Any(c => c.Target == node && c != except);
    }

    private void Redirect(ScriptNode from, ScriptNode to, ScriptNode except)
    {
        for (int i = 0; i < Entries.Count; i++)
        {
            if (Entries[i] == from)
            {
                Entries[i] = to;
            }
        }

        foreach (ScriptCommandNode c in Commands.Where(c => c.Target == from && c != except))
        {
            c.Target = to;
        }
    }

    private int IndexOf(ScriptNode node)
    {
        int index = Nodes.IndexOf(node);
        return index >= 0 ? index : throw new ArgumentException("Cet élément n'est pas dans le fichier.", nameof(node));
    }

    private void EnsureCanRestructure()
    {
        if (LockReason is not null)
        {
            throw new InvalidOperationException(LockReason);
        }
    }

    // ------------------------------------------------------------------ Reading the flow

    /// <summary>Nodes a script can reach from a command (the jumps, calls and movements included), in file order.</summary>
    public List<ScriptNode> Reachable(params IEnumerable<ScriptNode> from)
    {
        var positions = new Dictionary<ScriptNode, int>(Nodes.Count);
        for (int i = 0; i < Nodes.Count; i++)
        {
            positions[Nodes[i]] = i;
        }

        var seen = new HashSet<int>();
        var pending = new Stack<ScriptNode>(from);
        while (pending.TryPop(out ScriptNode? node))
        {
            int i = positions[node];
            while (i < Nodes.Count && seen.Add(i))
            {
                if (Nodes[i] is not ScriptCommandNode command)
                {
                    break;
                }

                if (command.Target is not null)
                {
                    pending.Push(command.Target);
                }

                if (_table.FlowOf(command.Opcode).Flow is ScriptFlow.End or ScriptFlow.Jump)
                {
                    break;
                }

                i++;
            }
        }

        return [.. seen.Order().Select(i => Nodes[i])];
    }

    /// <summary>
    /// Finds what would crash the game: a script that runs past its last command, a jump that leads to a movement, a
    /// movement command that leads to commands. Files that cannot be restructured are not checked.
    /// </summary>
    public List<ScriptIssue> Check()
    {
        var issues = new List<ScriptIssue>();
        if (!CanRestructure)
        {
            return issues;
        }

        for (int i = 0; i < Nodes.Count; i++)
        {
            if (Nodes[i] is not ScriptCommandNode command)
            {
                continue;
            }

            ScriptFlow flow = _table.FlowOf(command.Opcode).Flow;
            if (flow is not (ScriptFlow.End or ScriptFlow.Jump) && (i + 1 >= Nodes.Count || Nodes[i + 1] is not ScriptCommandNode))
            {
                issues.Add(new(ScriptIssueLevel.Error, command, "Rien ne suit cette commande : ajoute une fin de script ou un saut."));
            }

            if (command.TargetIndex < 0)
            {
                continue;
            }

            bool isMovement = flow == ScriptFlow.Movement;
            if (command.Target is null)
            {
                issues.Add(new(ScriptIssueLevel.Error, command, isMovement ? "Aucun déplacement choisi." : "Aucune destination choisie."));
            }
            else if (!isMovement && command.Target is not ScriptCommandNode)
            {
                issues.Add(new(ScriptIssueLevel.Error, command, "La destination n'est pas une commande."));
            }
            else if (isMovement && command.Target is ScriptCommandNode)
            {
                issues.Add(new(ScriptIssueLevel.Error, command, "La destination n'est pas un déplacement."));
            }
        }

        HashSet<ScriptNode> reached = [.. Reachable(Entries)];
        issues.AddRange(Commands.Where(c => !reached.Contains(c))
            .Select(c => new ScriptIssue(ScriptIssueLevel.Warning, c, "Cette commande n'est jamais exécutée.")));
        return issues;
    }
}
