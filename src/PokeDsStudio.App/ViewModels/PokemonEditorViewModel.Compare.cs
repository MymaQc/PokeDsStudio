using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.App.Views;
using PokeDsStudio.Core.Battle;
using PokeDsStudio.Core.Pokemon;

namespace PokeDsStudio.App.ViewModels;

/// <summary>One of the three compared Pokémon (index -1: empty slot).</summary>
public partial class CompareSlot(PokemonEditorViewModel owner, int slot) : ObservableObject
{
    [ObservableProperty] private int _index = -1;

    public IReadOnlyList<string> Names => owner.CompareNames;
    public Bitmap? Sprite => Entry?.Sprite;
    public bool HasPokemon => Entry is not null;
    /// <summary>Slot in the chart, which determines the color.</summary>
    public int Slot => slot;
    internal PokemonEntryViewModel? Entry => owner.EntryAt(Index);

    partial void OnIndexChanged(int value) => Refresh();

    public void Clear() => Index = -1;

    internal void Refresh()
    {
        OnPropertyChanged(nameof(Sprite));
        OnPropertyChanged(nameof(HasPokemon));
        owner.RefreshComparison();
    }
}

/// <summary>Row of the comparison table; the best value is in bold.</summary>
public sealed record CompareRow(string Label, string A, string B, string C, bool BoldA, bool BoldB, bool BoldC)
{
    public FontWeight WeightA => BoldA ? FontWeight.SemiBold : FontWeight.Normal;
    public FontWeight WeightB => BoldB ? FontWeight.SemiBold : FontWeight.Normal;
    public FontWeight WeightC => BoldC ? FontWeight.SemiBold : FontWeight.Normal;
}

/// <summary>Comparator: stats, types, weaknesses and Abilities of up to three Pokémon.</summary>
public partial class PokemonEditorViewModel
{
    private TypeChart? _typeChart;
    private bool _typeChartRead;

    [ObservableProperty] private bool _showCompare;
    [ObservableProperty] private IReadOnlyList<StatSeries> _compareSeries = [];
    [ObservableProperty] private IReadOnlyList<CompareRow> _compareRows = [];

    public IReadOnlyList<CompareSlot> CompareSlots { get; private set; } = [];
    public IReadOnlyList<string> CompareNames => field ??= _all.Select(e => $"{e.Number} {e.Name}").ToList();

    internal PokemonEntryViewModel? EntryAt(int position) => position >= 0 && position < _all.Count ? _all[position] : null;

    partial void OnShowCompareChanged(bool value)
    {
        if (!value)
            return;
        if (CompareSlots.Count == 0)
        {
            CompareSlots = Enumerable.Range(0, 3).Select(i => new CompareSlot(this, i)).ToList();
            OnPropertyChanged(nameof(CompareSlots));
        }
        if (CompareSlots.All(s => s.Index < 0) && Selected is { } e)
            CompareSlots[0].Index = _all.IndexOf(e);
        foreach (var slot in CompareSlots)
            slot.Refresh();
    }

    /// <summary>In comparison mode, picking a Pokémon in the list puts it in the first free slot (otherwise the
    /// last).</summary>
    private void PlaceInComparison(PokemonEntryViewModel entry)
    {
        int position = _all.IndexOf(entry);
        if (CompareSlots.Any(s => s.Index == position))
            return;
        (CompareSlots.FirstOrDefault(s => s.Index < 0) ?? CompareSlots[^1]).Index = position;
    }

    internal void RefreshComparison()
    {
        if (!ShowCompare || CompareSlots.Count == 0)
            return;
        var e = CompareSlots.Select(s => s.Entry).ToArray();
        CompareSeries = e.Select((p, i) => p is null ? null : new StatSeries(i, p.Name, Stats(p))).OfType<StatSeries>().ToList();
        var rows = StatChart.StatNames.Select((name, i) => Numbers(name, e.Select(p => p is null ? (int?)null : Stats(p)[i]).ToArray())).ToList();
        rows.Add(Numbers("Total", e.Select(p => p?.Total).ToArray()));
        rows.Add(Words("Types", p => p.IsDualType ? $"{p.Type1Name} / {p.Type2Name}" : p.Type1Name));
        rows.Add(Words("Talents", p => string.Join(" / ", p.Data.Abilities.Distinct().Where(a => a != 0).Select(a => AbilityNames.ElementAtOrDefault(a) ?? $"n° {a}"))));
        if (Chart is not null)
        {
            rows.Add(Words("Faiblesses", p => Matchups(p, m => m > 1)));
            rows.Add(Words("Résistances", p => Matchups(p, m => m < 1)));
        }
        rows.Add(Numbers("Taux de capture", e.Select(p => p?.CatchRate).ToArray()));
        CompareRows = rows;

        CompareRow Numbers(string label, int?[] v)
        {
            int best = v.Max() ?? 0;
            bool several = v.Count(x => x is not null) > 1 && v.Where(x => x is not null).Distinct().Count() > 1;
            string T(int i) => v[i]?.ToString() ?? "";
            return new CompareRow(label, T(0), T(1), T(2), several && v[0] == best, several && v[1] == best, several && v[2] == best);
        }

        CompareRow Words(string label, Func<PokemonEntryViewModel, string> text)
        {
            string T(int i) => e[i] is { } p ? text(p) : "";
            return new CompareRow(label, T(0), T(1), T(2), false, false, false);
        }
    }

    /// <summary>Stats in on-screen order (Speed is stored before the Specials in the ROM).</summary>
    private static int[] Stats(PokemonEntryViewModel p) => [p.Hp, p.Attack, p.Defense, p.SpAttack, p.SpDefense, p.Speed];

    private TypeChart? Chart
    {
        get
        {
            if (!_typeChartRead)
            {
                _typeChartRead = true;
                try { _typeChart = TypeChart.Load(_project); }
                catch (Exception) { _typeChart = null; }
            }
            return _typeChart;
        }
    }

    /// <summary>Attacking types whose multiplier satisfies the condition, strongest first. Abilities are not
    /// counted.</summary>
    private string Matchups(PokemonEntryViewModel p, Func<double, bool> keep)
    {
        var list = Chart!.Types.Where(t => Generation == 5 || t != TypeChart.Gen4MysteryType).Select(t =>
        {
            double m = TypeChart.Multiplier(Chart.Get(t, p.Type1));
            return (Type: t, Factor: p.IsDualType ? m * TypeChart.Multiplier(Chart.Get(t, p.Type2)) : m);
        }).Where(x => keep(x.Factor)).OrderByDescending(x => Math.Abs(Math.Log2(Math.Max(x.Factor, 0.01)))).ToList();
        return list.Count == 0 ? "—" : string.Join(", ", list.Select(x => (TypeNames.ElementAtOrDefault(x.Type) ?? "?") + x.Factor switch
        {
            4 => " ×4",
            0.25 => " ×¼",
            0 => " ×0",
            _ => "",
        }));
    }
}
