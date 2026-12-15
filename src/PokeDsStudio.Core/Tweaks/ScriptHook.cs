using System.Buffers.Binary;
using PokeDsStudio.Core.Scripts;

namespace PokeDsStudio.Core.Tweaks;

/// <summary>
/// Hook in a script file (Gen 4 and 5), without shifting the existing code:
/// the original commands from a position (at least 6 bytes, the size of a jump) are replaced by a jump
/// to a block added at the end of the file. This block contains: the copied original commands, the added code, then a
/// return jump right after the replaced commands. The remaining bytes of the replaced area are no longer executed and
/// keep their original value. Removing the hook copies the original commands back and truncates the file.
/// </summary>
internal static class ScriptHook
{
    /// <summary>Size of a jump: u16 opcode + s32 relative address.</summary>
    public const int JumpSize = 6;

    public static ushort JumpOpcode(int generation)
    {
        return generation == 4 ? (ushort)0x16 : (ushort)0x1E;
    }

    /// <summary>A hook in place: jump at <see cref="Site"/> to the block <see cref="Block"/>.</summary>
    public sealed record Hook(int Site, int Block, int Length);

    /// <summary>
    /// Length of the replaceable commands starting at the command <paramref name="index"/> (at least
    /// <see cref="JumpSize"/>), or null if impossible: non-contiguous commands, control command (jump, call, end,
    /// movement) or an address targeted by a jump / entry point inside the area.
    /// </summary>
    public static int? ReplaceableLength(ScriptFile s, ScriptCommandTable table, int index)
    {
        int start = s.Commands[index].Offset;
        int end = start;
        for (int i = index; i < s.Commands.Count && end - start < JumpSize; i++)
        {
            ScriptCommand c = s.Commands[i];
            if (c.Offset != end || table.FlowOf(c.Opcode).Flow != ScriptFlow.Normal)
            {
                return null;
            }

            end += c.Length;
        }

        if (end - start < JumpSize)
        {
            return null;
        }

        foreach (int target in Targets(s, table))
        {
            if (target > start && target < end)
            {
                return null;
            }
        }

        return end - start;
    }

    /// <summary>Addresses targeted by the file's entry points, jumps and calls.</summary>
    public static IEnumerable<int> Targets(ScriptFile s, ScriptCommandTable table)
    {
        foreach (int e in s.EntryPoints)
        {
            yield return e;
        }

        foreach (ScriptCommand c in s.Commands)
        {
            (ScriptFlow flow, int param) = table.FlowOf(c.Opcode);
            if (flow is ScriptFlow.Jump or ScriptFlow.Branch && param < c.ParamSizes.Length && c.ParamSizes[param] == 4)
            {
                yield return c.ParamOffsets[param] + 4 + s.ReadParam(c, param);
            }
        }
    }

    /// <summary>If the command at <paramref name="site"/> is a jump to an end-of-file block, its target.</summary>
    public static int? JumpTarget(byte[] data, int site, int generation)
    {
        if (site < 0 || site + JumpSize > data.Length || BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(site)) != JumpOpcode(generation))
        {
            return null;
        }

        long target = site + JumpSize + (long)BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(site + 2));
        return target > site && target < data.Length ? (int)target : null;
    }

    /// <summary>
    /// Places the hook: returns the new file content. <paramref name="added"/> is the code inserted after the
    /// <paramref name="length"/> bytes of original commands.
    /// </summary>
    public static byte[] Install(byte[] data, int site, int length, ReadOnlySpan<byte> added, int generation)
    {
        int block = data.Length; // scripts are read byte by byte: no alignment
        byte[] result = new byte[block + length + added.Length + JumpSize];
        data.CopyTo(result, 0);
        data.AsSpan(site, length).CopyTo(result.AsSpan(block));
        added.CopyTo(result.AsSpan(block + length));
        WriteJump(result, block + length + added.Length, site + length, generation);
        WriteJump(result, site, block, generation);
        return result;
    }

    /// <summary>
    /// Removes the hook: copies the original commands back and, if the block ends the file, truncates the file to its
    /// original size (start of the block).
    /// </summary>
    public static byte[] Remove(byte[] data, int site, int block, int length, int blockLength)
    {
        byte[] result = (byte[])data.Clone();
        data.AsSpan(block, length).CopyTo(result.AsSpan(site));
        if (block + blockLength == data.Length)
        {
            Array.Resize(ref result, block);
        }

        return result;
    }

    public static void WriteJump(byte[] data, int at, int target, int generation)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at), JumpOpcode(generation));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(at + 2), target - (at + JumpSize));
    }
}
