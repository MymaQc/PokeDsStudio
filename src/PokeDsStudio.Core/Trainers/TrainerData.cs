using PokeDsStudio.Core.Games;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Trainers;

/// <summary>Access to the trainers of an open ROM.</summary>
public static class TrainerData
{
    /// <summary>Reads all trainers of the ROM with their teams.</summary>
    public static List<Trainer> LoadTrainers(this RomProject project)
    {
        Narc data = project.GetNarc(GameFile.TrainerData);
        Narc teams = project.GetNarc(GameFile.TrainerPokemon);
        int count = Math.Min(data.Count, teams.Count);
        var list = new List<Trainer>(count);
        for (int i = 0; i < count; i++)
        {
            list.Add(Trainer.Read(project.Game, i, data[i], teams[i]));
        }

        return list;
    }

    /// <summary>Writes the given trainers into the archives (put back into the ROM on save).</summary>
    public static void SaveTrainers(this RomProject project, IEnumerable<Trainer> trainers)
    {
        Narc data = project.GetNarc(GameFile.TrainerData);
        Narc teams = project.GetNarc(GameFile.TrainerPokemon);
        foreach (Trainer t in trainers)
        {
            (byte[] d, byte[] team) = t.Write();
            data[t.Index] = d;
            teams[t.Index] = team;
        }

        project.MarkDirty(GameFile.TrainerData);
        project.MarkDirty(GameFile.TrainerPokemon);
    }

    /// <summary>Trainer names (same index as the trainers). Editable, then
    /// <see cref="MarkTrainerNamesDirty"/>.</summary>
    public static Text.TextBank TrainerNames(this RomProject project)
    {
        return project.GetText(project.TextBanks.TrainerNames);
    }

    /// <summary>Marks the trainer name text bank as modified so it is saved.</summary>
    public static void MarkTrainerNamesDirty(this RomProject project)
    {
        project.MarkTextDirty(project.TextBanks.TrainerNames);
    }

    /// <summary>Returns the trainer class names, indexed by class number.</summary>
    public static IReadOnlyList<string> TrainerClassNames(this RomProject project)
    {
        return project.GetText(project.TextBanks.TrainerClasses).Lines;
    }

    /// <summary>Maximum number of items a trainer can use in battle.</summary>
    public const int MaxTrainerItems = 4;
}
