// Changes the level of every trainer's Pokémon.
// Argument: percentage (110 = 10 % higher, the default).

int percent = Number(0, 110);
var trainers = Project.LoadTrainers();
int changed = 0;

foreach (var member in trainers.SelectMany(t => t.Team))
{
    int level = Math.Clamp(member.Level * percent / 100, 1, 100);
    changed += level != member.Level ? 1 : 0;
    member.Level = level;
}

Project.SaveTrainers(trainers);
Print($"{changed} Pokémon de dresseurs passent à {percent} % de leur niveau.");
