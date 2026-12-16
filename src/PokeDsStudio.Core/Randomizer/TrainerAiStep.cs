using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.Core.Randomizer;

/// <summary>Expert AI for all trainers (no random draw).</summary>
public sealed class TrainerAiStep : IRandomizerStep
{
    /// <summary>Basic (1) + move evaluation (2) + expert (4).</summary>
    public const uint SmartFlags = TrainerAi.LevelMask;

    /// <inheritdoc />
    public string Name
    {
        get
        {
            return "IA des dresseurs";
        }
    }

    /// <inheritdoc />
    public bool IsEnabled(RandomizerSettings s)
    {
        return s.HasSmartTrainerAi;
    }

    /// <summary>Returns true if the trainer has a team and does not yet have the expert AI flags.</summary>
    public static bool ShouldUpgrade(Trainer t)
    {
        return TrainerAi.CanChange(t) && (t.AiFlags & SmartFlags) != SmartFlags;
    }

    /// <inheritdoc />
    public void Apply(RandomizerContext ctx)
    {
        if (!ctx.Project.Has(GameFile.TrainerData))
        {
            ctx.Log.Warn("Fichier des dresseurs introuvable : étape ignorée.");
            return;
        }

        List<Trainer> trainers = ctx.Project.LoadTrainers();
        var changed = trainers.Where(ShouldUpgrade).ToList();
        foreach (Trainer t in changed)
        {
            t.AiFlags |= SmartFlags;
        }

        ctx.Project.SaveTrainers(changed);
        ctx.Log.Line($"{changed.Count} dresseur(s) passé(s) en IA experte (sur {trainers.Count}).");
    }
}
