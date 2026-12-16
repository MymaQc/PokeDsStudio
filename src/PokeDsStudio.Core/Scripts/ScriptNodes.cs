using System.Buffers.Binary;

namespace PokeDsStudio.Core.Scripts;

/// <summary>Piece of a script file: a command, a movement or bytes kept as they are.</summary>
public abstract class ScriptNode
{
    /// <summary>Position in the file, recomputed by <see cref="ScriptDocument.ToBytes"/>.</summary>
    public int Offset { get; internal set; }

    /// <summary>Size in bytes, without the padding that may come before a movement.</summary>
    public abstract int Length { get; }

    internal abstract void Write(Span<byte> destination);
}

/// <summary>
/// Script command. A parameter that holds an address is described by <see cref="Target"/> (the node it leads to):
/// its value in <see cref="Values"/> is only used when the target could not be found.
/// </summary>
public sealed class ScriptCommandNode : ScriptNode
{
    /// <summary>Creates a command with the given parameters and values.</summary>
    public ScriptCommandNode(ushort opcode, ScriptParameter[] parameters, int[] values)
    {
        if (parameters.Length != values.Length)
        {
            throw new ArgumentException("Nombre de paramètres incorrect.", nameof(values));
        }

        Opcode = opcode;
        Parameters = parameters;
        Values = values;
    }

    /// <summary>Number of the command.</summary>
    public ushort Opcode { get; }

    /// <summary>Size and kind of each parameter.</summary>
    public ScriptParameter[] Parameters { get; internal set; }

    /// <summary>Value of each parameter (unsigned for 1 and 2 bytes, signed for 4 bytes).</summary>
    public int[] Values { get; internal set; }

    /// <summary>Index of the parameter that holds an address, or -1.</summary>
    public int TargetIndex { get; internal set; } = -1;

    /// <summary>Command or movement the address parameter leads to.</summary>
    public ScriptNode? Target { get; set; }

    /// <inheritdoc/>
    public override int Length
    {
        get
        {
            return 2 + Parameters.Sum(p => p.Size);
        }
    }

    internal override void Write(Span<byte> destination)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(destination, Opcode);
        int at = 2;
        for (int i = 0; i < Parameters.Length; i++)
        {
            // An address is relative to the end of its parameter.
            int value = i == TargetIndex && Target is not null ? Target.Offset - (Offset + at + 4) : Values[i];
            switch (Parameters[i].Size)
            {
                case 1:
                {
                    destination[at] = (byte)value;
                    break;
                }
                case 2:
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(destination[at..], (ushort)value);
                    break;
                }
                default:
                {
                    BinaryPrimitives.WriteInt32LittleEndian(destination[at..], value);
                    break;
                }
            }

            at += Parameters[i].Size;
        }
    }
}

/// <summary>One step of a movement: what the character does and how many times.</summary>
public sealed class ScriptMovementStep(int code, int count)
{
    /// <summary>Number of the action (look, walk, jump, wait…).</summary>
    public int Code { get; set; } = code;

    /// <summary>Number of repetitions.</summary>
    public int Count { get; set; } = count;
}

/// <summary>Movement of a character: a list of steps, ended by the action 0xFE.</summary>
public sealed class ScriptMovementNode : ScriptNode
{
    /// <summary>Number of the action that ends a movement.</summary>
    public const int EndCode = 0xFE;

    /// <summary>Steps, without the end.</summary>
    public List<ScriptMovementStep> Steps { get; } = [];

    /// <summary>Count stored with the end action (0 almost everywhere), kept as it is.</summary>
    internal int EndCount { get; set; }

    /// <summary>The movement starts on a multiple of 4 (the zeros before it are recomputed).</summary>
    internal bool IsAligned { get; set; } = true;

    /// <inheritdoc/>
    public override int Length
    {
        get
        {
            return (Steps.Count + 1) * 4;
        }
    }

    internal override void Write(Span<byte> destination)
    {
        for (int i = 0; i < Steps.Count; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(destination[(i * 4)..], (ushort)Steps[i].Code);
            BinaryPrimitives.WriteUInt16LittleEndian(destination[(i * 4 + 2)..], (ushort)Steps[i].Count);
        }

        BinaryPrimitives.WriteUInt16LittleEndian(destination[(Steps.Count * 4)..], EndCode);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[(Steps.Count * 4 + 2)..], (ushort)EndCount);
    }
}

/// <summary>Bytes that are not understood (or never used), kept as they are.</summary>
public sealed class ScriptDataNode(byte[] bytes) : ScriptNode
{
    /// <summary>Content of the area.</summary>
    public byte[] Bytes { get; } = bytes;

    /// <inheritdoc/>
    public override int Length
    {
        get
        {
            return Bytes.Length;
        }
    }

    internal override void Write(Span<byte> destination)
    {
        Bytes.CopyTo(destination);
    }
}
