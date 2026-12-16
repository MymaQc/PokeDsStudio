// Replaces a wild Pokémon by another one everywhere, at the same levels.
// Arguments: the two names, as written in the game (example: Bidoof Pikachu).

if (Arguments.Count < 2)
{
    Print("Indiquez deux noms dans « Arguments », par exemple : Bidoof Pikachu");
    return;
}

int old = FindPokemon(Arguments[0]);
int replacement = FindPokemon(Arguments[1]);
var zones = Project.LoadEncounters();

foreach (var zone in zones)
{
    int count = 0;
    foreach (var slot in zone.AllSlots.Where(s => s.Species == old))
    {
        slot.Species = replacement;
        slot.Form = 0;
        count++;
    }

    if (count > 0)
    {
        Print($"{zone.DisplayName} : {count} emplacement(s)");
    }
}

Project.SaveEncounters(zones);
