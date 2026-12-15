using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Graphics;
using PokeDsStudio.Core.Projects;

namespace PokeDsStudio.App.ViewModels;

/// <summary>"Comparaison" tab: what differs between the original ROM and the project, by category.</summary>
public partial class ComparisonViewModel : ObservableObject
{
    private readonly RomProject _project;
    private readonly PokemonIcons _icons;
    private readonly Dictionary<int, Bitmap?> _iconCache = [];
    private List<DiffGroup> _groups = [];

    public ObservableCollection<DiffGroupViewModel> Groups { get; } = [];
    [ObservableProperty] private DiffGroupViewModel? _selectedGroup;
    [ObservableProperty] private string _summary = "Cliquez sur « Comparer » pour lister les différences avec la ROM d'origine.";
    [ObservableProperty] private bool _isBusy;

    public ComparisonViewModel(RomProject project)
    {
        _project = project;
        _icons = new PokemonIcons(project);
    }

    internal Bitmap? Icon(int species)
    {
        if (species <= 0 || !_icons.IsSupported)
        {
            return null;
        }

        if (!_iconCache.TryGetValue(species, out Bitmap? bmp))
        {
            try
            {
                bmp = Imaging.ToBitmap(_icons.GetIcon(species));
            }
            catch (Exception)
            {
                bmp = null;
            }

            _iconCache[species] = bmp;
        }

        return bmp;
    }

    /// <summary>Provided by the window: creates a history point so that the comparison sees the latest edits.</summary>
    public Func<Task>? Prepare { get; set; }

    /// <summary>Recomputes the comparison.</summary>
    public async Task RefreshAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (Prepare is not null)
        {
            await Prepare();
        }

        IsBusy = true;
        Summary = "Comparaison en cours…";
        try
        {
            List<DiffGroup> groups = await Task.Run(() => RomDiff.Compare(RomProject.Open(_project.SourcePath), _project));
            _groups = groups;
            Groups.Clear();
            foreach (DiffGroup g in groups)
            {
                Groups.Add(new DiffGroupViewModel(this, g));
            }

            SelectedGroup = Groups.FirstOrDefault();
            int changes = groups.Sum(g => g.ChangeCount);
            Summary = groups.Count == 0
                ? "Aucune différence : le projet est identique à la ROM d'origine."
                : $"{changes:N0} changement(s) dans {groups.Count} catégorie(s), par rapport à {Path.GetFileName(_project.SourcePath)}.";
        }
        catch (Exception ex)
        {
            Summary = $"Comparaison impossible : {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public string ToMarkdown()
    {
        return RomDiff.ToMarkdown(_groups, $"Comparaison avec {Path.GetFileName(_project.SourcePath)}");
    }

    public bool HasResult
    {
        get
        {
            return _groups.Count > 0;
        }
    }
}

public sealed class DiffGroupViewModel(ComparisonViewModel owner, DiffGroup group)
{
    public string Name
    {
        get
        {
            return group.Name;
        }
    }

    public string Header
    {
        get
        {
            return $"{group.Name} ({group.Entries.Count})";
        }
    }

    public IReadOnlyList<DiffEntryViewModel> Entries { get; } = group.Entries.Select(e => new DiffEntryViewModel(owner, e)).ToList();
}

public sealed class DiffEntryViewModel(ComparisonViewModel owner, DiffEntry entry)
{
    public string Title
    {
        get
        {
            return entry.Title;
        }
    }

    public IReadOnlyList<string> Changes
    {
        get
        {
            return entry.Changes;
        }
    }

    public Bitmap? Icon
    {
        get
        {
            return owner.Icon(entry.Species);
        }
    }

    public bool HasIcon
    {
        get
        {
            return entry.Species > 0;
        }
    }
}
