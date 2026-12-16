// Raises the base stats of the fully evolved Pokémon whose total is below a limit.
// Argument: wanted total (480 by default).

int goal = Number(0, 480);
var evolutions = Project.LoadEvolutions();
var personal = Project.LoadPersonal();
var names = Project.PokemonNames;

foreach (var pokemon in personal.Skip(1).Where(p => p.Index < names.Count && p.Index < evolutions.Count))
{
    bool isFullyEvolved = evolutions[pokemon.Index].Evolutions.All(e => e.Target == 0);
    int total = pokemon.BaseStatTotal;
    if (!isFullyEvolved || total == 0 || total >= goal)
    {
        continue;
    }

    for (int i = 0; i < pokemon.BaseStats.Length; i++)
    {
        pokemon.BaseStats[i] = (byte)Math.Min(255, pokemon.BaseStats[i] * goal / total);
    }

    Print($"{names[pokemon.Index]} : {total} → {pokemon.BaseStatTotal}");
}

Project.SavePersonal(personal);
