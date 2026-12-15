using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.Core.Randomizer;

/// <summary>Expert AI for all trainers (no random draw).</summary>
public sealed class TrainerAiStep : IRandomizerStep
{
    /// <summary>Basic (1) + move evaluation (2) + expert (4).</summary>
    public const uint SmartFlags = 0x7;
    /// <summary>Gen 5: flag of the tutorial battles (Cheren and Bianca at the start of the game), left as they
    /// are.</summary>
    public const uint Gen5TutorialFlag = 0x10;

    public string Name => "IA des dresseurs";
    public bool IsEnabled(RandomizerSettings s) => s.TrainersSmartAi;

    public static bool ShouldUpgrade(Trainer t) =>
        t.Team.Count > 0 && !(t.Generation == 5 && (t.AiFlags & Gen5TutorialFlag) != 0) && (t.AiFlags & SmartFlags) != SmartFlags;

    public void Apply(RandomizerContext ctx)
    {
        if (!ctx.Project.Has(GameFile.TrainerData))
        {
            ctx.Log.Warn("Fichier des dresseurs introuvable : étape ignorée.");
            return;
        }
        var trainers = ctx.Project.LoadTrainers();
        var changed = trainers.Where(ShouldUpgrade).ToList();
        foreach (var t in changed)
            t.AiFlags |= SmartFlags;
        ctx.Project.SaveTrainers(changed);
        ctx.Log.Line($"{changed.Count} dresseur(s) passé(s) en IA experte (sur {trainers.Count}).");
    }
}
