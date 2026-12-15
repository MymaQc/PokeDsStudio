using PokeDsStudio.Core;
using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.Tests;

/// <summary>"Out of progression" alert (real ROMs).</summary>
public class ProgressionCheckTests
{
    public static TheoryData<string> Roms
    {
        get
        {
            return ["diamond", "pearl", "platinum", "heartgold", "soulsilver", "black", "white", "black2", "white2"];
        }
    }

    [Theory]
    [MemberData(nameof(Roms))]
    public void OnlyTrainersOutOfStep_AreReported(string rom)
    {
        if (Environment.GetEnvironmentVariable("POKEDS_ROM_DIR") is not { Length: > 0 } dir || TestRoms.Accept(Path.Combine(dir, rom + ".nds")) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        var trainers = p.LoadTrainers().ToList();
        int[] moments = ProgressionCheck.MomentsOf(p);

        // The original game is its own reference.
        IReadOnlyDictionary<int, ProgressionAlert> none = ProgressionCheck.Find(p, trainers, moments);
        Assert.True(none.Count == 0, string.Join(" ; ", none.Values.Take(8)));

        // Raising everything by the same percentage does not change the order.
        int[][] levels = trainers.Select(t => t.Team.Select(m => m.Level).ToArray()).ToArray();
        DifficultyCurve.Apply(p, trainers, 120, 120);
        Assert.Empty(ProgressionCheck.Find(p, trainers, moments));
        for (int i = 0; i < trainers.Count; i++)
        {
            for (int j = 0; j < levels[i].Length; j++)
            {
                trainers[i].Team[j].Level = levels[i][j];
            }
        }

        // An early-game trainer raised to level 60, a late-game one lowered to level 5.
        Trainer early = trainers.First(t => moments[t.Index] == 0 && t.Team.Max(m => m.Level) < 9);
        Trainer late = trainers.Last(t => moments[t.Index] == moments.Max() - 1);
        early.Team[0].Level = 60;
        foreach (TrainerPokemon m in late.Team)
        {
            m.Level = 5;
        }

        IReadOnlyDictionary<int, ProgressionAlert> alerts = ProgressionCheck.Find(p, trainers, moments);
        Assert.True(alerts[early.Index].IsTooStrong);
        Assert.Contains("Trop fort", alerts[early.Index].Text(9));
        Assert.False(alerts[late.Index].IsTooStrong);
    }
}
