using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Core.Projects;

/// <summary>Description of a project file (manifest.json).</summary>
public sealed record ProjectManifest
{
    /// <summary>Format version of the project file.</summary>
    public int Format { get; init; } = ProjectFile.CurrentFormat;

    /// <summary>Name of the application that created the project.</summary>
    public string Application { get; init; } = "PokeDsStudio";

    /// <summary>Game code of the source ROM.</summary>
    public string GameCode { get; init; } = "";

    /// <summary>Display name of the source game.</summary>
    public string GameName { get; init; } = "";

    /// <summary>Path of the source ROM at save time (indicative: it may have been moved).</summary>
    public string SourcePath { get; init; } = "";

    /// <summary>File name of the source ROM.</summary>
    public string SourceFileName { get; init; } = "";

    /// <summary>Size in bytes of the source ROM.</summary>
    public long SourceSize { get; init; }

    /// <summary>SHA-1 of the source ROM: guarantees that the changes are reapplied to the right ROM.</summary>
    public string SourceSha1 { get; init; } = "";

    /// <summary>Date and time the project was created.</summary>
    public DateTime Created { get; init; } = DateTime.Now;

    /// <summary>Date and time the project was last modified.</summary>
    public DateTime Modified { get; init; } = DateTime.Now;

    /// <summary>Free notes written by the user.</summary>
    public string Notes { get; init; } = "";

    /// <summary>Last randomizer settings (RandomizerSettings JSON), optional.</summary>
    public string? RandomizerSettings { get; init; }

    /// <summary>Number of files modified compared to the source (indicative).</summary>
    public int ModifiedFileCount { get; init; }
}

/// <summary>The source ROM of a project cannot be found: ask the user where it is.</summary>
public sealed class SourceRomNotFoundException(ProjectManifest manifest)
    : Exception($"ROM source introuvable : {manifest.SourceFileName} ({manifest.GameName}). Indiquez où elle se trouve.")
{
    /// <summary>Manifest of the project whose source ROM was not found.</summary>
    public ProjectManifest Manifest { get; } = manifest;
}

/// <summary>The given ROM is not the project's original one (different SHA-1).</summary>
public sealed class SourceRomMismatchException(ProjectManifest manifest, string path)
    : Exception($"« {Path.GetFileName(path)} » n'est pas la ROM d'origine de ce projet ({manifest.SourceFileName}, {manifest.GameName}).")
{
    /// <summary>Manifest of the project that the given ROM does not match.</summary>
    public ProjectManifest Manifest { get; } = manifest;
}

/// <summary>
/// PokeDsStudio project file (.pdsproj): a zip archive containing <c>manifest.json</c> and only the
/// data that differs from the source ROM (modified files, ARM9, overlays…).
/// <para>
/// The project does not contain the ROM: it is opened by reapplying this data to the user's source ROM,
/// identified by its SHA-1. It therefore stays light and lets the user resume their work.
/// </para>
/// </summary>
public static class ProjectFile
{
    /// <summary>Current version number of the project file format.</summary>
    public const int CurrentFormat = 1;

    /// <summary>File extension of project files, including the dot.</summary>
    public const string Extension = ".pdsproj";

    private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true };

    /// <summary>Saves the current state of <paramref name="project"/>. Returns the manifest that was written.</summary>
    public static ProjectManifest Save(string path, RomProject project, ProjectManifest? previous = null,
        string? notes = null, string? randomizerSettings = null)
    {
        project.Flush();
        using (var source = new SourceRomReader(project.SourcePath))
        {
            var state = RomState.Capture(project.Rom, null, source.Read);

            ProjectManifest manifest = (previous ?? new ProjectManifest { Created = DateTime.Now }) with
            {
                Format = CurrentFormat,
                GameCode = project.Game.GameCode,
                GameName = project.Game.DisplayName,
                SourcePath = Path.GetFullPath(project.SourcePath),
                SourceFileName = Path.GetFileName(project.SourcePath),
                SourceSize = new FileInfo(project.SourcePath).Length,
                SourceSha1 = Sha1Of(project.SourcePath),
                Modified = DateTime.Now,
                Notes = notes ?? previous?.Notes ?? "",
                RandomizerSettings = randomizerSettings ?? previous?.RandomizerSettings,
                ModifiedFileCount = state.Files.Count,
            };

            string tmp = path + ".tmp";
            using (ZipArchive zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                Write(zip, "manifest.json", JsonSerializer.SerializeToUtf8Bytes(manifest, s_json));
                Write(zip, "state/header.bin", state.Header);
                Write(zip, "state/arm9.bin", state.Arm9);
                Write(zip, "state/arm7.bin", state.Arm7);
                Write(zip, "state/banner.bin", state.Banner);
                Write(zip, "state/overlays9.bin", state.Arm9OverlayTable);
                Write(zip, "state/overlays7.bin", state.Arm7OverlayTable);
                Write(zip, "state/filecount.txt", System.Text.Encoding.ASCII.GetBytes(state.FileCount.ToString()));
                foreach ((int id, byte[] data) in state.Files)
                {
                    Write(zip, $"state/files/{id}.bin", data);
                }
            }

            File.Move(tmp, path, overwrite: true);
            return manifest;
        }
    }

    /// <summary>Reads and returns only the manifest of the project file at the given path.</summary>
    public static ProjectManifest ReadManifest(string path)
    {
        using (ZipArchive zip = ZipFile.OpenRead(path))
        {
            return ReadManifest(zip);
        }
    }

    /// <summary>
    /// Opens a project. The source ROM is looked up at <paramref name="sourceOverride"/>, otherwise at its
    /// saved path, otherwise next to the project (same file name).
    /// </summary>
    /// <exception cref="SourceRomNotFoundException">Source ROM not found.</exception>
    /// <exception cref="SourceRomMismatchException">The ROM found is not the right one.</exception>
    public static (RomProject Project, ProjectManifest Manifest) Open(string path, string? sourceOverride = null)
    {
        using (ZipArchive zip = ZipFile.OpenRead(path))
        {
            ProjectManifest manifest = ReadManifest(zip);
            if (manifest.Format > CurrentFormat)
            {
                throw new NotSupportedException("Ce projet vient d'une version plus récente de PokeDsStudio.");
            }

            string? source = sourceOverride;
            if (source is null)
            {
                string nextToProject = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? "", manifest.SourceFileName);
                source = new[] { manifest.SourcePath, nextToProject }.FirstOrDefault(p => p.Length > 0 && File.Exists(p));
            }

            if (source is null || !File.Exists(source))
            {
                throw new SourceRomNotFoundException(manifest);
            }

            if (manifest.SourceSha1.Length > 0 && !string.Equals(Sha1Of(source), manifest.SourceSha1, StringComparison.OrdinalIgnoreCase))
            {
                throw new SourceRomMismatchException(manifest, source);
            }

            var files = new Dictionary<int, byte[]>();
            foreach (ZipArchiveEntry entry in zip.Entries.Where(e => e.FullName.StartsWith("state/files/", StringComparison.Ordinal)))
            {
                string name = Path.GetFileNameWithoutExtension(entry.Name);
                if (int.TryParse(name, out int id))
                {
                    files[id] = ReadAll(entry);
                }
            }

            var state = new RomState
            {
                Header = Read(zip, "state/header.bin"),
                Arm9 = Read(zip, "state/arm9.bin"),
                Arm7 = Read(zip, "state/arm7.bin"),
                Banner = Read(zip, "state/banner.bin"),
                Arm9OverlayTable = Read(zip, "state/overlays9.bin"),
                Arm7OverlayTable = Read(zip, "state/overlays7.bin"),
                FileCount = int.Parse(System.Text.Encoding.ASCII.GetString(Read(zip, "state/filecount.txt"))),
                Files = files,
            };

            var rom = NdsRom.Load(source);
            state.ApplyTo(rom);
            return (RomProject.FromRom(source, rom), manifest);
        }
    }

    private static readonly Dictionary<(string Path, long Size, DateTime Time), string> s_shaCache = [];

    /// <summary>SHA-1 of a file (cached by path, size and modification date).</summary>
    public static string Sha1Of(string path)
    {
        var info = new FileInfo(path);
        (string, long Length, DateTime LastWriteTimeUtc) key = (Path.GetFullPath(path), info.Length, info.LastWriteTimeUtc);
        lock (s_shaCache)
        {
            if (s_shaCache.TryGetValue(key, out string? known))
            {
                return known;
            }
        }

        using (FileStream stream = File.OpenRead(path))
        {
            string sha = Convert.ToHexString(SHA1.HashData(stream));
            lock (s_shaCache)
            {
                s_shaCache[key] = sha;
            }

            return sha;
        }
    }

    private static ProjectManifest ReadManifest(ZipArchive zip)
    {
        ZipArchiveEntry entry = zip.GetEntry("manifest.json") ?? throw new InvalidDataException("Ce fichier n'est pas un projet PokeDsStudio.");
        return JsonSerializer.Deserialize<ProjectManifest>(ReadAll(entry))
            ?? throw new InvalidDataException("Manifeste de projet illisible.");
    }

    private static void Write(ZipArchive zip, string name, byte[] data)
    {
        using (Stream s = zip.CreateEntry(name, CompressionLevel.Optimal).Open())
        {
            s.Write(data);
        }
    }

    private static byte[] Read(ZipArchive zip, string name)
    {
        return ReadAll(zip.GetEntry(name) ?? throw new InvalidDataException($"Projet incomplet : {name} manquant."));
    }

    private static byte[] ReadAll(ZipArchiveEntry entry)
    {
        using (Stream s = entry.Open())
        {
            using (var ms = new MemoryStream((int)entry.Length))
            {
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }
    }
}
