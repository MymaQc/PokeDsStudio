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

/// <summary>
/// Script command table of a game family: size of each parameter, and control commands
/// (jumps, calls, ends). The sizes come from the DSPRE database (Resources/script_commands_*.txt files).
/// </summary>
public sealed class ScriptCommandTable
{
    private readonly Dictionary<ushort, int[]> _fixed = [];
    private readonly Dictionary<ushort, (int FirstSize, Dictionary<int, int[]> ByValue)> _variable = [];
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
                        var byValue = new Dictionary<int, int[]>();
                        foreach (string p in parts.Skip(2))
                        {
                            string[] kv = p.Split('=');
                            byValue[int.Parse(kv[0])] = kv[1].Length == 0 ? [] : kv[1].Split(',').Select(int.Parse).ToArray();
                        }

                        _variable[op] = (int.Parse(parts[1][1..]), byValue);
                    }
                    else
                    {
                        _fixed[op] = parts.Skip(1).Select(int.Parse).ToArray();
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
                        [0x1F] = (ScriptFlow.Branch, 1),   // If (conditional jump)
                        [0x64] = (ScriptFlow.Movement, 1), // ApplyMovement
                    };
            }
        }
    }

    private static readonly Dictionary<GameFamily, ScriptCommandTable> s_cache = [];

    /// <summary>
    /// Returns the cached command table for a game family, loading it from the DSPRE resource file on first use.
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

    /// <summary>
    /// Parameter sizes of the command read at <paramref name="paramStart"/> (right after the opcode),
    /// or null if the command is unknown or runs past the data.
    /// </summary>
    public int[]? ParameterSizes(ushort opcode, ReadOnlySpan<byte> data, int paramStart)
    {
        if (_fixed.TryGetValue(opcode, out int[]? sizes))
        {
            return paramStart + sizes.Sum() <= data.Length ? sizes : null;
        }

        if (!_variable.TryGetValue(opcode, out (int FirstSize, Dictionary<int, int[]> ByValue) v) || paramStart + v.FirstSize > data.Length)
        {
            return null;
        }

        int first = v.FirstSize switch
        {
            1 => data[paramStart],
            2 => BinaryPrimitives.ReadUInt16LittleEndian(data[paramStart..]),
            _ => (int)BinaryPrimitives.ReadUInt32LittleEndian(data[paramStart..]),
        };
        int[] rest = v.ByValue.TryGetValue(first, out int[]? r) ? r : [];
        int[] all = [v.FirstSize, .. rest];
        return paramStart + all.Sum() <= data.Length ? all : null;
    }
}
