using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using PokeDsStudio.Core.Games;

namespace PokeDsStudio.Core.Scripts;

/// <summary>Role of a command in the script flow.</summary>
public enum ScriptFlow
{
    /// <summary>Ordinary command: execution continues after it.</summary>
    Normal,
    /// <summary>End of the script (End, Return).</summary>
    End,
    /// <summary>Unconditional jump to a relative address (the flow does not continue after it).</summary>
    Jump,
    /// <summary>Conditional call or jump: the flow continues after it AND at the target address.</summary>
    Branch,
    /// <summary>Reference to movement data (not code).</summary>
    Movement,
}

/// <summary>How the game reads a script parameter.</summary>
public enum ScriptParameterKind
{
    /// <summary>Plain number.</summary>
    Number,
    /// <summary>Number, or the value of a variable when it is a variable number (0x4000 and above).</summary>
    Value,
    /// <summary>Variable the command reads or writes.</summary>
    Variable,
}

/// <summary>Size in bytes (1, 2 or 4) and kind of a script parameter.</summary>
public readonly record struct ScriptParameter(int Size, ScriptParameterKind Kind);

/// <summary>
/// Script command table of a game family: size of each parameter, and control commands
/// (jumps, calls, ends). The sizes were deduced from the code of each game, by running every command handler on a dummy
/// script and recording what it reads (Resources/script_commands_*.txt files).
/// </summary>
public sealed class ScriptCommandTable
{
    private readonly Dictionary<ushort, ScriptParameter[]> _fixed = [];
    private readonly Dictionary<ushort, (int FirstSize, Dictionary<int, ScriptParameter[]> ByValue)> _variable = [];
    private readonly Dictionary<ushort, (ScriptFlow Flow, int TargetParam)> _flow;

    /// <summary>Generation of the game family (4 or 5) this command table describes.</summary>
    public int Generation { get; }

    private ScriptCommandTable(int generation, string resource)
    {
        Generation = generation;
        using (Stream stream = typeof(ScriptCommandTable).Assembly.GetManifestResourceStream($"PokeDsStudio.Core.Resources.{resource}")
            ?? throw new InvalidOperationException($"Table de commandes de script introuvable : {resource}"))
        {
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                while (reader.ReadLine() is { } line)
                {
                    if (line.Length < 4 || line[0] == '#')
                    {
                        continue;
                    }

                    string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    ushort op = ushort.Parse(parts[0], NumberStyles.HexNumber);
                    if (parts.Length > 1 && parts[1].StartsWith('*'))
                    {
                        var byValue = new Dictionary<int, ScriptParameter[]>();
                        foreach (string p in parts.Skip(2))
                        {
                            string[] kv = p.Split('=');
                            byValue[int.Parse(kv[0])] = [.. kv[1].Split(',').Select(ParseParameter)];
                        }

                        _variable[op] = (int.Parse(parts[1][1..]), byValue);
                    }
                    else
                    {
                        _fixed[op] = [.. parts.Skip(1).Select(ParseParameter)];
                    }
                }

                // Control commands: (role, index of the parameter holding the s32 relative address).
                _flow = generation == 4
                    ? new()
                    {
                        [0x02] = (ScriptFlow.End, -1),     // End
                        [0x1B] = (ScriptFlow.End, -1),     // Return
                        [0x16] = (ScriptFlow.Jump, 0),     // Jump
                        [0x1A] = (ScriptFlow.Branch, 0),   // Call
                        [0x17] = (ScriptFlow.Branch, 1),   // JumpIfObjId
                        [0x18] = (ScriptFlow.Branch, 1),   // JumpIfBgId
                        [0x19] = (ScriptFlow.Branch, 1),   // JumpIfPlayerDir
                        [0x1C] = (ScriptFlow.Branch, 1),   // JumpIf
                        [0x1D] = (ScriptFlow.Branch, 1),   // CallIf
                        [0x5E] = (ScriptFlow.Movement, 1), // ApplyMovement
                    }
                    : new()
                    {
                        [0x02] = (ScriptFlow.End, -1),     // End
                        [0x05] = (ScriptFlow.End, -1),     // Return
                        [0x1E] = (ScriptFlow.Jump, 0),     // Jump
                        [0x04] = (ScriptFlow.Branch, 0),   // Call
                        [0x1F] = (ScriptFlow.Branch, 1),   // JumpIf
                        [0x20] = (ScriptFlow.Branch, 1),   // CallIf
                        [0x64] = (ScriptFlow.Movement, 1), // ApplyMovement
                    };
            }
        }
    }

    private static ScriptParameter ParseParameter(string token)
    {
        return token switch
        {
            "v" => new(2, ScriptParameterKind.Value),
            "p" => new(2, ScriptParameterKind.Variable),
            _ => new(int.Parse(token), ScriptParameterKind.Number),
        };
    }

    private static readonly Dictionary<GameFamily, ScriptCommandTable> s_cache = [];

    /// <summary>
    /// Returns the cached command table for a game family, loading it from its resource file on first use.
    /// </summary>
    public static ScriptCommandTable For(GameFamily family)
    {
        lock (s_cache)
        {
            if (!s_cache.TryGetValue(family, out ScriptCommandTable? table))
            {
                table = family switch
                {
                    GameFamily.DiamondPearl => new ScriptCommandTable(4, "script_commands_dp.txt"),
                    GameFamily.Platinum => new ScriptCommandTable(4, "script_commands_pt.txt"),
                    GameFamily.HeartGoldSoulSilver => new ScriptCommandTable(4, "script_commands_hgss.txt"),
                    GameFamily.BlackWhite => new ScriptCommandTable(5, "script_commands_bw.txt"),
                    _ => new ScriptCommandTable(5, "script_commands_b2w2.txt"),
                };
                s_cache[family] = table;
            }

            return table;
        }
    }

    /// <summary>
    /// Returns the control-flow kind of an opcode and the index of its target parameter, or Normal and -1 if it has
    /// none.
    /// </summary>
    public (ScriptFlow Flow, int TargetParam) FlowOf(ushort opcode)
    {
        return _flow.TryGetValue(opcode, out (ScriptFlow Flow, int TargetParam) f) ? f : (ScriptFlow.Normal, -1);
    }

    /// <summary>Opcodes known for the game, in order.</summary>
    public IEnumerable<ushort> Opcodes
    {
        get
        {
            return _fixed.Keys.Concat(_variable.Keys).Order();
        }
    }

    /// <summary>True if the game has a command with this opcode.</summary>
    public bool IsKnown(ushort opcode)
    {
        return _fixed.ContainsKey(opcode) || _variable.ContainsKey(opcode);
    }

    /// <summary>
    /// Parameters of a command. Some commands have more or fewer of them depending on the value of the first one
    /// (<paramref name="firstValue"/>, ignored by the others). Returns null if the command is unknown.
    /// </summary>
    public ScriptParameter[]? Parameters(ushort opcode, int firstValue = 0)
    {
        if (_fixed.TryGetValue(opcode, out ScriptParameter[]? parameters))
        {
            return parameters;
        }

        return _variable.TryGetValue(opcode, out (int FirstSize, Dictionary<int, ScriptParameter[]> ByValue) v)
            ? [new ScriptParameter(v.FirstSize, ScriptParameterKind.Number), .. v.ByValue.GetValueOrDefault(firstValue, [])]
            : null;
    }

    /// <summary>True if the number of parameters depends on the value of the first one.</summary>
    public bool HasVariableParameters(ushort opcode)
    {
        return _variable.ContainsKey(opcode);
    }

    /// <summary>
    /// Parameter sizes of the command read at <paramref name="paramStart"/> (right after the opcode),
    /// or null if the command is unknown or runs past the data.
    /// </summary>
    public int[]? ParameterSizes(ushort opcode, ReadOnlySpan<byte> data, int paramStart)
    {
        int first = 0;
        if (_variable.TryGetValue(opcode, out (int FirstSize, Dictionary<int, ScriptParameter[]> ByValue) v))
        {
            if (paramStart + v.FirstSize > data.Length)
            {
                return null;
            }

            first = v.FirstSize == 1 ? data[paramStart] : BinaryPrimitives.ReadUInt16LittleEndian(data[paramStart..]);
        }

        int[]? sizes = Parameters(opcode, first)?.Select(q => q.Size).ToArray();
        return sizes is not null && paramStart + sizes.Sum() <= data.Length ? sizes : null;
    }
}
