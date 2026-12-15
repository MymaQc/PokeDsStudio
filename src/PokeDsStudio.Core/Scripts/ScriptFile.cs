using System.Buffers.Binary;

namespace PokeDsStudio.Core.Scripts;

/// <summary>A decoded command: position in the file, opcode and position/size of each parameter.</summary>
public sealed record ScriptCommand(int Offset, ushort Opcode, int[] ParamOffsets, int[] ParamSizes)
{
    /// <summary>Total size of the command in bytes: 2 for the opcode plus all parameter sizes.</summary>
    public int Length
    {
        get
        {
            return 2 + ParamSizes.Sum();
        }
    }
}

/// <summary>
/// Event script file (Gen 4 and 5): table of relative addresses (u32) terminated by 0xFD13,
/// then the code. Decoding follows the flow (jumps, calls) from each entry point; movement
/// data is not decoded. The file is never rewritten as a whole: changes
/// are made in place on the parameters (exact round trip guaranteed).
/// </summary>
public sealed class ScriptFile
{
    /// <summary>Raw bytes of the script file, modified in place by parameter writes.</summary>
    public byte[] Data { get; }

    /// <summary>Byte offsets in the file of the entry points, read from the address table.</summary>
    public IReadOnlyList<int> EntryPoints { get; }

    /// <summary>Decoded commands, sorted by position (no duplicates).</summary>
    public IReadOnlyList<ScriptCommand> Commands { get; }

    /// <summary>Code paths whose decoding failed (unknown command, overrun…).</summary>
    public int Errors
    {
        get
        {
            return ErrorDetails.Count;
        }
    }

    /// <summary>Details of the failures (position and opcode), for diagnostics.</summary>
    public IReadOnlyList<(int Offset, int Opcode, string Trail)> ErrorDetails { get; }

    /// <summary>File without a script table (level script, data…).</summary>
    public bool IsCodeless
    {
        get
        {
            return EntryPoints.Count == 0;
        }
    }

    private ScriptFile(byte[] data, List<int> entries, List<ScriptCommand> commands, List<(int, int, string)> errors)
    {
        Data = data;
        EntryPoints = entries;
        Commands = commands;
        ErrorDetails = errors;
    }

    /// <summary>
    /// Decodes a script file by following jumps and calls from each entry point, using the given command table.
    /// </summary>
    public static ScriptFile Parse(byte[] data, ScriptCommandTable table)
    {
        List<int> entries = ReadEntryPoints(data);
        var commands = new SortedDictionary<int, ScriptCommand>();
        var pending = new Stack<(int Pos, string Trail)>(entries.AsEnumerable().Reverse().Select(e => (e, "")));
        var visited = new HashSet<int>();
        var errors = new List<(int, int, string)>();

        while (pending.Count > 0)
        {
            (int pos, string trail) = pending.Pop();
            while (true)
            {
                if (!visited.Add(pos))
                {
                    break; // already decoded from here on
                }

                if (pos < 0 || pos + 2 > data.Length)
                {
                    errors.Add((pos, -1, trail));
                    break;
                }

                ushort op = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos));
                int[]? sizes = table.ParameterSizes(op, data, pos + 2);
                if (sizes is null)
                {
                    errors.Add((pos, op, trail));
                    break;
                }

                int[] offsets = new int[sizes.Length];
                int p = pos + 2;
                for (int i = 0; i < sizes.Length; i++)
                {
                    offsets[i] = p;
                    p += sizes[i];
                }

                var cmd = new ScriptCommand(pos, op, offsets, sizes);
                trail = trail.Length > 40 ? trail[^35..] + $" {op:X4}" : trail + $" {op:X4}";
                commands[pos] = cmd;

                (ScriptFlow flow, int target) = table.FlowOf(op);
                if (flow is ScriptFlow.Jump or ScriptFlow.Branch && target < sizes.Length && sizes[target] == 4)
                {
                    int rel = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offsets[target]));
                    pending.Push((offsets[target] + 4 + rel, trail));
                }

                if (flow is ScriptFlow.End or ScriptFlow.Jump)
                {
                    break;
                }

                pos = p;
            }
        }

        return new ScriptFile(data, entries, [.. commands.Values], errors);
    }

    /// <summary>Entry points: u32 relative (to the end of each u32) up to the 0xFD13 marker.</summary>
    private static List<int> ReadEntryPoints(byte[] data)
    {
        var list = new List<int>();
        for (int pos = 0; pos + 2 <= data.Length; pos += 4)
        {
            if (BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos)) == 0xFD13)
            {
                return list;
            }

            if (pos + 4 > data.Length)
            {
                break;
            }

            uint value = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos));
            long target = pos + 4 + (long)value;
            if (target <= 0 || target >= data.Length)
            {
                return []; // not a script file (level script, data…)
            }

            list.Add((int)target);
        }

        return [];
    }

    /// <summary>Reads a command parameter as an unsigned little-endian value of 1, 2 or 4 bytes.</summary>
    public int ReadParam(ScriptCommand cmd, int index)
    {
        return cmd.ParamSizes[index] switch
        {
            1 => Data[cmd.ParamOffsets[index]],
            2 => BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(cmd.ParamOffsets[index])),
            _ => BinaryPrimitives.ReadInt32LittleEndian(Data.AsSpan(cmd.ParamOffsets[index])),
        };
    }

    /// <summary>
    /// Writes a value into a command parameter in place, using the parameter's size of 1, 2 or 4 bytes.
    /// </summary>
    public void WriteParam(ScriptCommand cmd, int index, int value)
    {
        switch (cmd.ParamSizes[index])
        {
            case 1:
            {
                Data[cmd.ParamOffsets[index]] = (byte)value;
                break;
            }
            case 2:
            {
                BinaryPrimitives.WriteUInt16LittleEndian(Data.AsSpan(cmd.ParamOffsets[index]), (ushort)value);
                break;
            }
            default:
            {
                BinaryPrimitives.WriteInt32LittleEndian(Data.AsSpan(cmd.ParamOffsets[index]), value);
                break;
            }
        }
    }
}
