using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Another team of the same character, in the list of the trainer's record.</summary>
public sealed record TrainerTeamChoice(TrainerEntryViewModel Trainer, string Label)
{
    public override string ToString()
    {
        return Label;
    }
}

/// <summary>Place of the battles and rematches.</summary>
public partial class TrainerEditorViewModel
{
    [ObservableProperty] private bool _isRematchFilterOn;

    /// <summary>Null until the original ROM has been read (in the background).</summary>
    internal TrainerTeams? Teams { get; private set; }

    public string RematchLabel
    {
        get
        {
            return $"Revanches ({_all.Count(e => e.IsRematch)})";
        }
    }

    public bool HasRematches
    {
        get
        {
            return _all.Any(e => e.IsRematch);
        }
    }

    partial void OnIsRematchFilterOnChanged(bool value)
    {
        OnFilterChanged(Filter);
    }

    internal TrainerEntryViewModel? EntryOf(int trainer)
    {
        return _all.FirstOrDefault(e => e.Index == trainer);
    }

    /// <summary>Shows a trainer, even if the filters hide it.</summary>
    internal void Show(TrainerEntryViewModel trainer)
    {
        if (!Entries.Contains(trainer))
        {
            IsAlertFilterOn = false;
            IsRematchFilterOn = false;
            Filter = "";
        }

        Selected = trainer;
    }

    private void SetTeams(TrainerTeams teams)
    {
        Teams = teams;
        foreach (TrainerEntryViewModel e in _all)
        {
            e.TeamsChanged();
        }

        OnPropertyChanged(nameof(RematchLabel));
        OnPropertyChanged(nameof(HasRematches));
    }
}

public partial class TrainerEntryViewModel
{
    private IReadOnlyList<TrainerTeamChoice>? _teams;

    public bool IsRematch
    {
        get
        {
            return Owner.Teams?.IsRematch(Index) == true;
        }
    }

    /// <summary>Levels and place, under the name in the list.</summary>
    public string Summary
    {
        get
        {
            string place = Owner.Teams?.PlacesOf(Index) is { Count: > 0 } places ? $" · {places[0]}{(places.Count > 1 ? "…" : "")}" : "";
            return $"{LevelText}{place}";
        }
    }

    private string LevelText
    {
        get
        {
            if (Data.Team.Count == 0)
            {
                return "sans équipe";
            }

            int low = Data.Team.Min(m => m.Level);
            int high = Data.Team.Max(m => m.Level);
            return low == high ? $"niv. {low}" : $"niv. {low}-{high}";
        }
    }

    public string PlaceText
    {
        get
        {
            if (Owner.Teams is not { } teams || Data.Team.Count == 0)
            {
                return "";
            }

            IReadOnlyList<string> places = teams.PlacesOf(Index);
            return places.Count > 0
                ? $"Lieu du combat : {string.Join(", ", places)}"
                : "Aucun script ne lance ce combat directement : revanche ou combat géré par le jeu, ou Dresseur inutilisé.";
        }
    }

    /// <summary>Entries of the same character: rematch, second visit to the League, other starter…</summary>
    public IReadOnlyList<TrainerTeamChoice> OtherTeams
    {
        get
        {
            return _teams ??=
            [
                .. (Owner.Teams?.TeamsOf(Index) ?? []).Select(Owner.EntryOf).OfType<TrainerEntryViewModel>()
                    .Select(t => new TrainerTeamChoice(t, $"{t.Number} · {t.Summary}{(t.IsRematch ? " · revanche" : "")}")),
            ];
        }
    }

    public bool HasOtherTeams
    {
        get
        {
            return OtherTeams.Count > 1;
        }
    }

    public TrainerTeamChoice? CurrentTeam
    {
        get
        {
            return OtherTeams.FirstOrDefault(t => t.Trainer == this);
        }
        set
        {
            if (value is not null && value.Trainer != this)
            {
                Owner.Show(value.Trainer);
            }
        }
    }

    /// <summary>The levels of the team changed.</summary>
    private void RefreshSummary()
    {
        _teams = null;
        OnPropertyChanged(nameof(Summary));
    }

    internal void TeamsChanged()
    {
        _teams = null;
        OnPropertyChanged(nameof(IsRematch));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(PlaceText));
        OnPropertyChanged(nameof(OtherTeams));
        OnPropertyChanged(nameof(HasOtherTeams));
        OnPropertyChanged(nameof(CurrentTeam));
    }
}
