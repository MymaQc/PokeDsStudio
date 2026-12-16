using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Maps;

namespace PokeDsStudio.App.ViewModels;

/// <summary>"Zones" tab: location, weather and battle backdrop of each zone, location names.</summary>
public partial class ZoneEditorViewModel : ObservableObject
{
    /// <summary>Number given to the calendar's "changes during the month" choice.</summary>
    public const int Mixed = -1;

    private readonly RomProject _project;
    private readonly List<ZoneEntryViewModel> _all;

    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private ZoneEntryViewModel? _selected;

    /// <summary>Only shows the zones that have weather.</summary>
    [ObservableProperty] private bool _isWeatherFilterOn;
    [ObservableProperty] private IReadOnlyList<string> _places = [];

    public ZoneEditorViewModel(RomProject project, ZoneSettingsTable table)
    {
        _project = project;
        Table = table;
        Family = project.Game.Family;
        List<ZoneSettings> used = table.Zones;
        Weathers = Choices(ZoneLabels.Weathers(Family),
            used.Select(z => z.Weather).Concat(used.SelectMany(z => z.Calendar ?? []).Select(b => (int)b)), v => ZoneLabels.Weather(Family, v));
        Backgrounds = Choices(ZoneLabels.Backgrounds(Family), used.Select(z => z.Background), v => ZoneLabels.Background(Family, v));
        MonthWeathers = [new ZoneChoice(Mixed, "(change au cours du mois)"), .. Weathers];
        RefreshPlaces();
        _all = [.. table.Zones.Select(z => new ZoneEntryViewModel(this, z))];
        foreach (ZoneEntryViewModel z in _all)
        {
            Zones.Add(z);
        }

        Selected = Zones.FirstOrDefault();
    }

    public ZoneSettingsTable Table { get; }
    internal GameFamily Family { get; }
    public ObservableCollection<ZoneEntryViewModel> Zones { get; } = [];
    public IReadOnlyList<ZoneChoice> Weathers { get; }
    public IReadOnlyList<ZoneChoice> Backgrounds { get; }

    /// <summary>Calendar month choices: the weathers, plus "changes during the month".</summary>
    public IReadOnlyList<ZoneChoice> MonthWeathers { get; }

    public string Summary
    {
        get
        {
            return $"{Table.Zones.Count} zones · {Table.Places.Count} lieux";
        }
    }

    public string WeatherHelp
    {
        get
        {
            return _project.Game.Generation == 5
                ? "La plupart des zones extérieures ont un calendrier, avec une météo par jour de l'année. Il passe avant la météo de la zone. Certains événements de l'histoire imposent leur propre météo. Météos testées une par une en jeu sur Noir."
                : $"Météos testées une par une en jeu sur {(Family switch { GameFamily.HeartGoldSoulSilver => "HeartGold", GameFamily.Platinum => "Platine", _ => "Diamant" })}. "
                + "La météo change en entrant dans la zone : une partie sauvegardée sur place garde l'ancienne jusqu'à la prochaine entrée."
                + (Family == GameFamily.Platinum
                    ? " ⚠ : météo lourde, qui gèle le jeu dans les lieux déjà chargés (Bonaugure, Littorella…). À essayer en jeu avant de l'adopter."
                    : "");
        }
    }

    public int ModifiedCount
    {
        get
        {
            return Table.Zones.Count(z => z.IsModified);
        }
    }

    private static List<ZoneChoice> Choices(IReadOnlyDictionary<int, string> known, IEnumerable<int> used, Func<int, string> label)
    {
        return [.. known.Keys.Union(used).Order().Select(v => new ZoneChoice(v, $"{v} · {label(v)}"))];
    }

    partial void OnFilterChanged(string value)
    {
        ApplyFilter();
    }

    partial void OnIsWeatherFilterOnChanged(bool value)
    {
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        ZoneEntryViewModel? keep = Selected;
        Zones.Clear();
        foreach (ZoneEntryViewModel z in _all.Where(z => z.Matches(Filter) && (!IsWeatherFilterOn || z.HasWeather)))
        {
            Zones.Add(z);
        }

        Selected = keep is not null && Zones.Contains(keep) ? keep : Zones.FirstOrDefault();
    }

    internal void RefreshPlaces()
    {
        Places = [.. Enumerable.Range(0, Table.Places.Count).Select(i => $"{i} · {Table.PlaceName(i)}")];
    }

    internal void NotifyModified()
    {
        OnPropertyChanged(nameof(ModifiedCount));
    }

    /// <summary>A location was renamed: updates all the zones that carry it.</summary>
    internal void PlaceRenamed(int place)
    {
        RefreshPlaces();
        foreach (ZoneEntryViewModel z in _all.Where(z => z.Data.Place == place))
        {
            z.Refresh();
        }

        NotifyModified();
    }

    public void ApplyChanges()
    {
        if (!Table.IsModified)
        {
            return;
        }

        Table.Save(_project);
        foreach (ZoneEntryViewModel z in _all)
        {
            z.Refresh();
        }

        NotifyModified();
    }
}

/// <summary>A choice of the "weather" and "backdrop" lists.</summary>
public sealed record ZoneChoice(int Value, string Label)
{
    public override string ToString()
    {
        return Label;
    }
}

/// <summary>A zone of the list.</summary>
public partial class ZoneEntryViewModel : ObservableObject
{
    private static readonly string[] s_monthNames =
        ["Janvier", "Février", "Mars", "Avril", "Mai", "Juin", "Juillet", "Août", "Septembre", "Octobre", "Novembre", "Décembre"];

    internal ZoneEntryViewModel(ZoneEditorViewModel owner, ZoneSettings data)
    {
        Owner = owner;
        Data = data;
        Months = data.Calendar is null ? [] : [.. Enumerable.Range(0, 12).Select(m => new ZoneMonthViewModel(this, m, s_monthNames[m]))];
    }

    public ZoneEditorViewModel Owner { get; }
    internal ZoneSettings Data { get; }
    public IReadOnlyList<ZoneMonthViewModel> Months { get; }

    public string Number
    {
        get
        {
            return $"#{Data.Zone:D3}";
        }
    }

    public string Title
    {
        get
        {
            return Owner.Table.PlaceName(Data.Place);
        }
    }

    public string Subtitle
    {
        get
        {
            return string.Join(" · ", new[]
            {
                Data.InternalName ?? "",
                WeatherSummary,
                ZoneLabels.Background(Owner.Family, Data.Background),
            }.Where(s => s.Length > 0));
        }
    }

    public bool IsModified
    {
        get
        {
            return Data.IsModified;
        }
    }

    public bool HasCalendar
    {
        get
        {
            return Data.Calendar is not null;
        }
    }

    public bool HasWeather
    {
        get
        {
            return Data.Calendar is { } c ? c.Any(d => d != 0) : Data.Weather != 0;
        }
    }

    private string WeatherSummary
    {
        get
        {
            if (Data.Calendar is not { } c)
            {
                return Data.Weather == 0 ? "" : ZoneLabels.Weather(Owner.Family, Data.Weather);
            }

            var kinds = c.Distinct().Where(v => v != 0).ToList();
            return kinds.Count switch { 0 => "", 1 => ZoneLabels.Weather(Owner.Family, kinds[0]), _ => "météo selon la saison" };
        }
    }

    public bool Matches(string filter)
    {
        filter = filter.Trim();
        return filter.Length == 0 || Data.Zone.ToString() == filter.TrimStart('#')
            || Title.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || Subtitle.Contains(filter, StringComparison.CurrentCultureIgnoreCase);
    }

    public int PlaceIndex
    {
        get
        {
            return Data.Place < Owner.Table.Places.Count ? Data.Place : -1;
        }
        set
        {
            if (value < 0 || value == Data.Place)
            {
                return;
            }

            Data.Place = value;
            Changed();
        }
    }

    /// <summary>Location name, shared by all the zones that carry it.</summary>
    public string PlaceText
    {
        get
        {
            return Owner.Table.Places.ElementAtOrDefault(Data.Place) ?? "";
        }
        set
        {
            if (string.IsNullOrWhiteSpace(value) || value == PlaceText || Data.Place >= Owner.Table.Places.Count)
            {
                return;
            }

            Owner.Table.RenamePlace(Data.Place, value);
            Owner.PlaceRenamed(Data.Place);
        }
    }

    public string PlaceUsage
    {
        get
        {
            return $"Nom partagé par {Owner.Table.Zones.Count(z => z.Place == Data.Place)} zone(s).";
        }
    }

    public ZoneChoice? Weather
    {
        get
        {
            return Owner.Weathers.FirstOrDefault(w => w.Value == Data.Weather);
        }
        set
        {
            if (value is null || value.Value == Data.Weather)
            {
                return;
            }

            Data.Weather = value.Value;
            Changed();
        }
    }

    public ZoneChoice? Background
    {
        get
        {
            return Owner.Backgrounds.FirstOrDefault(b => b.Value == Data.Background);
        }
        set
        {
            if (value is null || value.Value == Data.Background)
            {
                return;
            }

            Data.Background = value.Value;
            Changed();
        }
    }

    /// <summary>Level offset of trainers in Easy and Challenge Modes (B2W2).</summary>
    public int? ModeLevels
    {
        get
        {
            return Data.ModeLevels;
        }
        set
        {
            if (value is not { } v || v == Data.ModeLevels)
            {
                return;
            }

            Data.ModeLevels = Math.Clamp(v, 0, ZoneSettingsTable.MaxModeLevels);
            Changed();
        }
    }

    /// <summary>Same weather all year (null if the calendar contains several).</summary>
    public ZoneChoice? YearWeather
    {
        get
        {
            return Data.Calendar is { } c && c.Distinct().Count() == 1 ? Owner.Weathers.FirstOrDefault(w => w.Value == c[0]) : null;
        }
        set
        {
            if (value is null || Data.Calendar is not { } c || c.All(d => d == value.Value))
            {
                return;
            }

            c.AsSpan().Fill((byte)value.Value);
            Changed();
        }
    }

    [RelayCommand]
    private void Reset()
    {
        Data.Reset();
        Changed();
    }

    internal void Changed()
    {
        Refresh();
        Owner.NotifyModified();
    }

    internal void Refresh()
    {
        OnPropertyChanged(string.Empty);
        foreach (ZoneMonthViewModel m in Months)
        {
            m.Refresh();
        }
    }
}

/// <summary>A month of a zone's weather calendar (Gen 5).</summary>
public sealed class ZoneMonthViewModel(ZoneEntryViewModel zone, int month, string name) : ObservableObject
{
    public string Name
    {
        get
        {
            return name;
        }
    }

    public IReadOnlyList<ZoneChoice> Choices
    {
        get
        {
            return zone.Owner.MonthWeathers;
        }
    }

    public ZoneChoice? Weather
    {
        get
        {
            return Choices.FirstOrDefault(w => w.Value == (zone.Data.MonthWeather(month) ?? ZoneEditorViewModel.Mixed));
        }
        set
        {
            if (value is null || value.Value == ZoneEditorViewModel.Mixed || value.Value == zone.Data.MonthWeather(month))
            {
                return;
            }

            zone.Data.SetMonth(month, value.Value);
            zone.Changed();
        }
    }

    internal void Refresh()
    {
        OnPropertyChanged(nameof(Weather));
    }
}
