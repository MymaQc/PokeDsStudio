using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Trainers;
using PokeDsStudio.Core.Tweaks;

namespace PokeDsStudio.App.ViewModels;

/// <summary>"Out of progression" alert: trainers too strong or too weak for their point in the adventure.</summary>
public partial class TrainerEditorViewModel
{
    private int[]? _moments;
    private Task? _momentsTask;

    /// <summary>True while many trainers are being modified: a single check at the end.</summary>
    private bool _isBulkEditing;
    private IReadOnlyDictionary<int, ProgressionAlert> _alerts = new Dictionary<int, ProgressionAlert>();

    [ObservableProperty] private bool _isAlertFilterOn;

    public int AlertCount
    {
        get
        {
            return _alerts.Count;
        }
    }

    public bool HasAlerts
    {
        get
        {
            return _alerts.Count > 0 || IsAlertFilterOn;
        }
    }

    public string AlertLabel
    {
        get
        {
            return $"Hors progression ({_alerts.Count})";
        }
    }

    partial void OnIsAlertFilterOnChanged(bool value)
    {
        OnFilterChanged(Filter);
    }

    internal ProgressionAlert? AlertOf(int trainer)
    {
        return _alerts.GetValueOrDefault(trainer);
    }

    internal int SegmentCount { get; private set; } = 9;

    /// <summary>
    /// Reads each trainer's point in the adventure and the places of the battles once from the original ROM, without blocking the UI or keeping
    /// the ROM in memory. Called when the tab is opened.
    /// </summary>
    public Task LoadProgressionAsync()
    {
        return _momentsTask ??= ReadMomentsAsync();
    }

    private async Task ReadMomentsAsync()
    {
        try
        {
            string source = _project.SourcePath;
            (_moments, TrainerTeams teams) = await Task.Run(() =>
            {
                var original = RomProject.Open(source);
                return (ProgressionCheck.MomentsOf(original), new TrainerTeams(original));
            });
            SegmentCount = LevelCaps.CapCount(_project);
            RefreshAlerts();
            SetTeams(teams);
        }
        catch (Exception)
        {
            // Original ROM moved or unreadable: no alert.
        }
    }

    internal void RefreshAlerts()
    {
        if (_moments is null || _isBulkEditing)
        {
            return;
        }

        IReadOnlyDictionary<int, ProgressionAlert> before = _alerts;
        _alerts = ProgressionCheck.Find(_project, AllTrainers, _moments);
        foreach (TrainerEntryViewModel e in _all)
        {
            if (before.GetValueOrDefault(e.Index) != _alerts.GetValueOrDefault(e.Index))
            {
                e.AlertChanged();
            }
        }

        OnPropertyChanged(nameof(AlertCount));
        OnPropertyChanged(nameof(HasAlerts));
        OnPropertyChanged(nameof(AlertLabel));
    }
}

public partial class TrainerEntryViewModel
{
    public bool HasAlert
    {
        get
        {
            return Owner.AlertOf(Index) is not null;
        }
    }

    public string AlertText
    {
        get
        {
            return Owner.AlertOf(Index)?.Text(Owner.SegmentCount) ?? "";
        }
    }

    internal void AlertChanged()
    {
        OnPropertyChanged(nameof(HasAlert));
        OnPropertyChanged(nameof(AlertText));
    }
}
