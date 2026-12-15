using System.Buffers.Binary;
using System.Text;

namespace PokeDsStudio.Nds.Rom;

public sealed class NitroDirectory
{
    public string Name { get; }
    public NitroDirectory? Parent { get; }
    public List<NitroDirectory> Directories { get; } = [];
    public List<NitroFile> Files { get; } = [];

    public NitroDirectory(string name, NitroDirectory? parent)
    {
        Name = name;
        Parent = parent;
    }

    public string Path => Parent is null ? "" : Parent.Parent is null ? Name : $"{Parent.Path}/{Name}";

    public NitroDirectory AddDirectory(string name)
    {
        var dir = new NitroDirectory(name, this);
        Directories.Add(dir);
        return dir;
    }

    public NitroFile AddFile(string name, int id)
    {
        var file = new NitroFile(name, id, this);
        Files.Add(file);
        return file;
    }

    public override string ToString() => Path;
}

public sealed record NitroFile(string Name, int Id, NitroDirectory Parent)
{
    public string Path => Parent.Parent is null ? Name : $"{Parent.Path}/{Name}";
}

/// <summary>
/// File name table (FNT): the ROM's NitroFS tree, or the BTNF section of a NARC.
/// </summary>
public sealed class NitroFileSystem
{
    private const ushort RootDirId = 0xF000;

    private readonly Dictionary<string, int> _pathToId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, string> _idToPath = [];

    public NitroDirectory Root { get; }

    public NitroFileSystem(NitroDirectory root)
    {
        Root = root;
        Reindex();
    }

    public IEnumerable<NitroFile> AllFiles => Enumerate(Root);

    /// <summary>Smallest named file ID (overlays have lower IDs).</summary>
    public int FirstNamedFileId => _idToPath.Count == 0 ? 0 : _idToPath.Keys.Min();

    public int? FindFile(string path)
    {
        path = path.Replace('\\', '/').Trim('/');
        return _pathToId.TryGetValue(path, out int id) ? id : null;
    }

    public string? GetPath(int id) => _idToPath.GetValueOrDefault(id);

    public NitroDirectory? FindDirectory(string path)
    {
        path = path.Replace('\\', '/').Trim('/');
        if (path.Length == 0)
            return Root;
        var dir = Root;
        foreach (var part in path.Split('/'))
        {
            dir = dir.Directories.FirstOrDefault(d => d.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
            if (dir is null)
                return null;
        }
        return dir;
    }

    public void Reindex()
    {
        _pathToId.Clear();
        _idToPath.Clear();
        foreach (var file in AllFiles)
        {
            _pathToId[file.Path] = file.Id;
            _idToPath[file.Id] = file.Path;
        }
    }

    private static IEnumerable<NitroFile> Enumerate(NitroDirectory dir)
    {
        foreach (var f in dir.Files)
            yield return f;
        foreach (var d in dir.Directories)
            foreach (var f in Enumerate(d))
                yield return f;
    }

    public static NitroFileSystem Parse(ReadOnlySpan<byte> fnt)
    {
        var root = new NitroDirectory("", null);
        if (fnt.Length >= 8)
        {
            int dirCount = BinaryPrimitives.ReadUInt16LittleEndian(fnt[6..]);
            if (dirCount == 0 || dirCount * 8 > fnt.Length)
                throw new InvalidDataException("Table FNT invalide.");
            ParseDirectory(fnt, root, 0, dirCount, depth: 0);
        }
        return new NitroFileSystem(root);
    }

    private static void ParseDirectory(ReadOnlySpan<byte> fnt, NitroDirectory dir, int index, int dirCount, int depth)
    {
        if (depth > 64)
            throw new InvalidDataException("Arborescence FNT trop profonde (boucle ?).");

        int entry = index * 8;
        int pos = (int)BinaryPrimitives.ReadUInt32LittleEndian(fnt[entry..]);
        int fileId = BinaryPrimitives.ReadUInt16LittleEndian(fnt[(entry + 4)..]);

        while (pos < fnt.Length)
        {
            byte typeLen = fnt[pos++];
            if (typeLen == 0)
                break;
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
                    throw new InvalidDataException("Identifiant de dossier FNT invalide.");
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
            foreach (var sub in d.Directories)
                Collect(sub);
        }
        Collect(Root);
        var dirIds = dirs.Select((d, i) => (d, i)).ToDictionary(x => x.d, x => x.i);

        // ID of the "first file" of each directory (even if empty, the global order is followed).
        var firstIds = new int[dirs.Count];
        int next = FirstNamedFileId;
        for (int i = 0; i < dirs.Count; i++)
        {
            var files = dirs[i].Files;
            if (files.Count > 0)
            {
                for (int f = 1; f < files.Count; f++)
                    if (files[f].Id != files[0].Id + f)
                        throw new InvalidOperationException($"Les fichiers de « {dirs[i].Path} » n'ont pas des identifiants consécutifs.");
                next = files[0].Id;
            }
            firstIds[i] = next;
            next += files.Count;
        }

        var main = new byte[dirs.Count * 8];
        var sub = new MemoryStream();
        for (int i = 0; i < dirs.Count; i++)
        {
            var d = dirs[i];
            BinaryPrimitives.WriteUInt32LittleEndian(main.AsSpan(i * 8), (uint)(main.Length + sub.Length));
            BinaryPrimitives.WriteUInt16LittleEndian(main.AsSpan(i * 8 + 4), (ushort)firstIds[i]);
            ushort parent = i == 0 ? (ushort)dirs.Count : (ushort)(RootDirId | dirIds[d.Parent!]);
            BinaryPrimitives.WriteUInt16LittleEndian(main.AsSpan(i * 8 + 6), parent);

            foreach (var f in d.Files)
                WriteName(sub, f.Name, 0);
            foreach (var s in d.Directories)
            {
                WriteName(sub, s.Name, 0x80);
                ushort id = (ushort)(RootDirId | dirIds[s]);
                sub.WriteByte((byte)id);
                sub.WriteByte((byte)(id >> 8));
            }
            sub.WriteByte(0);
        }

        var result = new byte[main.Length + sub.Length];
        main.CopyTo(result, 0);
        sub.ToArray().CopyTo(result, main.Length);
        return result;
    }

    private static void WriteName(Stream s, string name, int flag)
    {
        var bytes = Encoding.Latin1.GetBytes(name);
        if (bytes.Length is 0 or > 127)
            throw new InvalidOperationException($"Nom de fichier invalide : « {name} ».");
        s.WriteByte((byte)(bytes.Length | flag));
        s.Write(bytes);
    }
}
