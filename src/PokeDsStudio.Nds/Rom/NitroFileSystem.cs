using System.Buffers.Binary;
using System.Text;

namespace PokeDsStudio.Nds.Rom;

/// <summary>A directory of the ROM file tree.</summary>
public sealed class NitroDirectory
{
    /// <summary>Directory name, empty for the root.</summary>
    public string Name { get; }

    /// <summary>Parent directory, or null for the root.</summary>
    public NitroDirectory? Parent { get; }

    /// <summary>Subdirectories of the directory.</summary>
    public List<NitroDirectory> Directories { get; } = [];

    /// <summary>Files of the directory.</summary>
    public List<NitroFile> Files { get; } = [];

    /// <summary>Creates a directory with a name and a parent, which is null for the root.</summary>
    public NitroDirectory(string name, NitroDirectory? parent)
    {
        Name = name;
        Parent = parent;
    }

    /// <summary>Path of the directory from the root, with forward slashes; the root path is empty.</summary>
    public string Path
    {
        get
        {
            return Parent is null ? "" : Parent.Parent is null ? Name : $"{Parent.Path}/{Name}";
        }
    }

    /// <summary>Creates a subdirectory, adds it to this directory and returns it.</summary>
    public NitroDirectory AddDirectory(string name)
    {
        var dir = new NitroDirectory(name, this);
        Directories.Add(dir);
        return dir;
    }

    /// <summary>Creates a file with the given identifier, adds it to this directory and returns it.</summary>
    public NitroFile AddFile(string name, int id)
    {
        var file = new NitroFile(name, id, this);
        Files.Add(file);
        return file;
    }

    /// <inheritdoc />
    public override string ToString()
    {
        return Path;
    }
}

/// <summary>A file of the ROM tree: its name, file identifier and parent directory.</summary>
public sealed record NitroFile(string Name, int Id, NitroDirectory Parent)
{
    /// <summary>Full path of the file from the root, with forward slashes.</summary>
    public string Path
    {
        get
        {
            return Parent.Parent is null ? Name : $"{Parent.Path}/{Name}";
        }
    }
}

/// <summary>
/// File name table (FNT): the ROM's NitroFS tree, or the BTNF section of a NARC.
/// </summary>
public sealed class NitroFileSystem
{
    private const ushort RootDirId = 0xF000;

    private readonly Dictionary<string, int> _pathToId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, string> _idToPath = [];

    /// <summary>Root directory of the tree.</summary>
    public NitroDirectory Root { get; }

    /// <summary>Creates a file system from a directory tree and builds its path index.</summary>
    public NitroFileSystem(NitroDirectory root)
    {
        Root = root;
        Reindex();
    }

    /// <summary>Every file of the tree, directory by directory.</summary>
    public IEnumerable<NitroFile> AllFiles
    {
        get
        {
            return Enumerate(Root);
        }
    }

    /// <summary>Smallest named file ID (overlays have lower IDs).</summary>
    public int FirstNamedFileId
    {
        get
        {
            return _idToPath.Count == 0 ? 0 : _idToPath.Keys.Min();
        }
    }

    /// <summary>Returns the identifier of the file at the path, or null if it does not exist.</summary>
    public int? FindFile(string path)
    {
        path = path.Replace('\\', '/').Trim('/');
        return _pathToId.TryGetValue(path, out int id) ? id : null;
    }

    /// <summary>Returns the path of the file with the given identifier, or null if unknown.</summary>
    public string? GetPath(int id)
    {
        return _idToPath.GetValueOrDefault(id);
    }

    /// <summary>
    /// Returns the directory at the path, or null if it does not exist; an empty path gives the root.
    /// </summary>
    public NitroDirectory? FindDirectory(string path)
    {
        path = path.Replace('\\', '/').Trim('/');
        if (path.Length == 0)
        {
            return Root;
        }

        NitroDirectory? dir = Root;
        foreach (string part in path.Split('/'))
        {
            dir = dir.Directories.FirstOrDefault(d => d.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
            if (dir is null)
            {
                return null;
            }
        }

        return dir;
    }

    /// <summary>Rebuilds the path and identifier indexes after the tree has changed.</summary>
    public void Reindex()
    {
        _pathToId.Clear();
        _idToPath.Clear();
        foreach (NitroFile file in AllFiles)
        {
            _pathToId[file.Path] = file.Id;
            _idToPath[file.Id] = file.Path;
        }
    }

    private static IEnumerable<NitroFile> Enumerate(NitroDirectory dir)
    {
        foreach (NitroFile f in dir.Files)
        {
            yield return f;
        }

        foreach (NitroDirectory d in dir.Directories)
        {
            foreach (NitroFile f in Enumerate(d))
            {
                yield return f;
            }
        }
    }

    /// <summary>Parses a file name table into a directory tree.</summary>
    public static NitroFileSystem Parse(ReadOnlySpan<byte> fnt)
    {
        var root = new NitroDirectory("", null);
        if (fnt.Length >= 8)
        {
            int dirCount = BinaryPrimitives.ReadUInt16LittleEndian(fnt[6..]);
            if (dirCount == 0 || dirCount * 8 > fnt.Length)
            {
                throw new InvalidDataException("Table FNT invalide.");
            }

            ParseDirectory(fnt, root, 0, dirCount, depth: 0);
        }

        return new NitroFileSystem(root);
    }

    private static void ParseDirectory(ReadOnlySpan<byte> fnt, NitroDirectory dir, int index, int dirCount, int depth)
    {
        if (depth > 64)
        {
            throw new InvalidDataException("Arborescence FNT trop profonde (boucle ?).");
        }

        int entry = index * 8;
        int pos = (int)BinaryPrimitives.ReadUInt32LittleEndian(fnt[entry..]);
        int fileId = BinaryPrimitives.ReadUInt16LittleEndian(fnt[(entry + 4)..]);

        while (pos < fnt.Length)
        {
            byte typeLen = fnt[pos++];
            if (typeLen == 0)
            {
                break;
            }

            int nameLen = typeLen & 0x7F;
            string name = Encoding.Latin1.GetString(fnt.Slice(pos, nameLen));
            pos += nameLen;

            if ((typeLen & 0x80) == 0)
            {
                dir.AddFile(name, fileId++);
            }
            else
            {
                int subId = BinaryPrimitives.ReadUInt16LittleEndian(fnt[pos..]) & 0x0FFF;
                pos += 2;
                if (subId >= dirCount)
                {
                    throw new InvalidDataException("Identifiant de dossier FNT invalide.");
                }

                ParseDirectory(fnt, dir.AddDirectory(name), subId, dirCount, depth + 1);
            }
        }
    }

    /// <summary>
    /// Serializes the FNT. The files of each directory must have consecutive IDs.
    /// </summary>
    public byte[] Build()
    {
        var dirs = new List<NitroDirectory>();
        void Collect(NitroDirectory d)
        {
            dirs.Add(d);
            foreach (NitroDirectory sub in d.Directories)
            {
                Collect(sub);
            }
        }

        Collect(Root);
        var dirIds = dirs.Select((d, i) => (d, i)).ToDictionary(x => x.d, x => x.i);

        // ID of the "first file" of each directory (even if empty, the global order is followed).
        int[] firstIds = new int[dirs.Count];
        int next = FirstNamedFileId;
        for (int i = 0; i < dirs.Count; i++)
        {
            List<NitroFile> files = dirs[i].Files;
            if (files.Count > 0)
            {
                for (int f = 1; f < files.Count; f++)
                {
                    if (files[f].Id != files[0].Id + f)
                    {
                        throw new InvalidOperationException($"Les fichiers de « {dirs[i].Path} » n'ont pas des identifiants consécutifs.");
                    }
                }

                next = files[0].Id;
            }

            firstIds[i] = next;
            next += files.Count;
        }

        byte[] main = new byte[dirs.Count * 8];
        var sub = new MemoryStream();
        for (int i = 0; i < dirs.Count; i++)
        {
            NitroDirectory d = dirs[i];
            BinaryPrimitives.WriteUInt32LittleEndian(main.AsSpan(i * 8), (uint)(main.Length + sub.Length));
            BinaryPrimitives.WriteUInt16LittleEndian(main.AsSpan(i * 8 + 4), (ushort)firstIds[i]);
            ushort parent = i == 0 ? (ushort)dirs.Count : (ushort)(RootDirId | dirIds[d.Parent!]);
            BinaryPrimitives.WriteUInt16LittleEndian(main.AsSpan(i * 8 + 6), parent);

            foreach (NitroFile f in d.Files)
            {
                WriteName(sub, f.Name, 0);
            }

            foreach (NitroDirectory s in d.Directories)
            {
                WriteName(sub, s.Name, 0x80);
                ushort id = (ushort)(RootDirId | dirIds[s]);
                sub.WriteByte((byte)id);
                sub.WriteByte((byte)(id >> 8));
            }

            sub.WriteByte(0);
        }

        byte[] result = new byte[main.Length + sub.Length];
        main.CopyTo(result, 0);
        sub.ToArray().CopyTo(result, main.Length);
        return result;
    }

    private static void WriteName(Stream s, string name, int flag)
    {
        byte[] bytes = Encoding.Latin1.GetBytes(name);
        if (bytes.Length is 0 or > 127)
        {
            throw new InvalidOperationException($"Nom de fichier invalide : « {name} ».");
        }

        s.WriteByte((byte)(bytes.Length | flag));
        s.Write(bytes);
    }
}
