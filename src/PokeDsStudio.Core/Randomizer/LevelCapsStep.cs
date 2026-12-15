namespace PokeDsStudio.Core.Randomizer;

/// <summary>
/// Level caps (code tweak, Gen 4 and 5). No random draw; placed at the end of the list so that the default caps
/// follow the levels of the already randomized trainers.
/// </summary>
public sealed class LevelCapsStep : IRandomizerStep
{
    /// <inheritdoc />
    public string Name
    {
        get
        {
            return "Plafonds de niveau";
        }
    }

    /// <inheritdoc />
    public bool IsEnabled(RandomizerSettings s)
    {
        return s.HasLevelCaps;
    }

    /// <inheritdoc />
    public void Apply(RandomizerContext ctx)
    {
        RomProject p = ctx.Project;
        if (!Tweaks.LevelCaps.IsSupported(p))
        {
            ctx.Log.Warn("Plafonds de niveau : non disponibles pour ce jeu.");
            return;
        }

        int count = Tweaks.LevelCaps.CapCount(p);
        int[] custom = ctx.Settings.LevelCapsCustom;
        int[] caps;
        if (custom.Length == count && custom.All(c => c is >= 1 and <= Tweaks.LevelCaps.MaxLevel))
        {
            caps = custom;
        }
        else
        {
            if (custom.Length > 0)
            {
                ctx.Log.Warn($"Plafonds personnalisés ignorés ({custom.Length} valeurs, {count} attendues) : plafonds par défaut.");
            }

            caps = Tweaks.LevelCaps.DefaultCaps(p);
        }

        Tweaks.LevelCaps.SetCaps(p, caps);
        ctx.Log.Line("Plafonds de niveau (0 badge → tous) : " + string.Join(", ", caps.Select((c, i) => $"{i}:{c}")) + ".");
    }
}
