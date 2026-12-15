using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.App.ViewModels;

/// <summary>A folder or a file of the ROM file system (NitroFS).</summary>
public sealed class FileNodeViewModel
{
    public required string Name { get; init; }
    public required string Path { get; init; }

    /// <summary>File identifier, or -1 for a folder.</summary>
    public int Id { get; init; } = -1;
    public long Size { get; init; }

    public bool IsDirectory
    {
        get
        {
            return Id < 0;
        }
    }

    public ObservableCollection<FileNodeViewModel> Children { get; } = [];

    public string Label
    {
        get
        {
            return IsDirectory ? $"📁 {Name}" : $"{Name}   ({FormatSize(Size)})";
        }
    }

    public string PathLabel
    {
        get
        {
            return $"{Path}   ({FormatSize(Size)})";
        }
    }

    public static string FormatSize(long size)
    {
        return size switch
        {
            < 1024 => $"{size} o",
            < 1024 * 1024 => $"{size / 1024.0:0.#} Ko",
            _ => $"{size / (1024.0 * 1024):0.##} Mo",
        };
    }
}

/// <summary>A file of a NARC archive.</summary>
public sealed record NarcMemberViewModel(int Index, int Size, string Kind)
{
    public string Label
    {
        get
        {
            return $"{Index,4}   {FileNodeViewModel.FormatSize(Size),9}   {Kind}";
        }
    }
}

/// <summary>
/// "Fichiers" tab (advanced users): NitroFS tree, recognized format, hex or image preview,
/// contents of NARC archives, extraction and replacement of a file (with undo).
/// </summary>
public partial class FileExplorerViewModel : ObservableObject
{
    private readonly RomProject _project;
    private Narc? _narc;
    private uint[]? _narcPalette;

    public ObservableCollection<FileNodeViewModel> Roots { get; } = [];
    public ObservableCollection<NarcMemberViewModel> Members { get; } = [];

    [ObservableProperty] private FileNodeViewModel? _selectedNode;
    [ObservableProperty] private NarcMemberViewModel? _selectedMember;
    [ObservableProperty] private string _title = "Choisissez un fichier dans l'arbre.";
    [ObservableProperty] private string _description = "";
    [ObservableProperty] private string _hex = "";
    [ObservableProperty] private Bitmap? _preview;
    [ObservableProperty] private string _filter = "";

    public bool HasFile
    {
        get
        {
            return SelectedNode is { IsDirectory: false };
        }
    }

    public bool IsNarc
    {
        get
        {
            return _narc is not null;
        }
    }

    public bool HasMember
    {
        get
        {
            return SelectedMember is not null;
        }
    }

    public string Summary { get; }

    /// <summary>Replaces a ROM file (identifier, contents, history label), provided by the main window.</summary>
    public Func<int, byte[], string, Task>? ReplaceFile { get; set; }

    public FileExplorerViewModel(RomProject project)
    {
        _project = project;
        NitroFileSystem fs = project.Rom.FileSystem;
        int count = 0;
        Roots.Add(BuildNode(fs.Root, ref count));
        Summary = $"{count} fichiers dans le système de fichiers de la ROM (hors ARM9 et overlays).";
    }

    private FileNodeViewModel BuildNode(NitroDirectory dir, ref int count)
    {
        var node = new FileNodeViewModel { Name = dir.Parent is null ? "(racine)" : dir.Name, Path = dir.Path };
        foreach (NitroDirectory sub in dir.Directories.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
        {
            node.Children.Add(BuildNode(sub, ref count));
        }

        foreach (NitroFile f in dir.Files.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            node.Children.Add(new FileNodeViewModel { Name = f.Name, Path = f.Path, Id = f.Id, Size = _project.Rom.GetFile(f.Id).Length });
            count++;
        }

        return node;
    }

    /// <summary>Files whose path contains the searched text (flat list), for the search.</summary>
    public IEnumerable<FileNodeViewModel> Search(string text)
    {
        IEnumerable<FileNodeViewModel> All(FileNodeViewModel n)
        {
            return n.Children.SelectMany(c => c.IsDirectory ? All(c) : [c]);
        }

        return Roots.SelectMany(All).Where(n => n.Path.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public ObservableCollection<FileNodeViewModel> SearchResults { get; } = [];

    public bool IsSearching
    {
        get
        {
            return !string.IsNullOrWhiteSpace(Filter);
        }
    }

    partial void OnFilterChanged(string value)
    {
        SearchResults.Clear();
        if (!string.IsNullOrWhiteSpace(value))
        {
            foreach (FileNodeViewModel n in Search(value).Take(500))
            {
                SearchResults.Add(n);
            }
        }

        OnPropertyChanged(nameof(IsSearching));
    }

    partial void OnSelectedNodeChanged(FileNodeViewModel? value)
    {
        Members.Clear();
        _narc = null;
        _narcPalette = null;
        SelectedMember = null;
        Preview = null;
        if (value is null || value.IsDirectory)
        {
            Title = value?.Path ?? "";
            Description = value is null ? "" : $"Dossier ({value.Children.Count} éléments)";
            Hex = "";
        }
        else
        {
            byte[] data = _project.Rom.GetFile(value.Id);
            Title = $"{value.Path}   (fichier n°{value.Id})";
            Description = $"{FileInspector.Describe(data)} — {data.Length:N0} octets";
            Hex = FileInspector.HexDump(data);
            if (Narc.IsNarc(data))
            {
                try
                {
                    _narc = Narc.Parse(data);
                    _narcPalette = FileInspector.FirstPalette(_narc.Files);
                    for (int i = 0; i < _narc.Count; i++)
                    {
                        Members.Add(new NarcMemberViewModel(i, _narc[i].Length, FileInspector.Describe(_narc[i])));
                    }
                }
                catch (Exception)
                {
                    _narc = null;
                }
            }
            else
            {
                Preview = Imaging.ToBitmap(FileInspector.RenderImage(data, null));
            }
        }

        OnPropertyChanged(nameof(HasFile));
        OnPropertyChanged(nameof(IsNarc));
    }

    partial void OnSelectedMemberChanged(NarcMemberViewModel? value)
    {
        OnPropertyChanged(nameof(HasMember));
        if (value is null || _narc is null)
        {
            return;
        }

        byte[] data = _narc[value.Index];
        Description = $"Fichier {value.Index} de l'archive : {value.Kind} — {data.Length:N0} octets";
        Hex = FileInspector.HexDump(data);
        Preview = Imaging.ToBitmap(FileInspector.RenderImage(data, _narcPalette));
    }

    /// <summary>Contents to extract: the selected file of the archive, otherwise the whole file.</summary>
    public (byte[] Data, string SuggestedName)? CurrentData()
    {
        if (SelectedNode is not { IsDirectory: false } node)
        {
            return null;
        }

        if (SelectedMember is { } m && _narc is not null)
        {
            return (_narc[m.Index], $"{Path.GetFileNameWithoutExtension(node.Name)}_{m.Index:D4}.bin");
        }

        return (_project.Rom.GetFile(node.Id), node.Name);
    }

    /// <summary>Replaces the selected file (or the selected file of the archive) with
    /// <paramref name="data"/>.</summary>
    public async Task ReplaceCurrentAsync(byte[] data)
    {
        if (SelectedNode is not { IsDirectory: false } node || ReplaceFile is null)
        {
            return;
        }

        if (SelectedMember is { } m && _narc is not null)
        {
            var copy = new Narc([.. _narc.Files], _narc.FileNameTable);
            copy[m.Index] = data;
            await ReplaceFile(node.Id, copy.ToBytes(), $"Remplacement de {node.Path} [{m.Index}]");
        }
        else
        {
            await ReplaceFile(node.Id, data, $"Remplacement de {node.Path}");
        }
    }
}
