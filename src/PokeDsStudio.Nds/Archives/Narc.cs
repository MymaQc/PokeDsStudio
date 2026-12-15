using System.Buffers.Binary;
using System.Text;

namespace PokeDsStudio.Nds.Archives;

/// <summary>
/// NARC ("Nitro ARChive") archive: nearly all the data of the Pokémon DS games
/// (stats, trainers, text, scripts, graphics…) is stored in these archives.
/// </summary>
public sealed class Narc
{
    private static readonly byte[] s_defaultBtnf = [0x04, 0, 0, 0, 0, 0, 0x01, 0];

    /// <summary>Raw contents of each file of the archive, in file number order.</summary>
    public List<byte[]> Files { get; }

    /// <summary>Raw content of the BTNF section (file names, almost always absent/anonymous).</summary>
    public byte[] FileNameTable { get; set; }

    /// <summary>Creates an empty archive with a default file name table.</summary>
    public Narc() : this([], s_defaultBtnf) { }

    /// <summary>Creates an archive from a list of files and an optional file name table.</summary>
    public Narc(List<byte[]> files, byte[]? fileNameTable = null)
    {
        Files = files;
        FileNameTable = fileNameTable ?? s_defaultBtnf;
    }

    /// <summary>Number of files in the archive.</summary>
    public int Count
    {
        get
        {
            return Files.Count;
        }
    }

    /// <summary>Contents of the file with the given number.</summary>
    public byte[] this[int index]
    {
        get
        {
            return Files[index];
        }
        set
        {
            Files[index] = value;
        }
    }

    /// <summary>True if the data starts with the NARC signature and is long enough for a header.</summary>
    public static bool IsNarc(ReadOnlySpan<byte> data)
    {
        return data.Length >= 16 && data[..4].SequenceEqual("NARC"u8);
    }

    /// <summary>Parses NARC bytes into an archive, and throws InvalidDataException if the data is not a NARC.</summary>
    public static Narc Parse(ReadOnlySpan<byte> data)
    {
        if (!IsNarc(data))
        {
            throw new InvalidDataException("Ce fichier n'est pas une archive NARC.");
        }

        int headerSize = BinaryPrimitives.ReadUInt16LittleEndian(data[12..]);
        int pos = headerSize;

        ReadOnlySpan<byte> btaf = default;
        ReadOnlySpan<byte> btnf = default;
        int gmifData = -1;
        while (pos + 8 <= data.Length)
        {
            string magic = Encoding.ASCII.GetString(data.Slice(pos, 4));
            int size = (int)BinaryPrimitives.ReadUInt32LittleEndian(data[(pos + 4)..]);
            if (size < 8 || pos + size > data.Length)
            {
                size = data.Length - pos;   // some archives have an approximate GMIF size
            }

            switch (magic)
            {
                case "BTAF":
                {
                    btaf = data.Slice(pos + 8, size - 8);
                    break;
                }
                case "BTNF":
                {
                    btnf = data.Slice(pos + 8, size - 8);
                    break;
                }
                case "GMIF":
                {
                    gmifData = pos + 8;
                    break;
                }
            }

            pos += size;
        }

        if (btaf.IsEmpty && gmifData < 0)
        {
            throw new InvalidDataException("Archive NARC incomplète (BTAF/GMIF manquant).");
        }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(btaf);
        var files = new List<byte[]>(count);
        for (int i = 0; i < count; i++)
        {
            int start = (int)BinaryPrimitives.ReadUInt32LittleEndian(btaf[(4 + i * 8)..]);
            int end = (int)BinaryPrimitives.ReadUInt32LittleEndian(btaf[(8 + i * 8)..]);
            if (end < start || gmifData + end > data.Length)
            {
                throw new InvalidDataException($"Entrée NARC {i} invalide.");
            }

            files.Add(data.Slice(gmifData + start, end - start).ToArray());
        }

        return new Narc(files, btnf.IsEmpty ? null : btnf.ToArray());
    }

    /// <summary>Serializes the archive to NARC bytes, with each file aligned to 4 bytes.</summary>
    public byte[] ToBytes()
    {
        int btafSize = 12 + Files.Count * 8;
        int btnfSize = 8 + Align4(FileNameTable.Length);
        int gmifPayload = Files.Sum(f => Align4(f.Length));
        int gmifSize = 8 + gmifPayload;
        int total = 16 + btafSize + btnfSize + gmifSize;

        byte[] data = new byte[total];
        Span<byte> s = data.AsSpan();

        "NARC"u8.CopyTo(s);
        BinaryPrimitives.WriteUInt16LittleEndian(s[4..], 0xFFFE);
        BinaryPrimitives.WriteUInt16LittleEndian(s[6..], 0x0100);
        BinaryPrimitives.WriteUInt32LittleEndian(s[8..], (uint)total);
        BinaryPrimitives.WriteUInt16LittleEndian(s[12..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(s[14..], 3);

        int p = 16;
        "BTAF"u8.CopyTo(s[p..]);
        BinaryPrimitives.WriteUInt32LittleEndian(s[(p + 4)..], (uint)btafSize);
        BinaryPrimitives.WriteUInt16LittleEndian(s[(p + 8)..], (ushort)Files.Count);
        int offset = 0;
        for (int i = 0; i < Files.Count; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(s[(p + 12 + i * 8)..], (uint)offset);
            BinaryPrimitives.WriteUInt32LittleEndian(s[(p + 16 + i * 8)..], (uint)(offset + Files[i].Length));
            offset += Align4(Files[i].Length);
        }

        p += btafSize;

        "BTNF"u8.CopyTo(s[p..]);
        BinaryPrimitives.WriteUInt32LittleEndian(s[(p + 4)..], (uint)btnfSize);
        FileNameTable.CopyTo(s[(p + 8)..]);
        s.Slice(p + 8 + FileNameTable.Length, btnfSize - 8 - FileNameTable.Length).Fill(0xFF);
        p += btnfSize;

        "GMIF"u8.CopyTo(s[p..]);
        BinaryPrimitives.WriteUInt32LittleEndian(s[(p + 4)..], (uint)gmifSize);
        p += 8;
        foreach (byte[] f in Files)
        {
            f.CopyTo(s[p..]);
            s.Slice(p + f.Length, Align4(f.Length) - f.Length).Fill(0xFF);
            p += Align4(f.Length);
        }

        return data;
    }

    private static int Align4(int v)
    {
        return (v + 3) & ~3;
    }
}
