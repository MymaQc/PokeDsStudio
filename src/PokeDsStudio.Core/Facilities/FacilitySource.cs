using PokeDsStudio.Core.Games;

namespace PokeDsStudio.Core.Facilities;

/// <summary>
/// Where to read a battle facility: Pokémon sets file, trainer files (merged: same trainer, same
/// number) and name bank. <see cref="NameBank"/> null: bank searched for by the number of trainers.
/// </summary>
public sealed record FacilitySource(string Name, string PokemonPath, IReadOnlyList<string> TrainerPaths, int? NameBank, bool HasClasses)
{
    /// <summary>Files declared by <see cref="GameFiles"/> (Battle Tower or Subway), shared with the rest of the
    /// project.</summary>
    internal bool IsMain { get; init; }

    /// <summary>Battle Tower or Subway: all sets are shown, even empty ones.</summary>
    public bool IsMainFacility
    {
        get
        {
            return IsMain;
        }
    }

    /// <summary>Help text shown to the user about this facility source.</summary>
    public string Help { get; init; } = "";

    /// <summary>
    /// Facilities of the game. B2W2 also has, in the same format:
    /// <list type="bullet">
    /// <item>the Black Tower (Black 2) or the White Treehollow (White 2): <c>a/2/6/1</c> and <c>a/2/6/2</c>, names in
    /// bank 53;</item>
    /// <item>the Pokémon World Tournament: three series of two trainer lists (favorite Pokémon, then team) and of
    /// Pokémon sets, <c>a/2/4/8</c> to <c>a/2/5/6</c>, names in bank 409.</item>
    /// </list>
    /// </summary>
    public static IReadOnlyList<FacilitySource> Of(RomProject p)
    {
        if (!BattleFacility.IsSupported(p))
        {
            return [];
        }

        var list = new List<FacilitySource>
        {
            new(BattleFacility.FacilityName(p.Game), p.Paths[GameFile.FacilityPokemon], [p.Paths[GameFile.FacilityTrainers]], null, true) { IsMain = true },
        };
        if (p.Game.Family == GameFamily.Black2White2)
        {
            list.Add(new(p.Game.Version == GameVersion.Black2 ? "Tour Noire" : "Arbre Blanc", "a/2/6/1", ["a/2/6/2"], 53, true));
            FacilitySource Pwt(string name, int first, string help)
            {
                return new("PWT · " + name, Path(first + 2), [Path(first), Path(first + 1)], 409, false) { Help = help };
            }

            list.Add(Pwt("Tournoi de Port Yoneuve", 248, "Premier tournoi, pendant l'histoire."));
            list.Add(Pwt("Champions, équipes 1", 251, "Champions d'Arène de toutes les régions, première série d'équipes. Le tournoi qui utilise chaque série n'a pas été vérifié en jeu."));
            list.Add(Pwt("Champions, équipes 2, et Maîtres", 254, "Seconde série d'équipes des Champions, Maîtres, Red, Blue et experts d'un type. Le tournoi qui utilise chaque série n'a pas été vérifié en jeu."));
        }

        return [.. list.Where(s => s.TrainerPaths.Append(s.PokemonPath).All(p.Rom.FileExists))];

        static string Path(int archive)
        {
            return $"a/{archive / 100}/{archive / 10 % 10}/{archive % 10}";
        }
    }
}
