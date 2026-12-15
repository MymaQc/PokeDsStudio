using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Row of the table under the chart (same values as the chart).</summary>
public sealed record CurveRow(string Step, string Count, string Average, string Boss);

/// <summary>Difficulty curve: chart of levels over the course of the adventure and progressive adjustment.</summary>
public partial class TrainerEditorViewModel
{
    private TrainerRoles? _roles;

    /// <summary>Levels from before the last adjustment, to undo it.</summary>
    private Dictionary<TrainerPokemon, int>? _levelsBefore;

    [ObservableProperty] private bool _showCurve;
    [ObservableProperty] private int _curveStartPercent = 100;
    [ObservableProperty] private int _curveEndPercent = 100;
    [ObservableProperty] private IReadOnlyList<CurveSegment>? _curve;
    [ObservableProperty] private IReadOnlyList<CurveSegment>? _curvePreview;
    [ObservableProperty] private IReadOnlyList<CurveRow> _curveRows = [];
    [ObservableProperty] private string _curveMessage = "";

    private bool HasAdjustment
    {
        get
        {
            return CurveStartPercent != 100 || CurveEndPercent != 100;
        }
    }

    /// <summary>Choosing a trainer goes back to their record.</summary>
    partial void OnSelectedChanged(TrainerEntryViewModel? value)
    {
        if (value is not null)
        {
            ShowCurve = false;
        }

        RefreshSprites();
    }

    partial void OnShowCurveChanged(bool value)
    {
        if (value)
        {
            RefreshCurve();
        }
    }

    partial void OnCurveStartPercentChanged(int value)
    {
        RefreshCurve();
    }

    partial void OnCurveEndPercentChanged(int value)
    {
        RefreshCurve();
    }

    private List<Trainer> AllTrainers
    {
        get
        {
            return _all.Select(e => e.Data).ToList();
        }
    }

    private void RefreshCurve()
    {
        if (!ShowCurve)
        {
            return;
        }

        _roles ??= TrainerRoles.Analyse(_project);
        List<Trainer> trainers = AllTrainers;
        IReadOnlyList<CurveSegment> now = DifficultyCurve.Compute(_project, trainers, roles: _roles);
        IReadOnlyList<CurveSegment>? after = HasAdjustment ? DifficultyCurve.Compute(_project, trainers, CurveStartPercent, CurveEndPercent, _roles) : null;
        Curve = now;
        CurvePreview = after;
        CurveRows = now.Select((s, i) => new CurveRow(s.Label(now.Count), s.TrainerCount.ToString(),
            Level(s.AverageLevel, after?[i].AverageLevel, "0.#"), Level(s.BossLevel, after?[i].BossLevel, "0"))).ToList();
        ApplyCurveCommand.NotifyCanExecuteChanged();

        static string Level(double now, double? after, string format)
        {
            return now <= 0 ? "—" : after is { } a && Math.Abs(a - now) > 0.04 ? $"{now.ToString(format)} → {a.ToString(format)}" : now.ToString(format);
        }
    }

    private bool CanApplyCurve
    {
        get
        {
            return HasAdjustment;
        }
    }

    [RelayCommand(CanExecute = nameof(CanApplyCurve))]
    private void ApplyCurve()
    {
        List<Trainer> trainers = AllTrainers;
        var before = trainers.SelectMany(t => t.Team).ToDictionary(m => m, m => m.Level);
        int changed = DifficultyCurve.Apply(_project, trainers, CurveStartPercent, CurveEndPercent, _roles);
        _levelsBefore = before;
        NotifyLevels(before);
        CurveMessage = $"Niveaux × {CurveStartPercent} % au début → {CurveEndPercent} % à la Ligue : {changed} dresseurs modifiés.";
        ResetPercents();
        UndoCurveCommand.NotifyCanExecuteChanged();
    }

    private bool CanUndoCurve
    {
        get
        {
            return _levelsBefore is not null;
        }
    }

    [RelayCommand(CanExecute = nameof(CanUndoCurve))]
    private void UndoCurve()
    {
        var now = _levelsBefore!.Keys.ToDictionary(m => m, m => m.Level);
        foreach ((TrainerPokemon mon, int level) in _levelsBefore)
        {
            mon.Level = level;
        }

        _levelsBefore = null;
        NotifyLevels(now);
        CurveMessage = "Ajustement annulé : niveaux précédents rétablis.";
        RefreshCurve();
        UndoCurveCommand.NotifyCanExecuteChanged();
    }

    private void ResetPercents()
    {
        CurveStartPercent = 100;
        CurveEndPercent = 100;
        RefreshCurve();
    }

    /// <summary>Flags the trainers with a level that differs from <paramref name="previous"/>.</summary>
    private void NotifyLevels(Dictionary<TrainerPokemon, int> previous)
    {
        _isBulkEditing = true;
        foreach (TrainerEntryViewModel e in _all.Where(e => e.Data.Team.Any(m => previous.TryGetValue(m, out int l) && l != m.Level)))
        {
            e.LevelsChanged();
        }

        _isBulkEditing = false;
        RefreshAlerts();
    }
}

public partial class TrainerEntryViewModel
{
    /// <summary>Levels modified outside the record (difficulty curve).</summary>
    internal void LevelsChanged()
    {
        Changed();
        foreach (TrainerPokemonViewModel p in _team ?? [])
        {
            p.RefreshLevel();
        }
    }
}

public partial class TrainerPokemonViewModel
{
    internal void RefreshLevel()
    {
        OnPropertyChanged(nameof(Level));
    }
}
