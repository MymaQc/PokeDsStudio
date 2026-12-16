namespace PokeDsStudio.Core.Trainers;

/// <summary>Behavior of the trainers' AI: one bit of <see cref="Trainer.AiFlags"/>.</summary>
/// <param name="Bit">Number of the bit, which is also the number of the program in the AI file of the game.</param>
/// <param name="Name">French name.</param>
/// <param name="Description">What the trainer does with it.</param>
public sealed record TrainerAiFlag(int Bit, string Name, string Description)
{
    /// <summary>Value in the bit field.</summary>
    public uint Mask
    {
        get
        {
            return 1u << Bit;
        }
    }
}

/// <summary>Overall skill of a trainer: a combination of the first three behaviors.</summary>
public sealed record TrainerAiLevel(uint Flags, string Name);

/// <summary>
/// Behaviors of the trainers' AI. In Gen 4 they are the programs of <c>tr_ai_seq</c>: 0 to 10 exist, 11 to 28 are
/// empty, 29 to 31 are reserved for roaming Pokémon, the Safari Zone and the capture tutorial. In Gen 5, only the
/// bits used by the original trainers are listed.
/// </summary>
public static class TrainerAi
{
    /// <summary>Bits of the overall skill: basic (1), move evaluation (2) and expert (4).</summary>
    public const uint LevelMask = 0x7;

    /// <summary>Gen 5: flag of the tutorial battles at the start of the game, left as they are.</summary>
    public const uint Gen5TutorialFlag = 0x10;

    /// <summary>Behavior of the double battles (both generations).</summary>
    public const uint DoubleFlag = 0x80;

    private static readonly TrainerAiFlag[] s_common =
    [
        new(0, "Basique", "Évite les attaques sans effet : type immunisé, statut déjà présent, stat déjà au maximum."),
        new(1, "Évalue les dégâts", "Préfère l'attaque la plus forte, et celle qui met K.O."),
        new(2, "Experte", "Choisit le bon moment pour chaque effet : soins, statuts, changements de stats, Abri…"),
    ];

    private static readonly TrainerAiFlag[] s_gen4 =
    [
        .. s_common,
        new(3, "Se prépare au 1er tour", "Commence souvent le combat par une attaque de statut ou de renforcement."),
        new(4, "Prend des risques", "Préfère les attaques risquées : Destruction, K.O. en un coup, précision faible…"),
        new(5, "Frappe fort", "Préfère les attaques puissantes aux attaques de statut."),
        new(6, "Relais", "Renforce son Pokémon, puis passe le Relais."),
        new(7, "Combat double", "Tient compte de son partenaire. Le jeu l'ajoute lui-même dans les combats doubles."),
        new(8, "Surveille les PV", "Choisit ses effets selon les PV restants des deux Pokémon."),
        new(9, "Météo", "Lance sa météo en premier."),
        new(10, "Harcèlement", "Préfère les attaques qui gênent l'adversaire."),
    ];

    private static readonly TrainerAiFlag[] s_gen5 =
    [
        .. s_common,
        new(4, "Combat d'initiation", "Réservé aux tout premiers combats de l'aventure."),
        new(5, "Comportement n°6", "Utilisé par N seulement ; son effet exact n'a pas été vérifié."),
        new(7, "Combat double", "Tient compte de son partenaire."),
    ];

    /// <summary>Overall skills, from the weakest to the strongest.</summary>
    public static IReadOnlyList<TrainerAiLevel> Levels { get; } =
    [
        new(0, "Aucune (attaque au hasard)"),
        new(1, "Basique"),
        new(3, "Bonne (évalue les dégâts)"),
        new(LevelMask, "Experte"),
    ];

    /// <summary>Behaviors that can be chosen for a trainer.</summary>
    public static IReadOnlyList<TrainerAiFlag> Flags(int generation)
    {
        return generation == 4 ? s_gen4 : s_gen5;
    }

    /// <summary>Overall skill of a bit field, or null if it is a combination of its own.</summary>
    public static TrainerAiLevel? LevelOf(uint flags)
    {
        return Levels.FirstOrDefault(l => l.Flags == (flags & LevelMask));
    }

    /// <summary>Returns true if the AI of this trainer may be replaced along with all the others: it has a team and
    /// does not play a tutorial battle.</summary>
    public static bool CanChange(Trainer trainer)
    {
        return trainer.Team.Count > 0 && !(trainer.Generation == 5 && (trainer.AiFlags & Gen5TutorialFlag) != 0);
    }

    /// <summary>Short description ("Experte, Météo").</summary>
    public static string Describe(uint flags, int generation)
    {
        var names = new List<string>();
        uint rest = flags;
        if (LevelOf(flags) is { } level)
        {
            names.Add(level.Name);
            rest &= ~LevelMask;
        }

        foreach (TrainerAiFlag f in Flags(generation).Where(f => (rest & f.Mask) != 0))
        {
            names.Add(f.Name);
            rest &= ~f.Mask;
        }

        if (rest != 0)
        {
            names.Add($"0x{rest:X}");
        }

        return string.Join(", ", names);
    }
}
