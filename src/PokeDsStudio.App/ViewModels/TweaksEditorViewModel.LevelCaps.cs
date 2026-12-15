using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace PokeDsStudio.App.ViewModels;

/// <summary>A level cap: number of badges and the corresponding maximum level.</summary>
public partial class LevelCapEntry : ObservableObject
{
    public LevelCapEntry(int badges, int level)
    {
        Badges = badges;
        _level = level;
    }

    public int Badges { get; }

    public string Label
    {
        get
        {
            return Badges switch
            {
                0 => "0 badge",
                1 => "1 badge",
                _ => $"{Badges} badges",
            };
        }
    }

    [ObservableProperty] private int _level;
}

/// <summary>"Plafonds de niveau" card of the Tweaks tab.</summary>
public partial class TweaksEditorViewModel
{
    public bool AreLevelCapsSupported { get; private set; }

    [ObservableProperty] private bool _areLevelCapsEnabled;

    /// <summary>One cap per number of badges (0 to 8, or 0 to 16 for HGSS).</summary>
    public ObservableCollection<LevelCapEntry> LevelCaps { get; } = [];

    public string LevelCapsStatus
    {
        get
        {
            return !AreLevelCapsSupported
                ? "Plafonds de niveau non disponibles pour ce jeu (code d'expérience non reconnu). Pris en charge : Diamant, Perle, HeartGold, SoulSilver, Noir, Blanc, Noir 2, Blanc 2 (Platine si le code est reconnu)."
                : LevelCaps.Count > 9
                    ? "HeartGold / SoulSilver : le plafond suit le nombre TOTAL de badges (8 de Johto, puis ceux de Kanto)."
                    : _project.Game.Generation == 5
                        ? "Le plafond suit le nombre de badges du joueur (relu au début de chaque combat)."
                        : "Le plafond suit le nombre de badges du joueur.";
        }
    }

    public string LevelCapsDescription
    {
        get
        {
            return _project.Game.Generation == 5
                ? "Activer : un Pokémon qui atteint le plafond correspondant aux badges du joueur ne gagne plus d'expérience en combat (le gain est réduit pour s'arrêter pile au plafond). En Gen 5, le Super Bonbon n'est pas limité. Idéal pour un Nuzlocke."
                : "Activer : un Pokémon qui atteint le plafond correspondant aux badges du joueur ne gagne plus d'expérience en combat (le gain est réduit pour s'arrêter pile au plafond), et le Super Bonbon n'a plus d'effet sur lui. Idéal pour un Nuzlocke.";
        }
    }

    private void InitLevelCaps()
    {
        AreLevelCapsSupported = Safe(() => Core.Tweaks.LevelCaps.IsSupported(_project));
        if (!AreLevelCapsSupported)
        {
            return;
        }

        int[]? current = Core.Tweaks.LevelCaps.GetCaps(_project);
        AreLevelCapsEnabled = current is not null;
        int[] caps = current ?? Core.Tweaks.LevelCaps.DefaultCaps(_project);
        for (int i = 0; i < caps.Length; i++)
        {
            LevelCaps.Add(new LevelCapEntry(i, caps[i]));
        }
    }

    /// <summary>Resets the levels to the suggested defaults (level of the strongest Pokémon of the next Gym
    /// Leader).</summary>
    [RelayCommand]
    private void ResetLevelCaps()
    {
        if (!AreLevelCapsSupported)
        {
            return;
        }

        int[] caps = Core.Tweaks.LevelCaps.DefaultCaps(_project);
        for (int i = 0; i < caps.Length && i < LevelCaps.Count; i++)
        {
            LevelCaps[i].Level = caps[i];
        }
    }

    private void ApplyLevelCaps()
    {
        if (!AreLevelCapsSupported)
        {
            return;
        }

        int[]? wanted = AreLevelCapsEnabled
            ? [.. LevelCaps.Select(c => Math.Clamp(c.Level, 1, Core.Tweaks.LevelCaps.MaxLevel))]
            : null;
        int[]? current = Core.Tweaks.LevelCaps.GetCaps(_project);
        if (wanted is null ? current is null : current is not null && current.SequenceEqual(wanted))
        {
            return;
        }

        Core.Tweaks.LevelCaps.SetCaps(_project, wanted);
    }
}
