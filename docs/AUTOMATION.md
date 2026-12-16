# Automating changes with C# scripts

The **Automatisation** tab runs small C# programs on the open project: raise the level of every trainer, replace a word
in all the texts, print a table of the moves… The same files run from the command line:

```
pokeds run <script.csx> <rom.nds|project.pdsproj> <output.nds|output.pdsproj> [arguments…]
```

> **A script is a real program.** It has access to your computer, not only to the game. Read the scripts you receive and
> only run those of authors you trust. The application asks for a confirmation the first time it meets a script that was
> not written in it.

## How it works

- Your scripts are the `.csx` files of `Documents/PokeDsStudio/Automatisations`. They are saved when you run them, choose
  another script or leave the tab. The examples are read-only: duplicate one to adapt it.
- A script works on a **copy** of the project. The copy replaces the project only if the script ends without an error, as
  one step of the history (Ctrl+Z).
- "Arrêter" gives up on a running script. The project does not change.

## Writing a script

A script is a list of C# statements, without a class or a `Main` method. Methods, records, `await` and `using` lines are
allowed. The namespaces of the application and the usual ones of .NET (`System`, `System.IO`, `System.Linq`,
`System.Text`…) are already imported.

```csharp
var trainers = Project.LoadTrainers();
foreach (var member in trainers.SelectMany(t => t.Team))
{
    member.Level = Math.Min(100, member.Level + 5);
}

Project.SaveTrainers(trainers);
Print("Done");
```

Always call the `Save…` method that goes with the `Load…` one: without it, nothing is written.

### Members available everywhere

| Member | Role |
| --- | --- |
| `Project` | The open project (`RomProject`) |
| `Print(value)` | Writes a line in the output |
| `Arguments`, `Number(index, default)` | Arguments typed by the user. Double quotes keep a name with spaces together |
| `FindPokemon(name)`, `FindMove`, `FindItem`, `FindType`, `FindAbility` | Number of something from its name in the game. Case, accents and spaces are ignored |
| `Cancellation` | Raised by "Arrêter". `Print` already checks it |

### Data of the project

| Data | Read | Write |
| --- | --- | --- |
| Pokémon (stats, types, abilities…) | `Project.LoadPersonal()` | `Project.SavePersonal(list)` |
| Learnsets, evolutions | `Project.LoadLearnsets()`, `Project.LoadEvolutions()` | `Project.SaveLearnsets(list)`, `Project.SaveEvolutions(list)` |
| Moves, items | `Project.LoadMoves()`, `Project.LoadItemData()` | `Project.SaveMoves(list)`, `Project.SaveItemData(list)` |
| Trainers | `Project.LoadTrainers()` | `Project.SaveTrainers(list)` |
| Wild Pokémon | `Project.LoadEncounters()` | `Project.SaveEncounters(zones)` |
| Static Pokémon, trades, tutors | `Project.LoadStaticEncounters()`, `Project.LoadTrades()`, `Project.LoadTutors()` | `Project.SaveStaticEncounters(list)`, `Project.SaveTrades(list)`, `Project.SaveTutors(table)` |
| Items on the ground, shops, TMs | `Project.LoadFieldItems()`, `Project.LoadShops()`, `Project.LoadMachines()` | `Project.SaveFieldItems(list)`, `Project.SaveShops(shops)`, `Project.SaveMachines(table)` |
| Starters | `Starters.Load(Project)` | `Starters.Save(Project, [25, 133, 447])` |
| Texts | `Project.GetText(bank, file)` | `Project.MarkTextDirty(bank, file)` |
| Any file | `Project.Rom.GetFile(path)` | `Project.Rom.SetFile(path, bytes)` |

Names are in `Project.PokemonNames`, `MoveNames`, `ItemNames`, `AbilityNames`, `TypeNames` and
`Project.TrainerNames().Lines`. Some methods return `null` when the game does not have the data.

The examples are in [`src/PokeDsStudio.Automation/Examples`](../src/PokeDsStudio.Automation/Examples). The whole API is
described by the XML comments of [`src/PokeDsStudio.Core`](../src/PokeDsStudio.Core).
