namespace PokeDsStudio.Core.Scripts;

/// <summary>Readable names of the movement steps (same numbers in Gen 4 and Gen 5).</summary>
public static class ScriptMovements
{
    private static readonly string[] s_directions = ["↑", "↓", "←", "→"];

    private static readonly (int First, string Name)[] s_directed =
    [
        (0, "Regarder"),
        (4, "Marcher très lent"),
        (8, "Marcher lent"),
        (12, "Marcher"),
        (16, "Marcher vite"),
        (20, "Marcher très vite"),
        (24, "Sur place, très lent"),
        (28, "Sur place, lent"),
        (32, "Sur place"),
        (36, "Sur place, vite"),
        (40, "Sur place, très vite"),
        (44, "Saut sur place, lent"),
        (48, "Saut sur place"),
        (52, "Saut d'une case"),
        (56, "Saut de 2 cases"),
    ];

    private static readonly Dictionary<int, string> s_others = new()
    {
        [60] = "Attendre 1 image",
        [61] = "Attendre 2 images",
        [62] = "Attendre 4 images",
        [63] = "Attendre 8 images",
        [64] = "Attendre 15 images",
        [65] = "Attendre 16 images",
        [66] = "Attendre 32 images",
        [69] = "Devenir invisible",
        [70] = "Devenir visible",
        [71] = "Garder la direction",
        [72] = "Libérer la direction",
        [73] = "Arrêter l'animation",
        [74] = "Reprendre l'animation",
        [75] = "Bulle « ! »",
    };

    /// <summary>Steps whose role is known, in order.</summary>
    public static IReadOnlyList<(int Code, string Name)> Known { get; } =
    [
        .. s_directed.SelectMany(d => s_directions.Select((direction, i) => (d.First + i, $"{d.Name} {direction}"))),
        .. s_others.Select(o => (o.Key, o.Value)),
    ];

    private static readonly Dictionary<int, string> s_names = Known.ToDictionary(k => k.Code, k => k.Name);

    /// <summary>Name of a step ("Marcher ↑"), or its number if its role is not known.</summary>
    public static string Name(int code)
    {
        return s_names.TryGetValue(code, out string? name) ? name : $"Action n°{code}";
    }
}
