# PokeDsStudio

An editor and randomizer for the Pokémon DS games (Generations 4 and 5), written in C# / .NET 10 with an Avalonia UI.

Provide your own ROM (`.nds`), change the game, and the program builds a new playable ROM. Your original file is never
modified. No game data is included: sprites, texts and stats are all read from your ROM.

| Games | Generation |
|---|---|
| Diamond, Pearl, Platinum, HeartGold, SoulSilver | 4 |
| Black, White, Black 2, White 2 | 5 |

> The user interface and the command-line messages are currently in French only. Tab and menu names are quoted below as they appear in the program.

## Download

Get the latest `PokeDsStudio-<version>-win-x64.zip` from the
[releases](https://github.com/MymaQc/PokeDsStudio/releases/latest), unzip it and start `PokeDsStudio.exe`. Nothing has
to be installed (64-bit Windows 10 or 11). The program is not signed: if Windows SmartScreen shows a warning, choose
"More info", then "Run anyway". You can check the download with the `.sha256` file published next to it.

## Features

- **Pokémon**: stats, types, Abilities, held items, evolutions, level-up and Egg moves, sprites and icons (PNG
  import/export, animated preview in Gen 5), Pokédex data (height, weight, category, description), and a side-by-side
  comparison of up to 3 Pokémon.
- **Trainers**: teams, items, AI (overall skill and behaviors, for one trainer, a class or everyone), place of the battle, rematches and
  later teams of the same character (Pokémon League, Dojo…), difficulty curve, front and back sprites as PNG, and a warning when a trainer is too
  strong or too weak for that point of the adventure.
- **World**: wild encounters (by named area, with seasons in Gen 5), static and gift Pokémon, gift Eggs, roaming
  Pokémon, in-game trades, move tutors, items on the ground, hidden items, Pickup items and shops.
- **Moves and items**: move data, names and descriptions, TMs/HMs, item data, type chart.
- **Battle facilities**: Battle Tower (Gen 4), Battle Subway (Gen 5), Black Tower / White Treehollow and Pokémon World
  Tournament (B2W2).
- **Music**: area music (day/night in Gen 4, seasons in Gen 5) and battle music.
- **Texts**: search and replace, CSV export/import, preview with the game's own font.
- **Maps** ("Cartes" tab): top view of each map (walkable tiles, grass, water, obstacles) with its characters, items,
  signposts, warps and triggers. Move them with the mouse or keyboard, follow a warp to its destination, and open the
  encounters of the area in one click. You can also add (by copy) or delete characters, items on the ground and
  signposts, and create a two-way passage between two maps.
- **Event scripts** ("Scripts" tab): read what a character, a signpost or a trigger does, command by command, and change
  it: add, move, duplicate or delete commands, edit the dialogue lines, the jumps and the movements. Eight ready-made
  events (dialogue, Yes/No question, item, Pokémon, Trainer battle, wild battle, healing, warp) can be added to any
  area. The "Voir le script" button of the maps opens the script of the selected event.
- **Areas** ("Zones" tab): weather (yearly calendar in Gen 5), battle background, displayed location, location names,
  and the level gap of Easy and Challenge Mode (B2W2).
- **Special places** ("Lieux spéciaux" tab, Gen 4): Headbutt trees, Safari Zone, Bug-Catching Contest, Pokéwalker,
  Pokéathlon shop, Underground, Game Corner prizes, fossils, Berries and Berry trees, Apricorns and Kurt's Poké Balls.
- **Files** ("Fichiers" tab): browse the NitroFS and NARC archives, with search, hex or image preview, extraction and
  undoable replacement of a file.

### Randomizer

- **Pokémon**: stats, types, Abilities, evolutions (same type, at most 3 stages, maximum level, no time-based
  evolutions, "everyone evolves"), learnsets (sorted by power, no broken moves, share of damaging moves, Metronome only).
- **Moves**: power, accuracy, PP, type and category, or an update to the values of Gen 6 to 9 (base stats too).
  TMs, move tutors and their compatibility.
- **Trainers**: type themes, expert AI, extra Pokémon, fully evolved from a given level, double battles, random held
  items, shuffled names and classes, and a difficulty curve. The rival keeps a matching starter.
- **World**: starters (texts and selection screen are updated), wild Pokémon (one-to-one by area or global, "catch 'em
  all", type-themed areas), Hidden Grottoes (B2W2), static Pokémon, trades, special places, items, shops and music.
- **Allowed species**: by generation, or a single type.
- **Sharing**: presets, reproducible seeds, `PDS1-…` share codes, JSON settings, batches of several ROMs, Markdown log,
  illustrated HTML report and `.bps` patch.

HMs and their compatibility are never changed, so that the adventure can always be completed.

### Game tweaks

Shiny rate from 1 in 8192 (original) to 1 in 8, experience speed (×0.5 to ×4), instant text, National Pokédex from the
start, starting items, frequent Pokérus, Easy or Challenge Mode from the start (B2W2), reusable TMs (Gen 4), and **level
caps** by badge: a Pokémon at the cap no longer gains experience and Rare Candies have no effect on it.

### Workflow

- **Projects** (`.pdsproj`): save your work without redistributing the ROM (only the differences are stored), with
  undo/redo history. A project can be randomized without losing its manual changes.
- **Apply a project to another version of the game** (File menu): another language, or the twin version (Diamond → Pearl).
  Data is matched by what it is and code by its surroundings; a report lists what must be redone by hand.
- **C# scripts** ("Automatisation" tab): automate changes with a few lines of C#, with examples, located errors and undo.
  See [docs/AUTOMATION.md](docs/AUTOMATION.md). A script has access to your computer: only run those you trust.
- **One-click test** ("▶ Tester" button or F5): builds a test ROM and opens it in the emulator of your choice.
- **Comparison** with the original ROM: everything that changed, by category, with Markdown export.
- **Checks before export**: invalid values, broken evolutions, names that are too long, Pokémon that cannot be
  obtained, and dialogue lines too wide for the text box.
- **Light or dark theme** (same as Windows by default).

### Known limitations

- Only the English versions were tested, for lack of other ROMs. All nine games are covered (US or European versions).
- Some features are covered by automated tests only and were not checked in game. The list is at the end of the
  [roadmap](docs/ROADMAP.md#still-to-be-checked-in-game).
- Double battles: the first scripted rival battles stay single battles, because forcing them to double freezes the game.
- Battle facilities: the trainers themselves are read-only.
- Sprites: in Gen 5, an imported still image replaces the battle animation (there is an option to keep it). The small
  trainer portraits (menus, B2W2) do not change.
- Music: tracks have the names of the sound archive (`SEQ_…`). Kyurem's theme in Black/White is computed by the game.
- Hidden Grottoes: the items are not changed.
- Weather in Platinum: blizzard, sandstorm and forest shade need a lot of memory and freeze the game in the places that
  are already full (Twinleaf Town, Sandgem Town…). They are marked ⚠ in the list.
- Pickup: the lists are found by their original contents, so a ROM whose Pickup table was already changed by another
  tool is not recognized.
- Level caps do not apply to the Day Care or to Pokémon received at a fixed level.
- Maps: top view only (no 3D model). Triggers can be moved but not added.
- Applying a project to another version was verified between the twin versions (English ROMs). It was not tried on a ROM in
  another language: read the report, then test the game.
- Event scripts: the role of some commands is not known; they are shown by number. A few files (one in Black/White, about
  45 in Black 2/White 2) use commands of their own that cannot be decoded: their values can be changed, but not their
  list of commands. In Gen 5, the speech bubble needs a character: use another message command for a trigger.
- Special places: Berry trees in Diamond/Pearl/Platinum only change in a new save file.
- Diamond/Pearl: the starter mask accessories keep their original names when the starters change.

## Publishing a build

Pushing a tag `v<version>` (the version of `Directory.Build.props`) makes GitHub Actions build the Windows archive and
publish it in the releases, with the text of [docs/RELEASE_NOTES.md](docs/RELEASE_NOTES.md).

To build it yourself, `tools/publish.ps1` creates `dist/PokeDsStudio-<version>-<runtime>` and a `.zip` archive next to it. Both programs are
self-contained, so .NET does not need to be installed:

- `PokeDsStudio.exe`: the application;
- `pokeds.exe`: the command-line tool.

```powershell
.\tools\publish.ps1                      # 64-bit Windows
.\tools\publish.ps1 -Runtime linux-x64   # or osx-arm64, win-arm64… (not tested)
```

The first start takes a few more seconds, because the executable unpacks itself.

## Building from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet build
dotnet test
dotnet run --project src/PokeDsStudio.App                        # graphical interface
dotnet run --project src/PokeDsStudio.Cli -- info my_rom.nds     # command line
```

```
src/PokeDsStudio.Nds         Nintendo DS formats: ROM, NitroFS, NARC, LZ10/LZ11/BLZ, NCGR/NCLR
src/PokeDsStudio.Core        Pokémon logic: game detection, texts, stats, sprites, randomizer…
src/PokeDsStudio.Automation  C# scripts: compiler, members given to the scripts, examples
src/PokeDsStudio.App         Graphical interface (Avalonia)
src/PokeDsStudio.Cli         "pokeds" command-line tool
tests/                       Tests (xUnit)
tools/Screenshots            Captures the UI tabs without opening a window (Avalonia headless)
tools/emu.ps1                Drives melonDS in the background
docs/ROADMAP.md         Full roadmap
```

### Tests on real ROMs

These tests run only if `POKEDS_ROM_DIR` points to a folder that contains `diamond.nds`, `pearl.nds`, `platinum.nds`,
`heartgold.nds`, `soulsilver.nds`, `black.nds`, `white.nds`, `black2.nds` or `white2.nds`. Missing files are skipped.
ROMs must never be added to the repository.

To keep the computer usable, tests run one at a time and only one game per family is tested by default (diamond,
heartgold, black, black2). This takes about 2 GB of memory and 3 to 4 minutes. `tools/test.ps1` runs them at low priority:

```powershell
$env:POKEDS_ROM_DIR = "C:\path\to\my\roms"
.\tools\test.ps1                  # one game per family
.\tools\test.ps1 -Roms diamond    # a single ROM (the lightest)
.\tools\test.ps1 -Roms all        # every ROM of the folder
.\tools\test.ps1 -Filter Music    # only some tests
.\tools\test.ps1 -NoRoms          # tests without a ROM (a few seconds)
```

With `dotnet test`, set `POKEDS_TEST_ROMS` to `all` or to a list such as `diamond,white`.

### UI screenshots and scenario

```bash
dotnet run --project tools/Screenshots -- my_rom.nds output_folder   # one PNG per tab, no window
```

`POKEDS_THEME=Dark` (or `Light`) selects the theme without changing your preferences. With `POKEDS_SCENARIO=1`, the same
tool plays a full scenario in the UI (open, edit, undo/redo, randomize, save the project, reopen, export) and fails on
any unexpected result.

### In-game tests

`tools/emu.ps1` (Windows) drives [melonDS](https://melonds.kuribo64.net/) without disturbing the user: its window stays
off-screen, keys are sent as window messages and screenshots are taken with `PrintWindow`. The keys must be configured
in melonDS first (A = X, B = Z, Start = Enter, Select = Backspace, arrow keys for the D-pad).

```powershell
$env:POKEDS_MELONDS = "C:\path\to\melonDS.exe"
.\tools\emu.ps1 -Action start -Rom my_modified_rom.nds -Wait 8000          # milliseconds
.\tools\emu.ps1 -Action keys -Keys "ENTER*4@2000,X@2500" -Out capture.png  # key#hold_ms*repeat@delay_ms
.\tools\emu.ps1 -Action keys -Keys "UP#260*6@300"                          # 6 steps up
.\tools\emu.ps1 -Action stop
```

Several emulators can run at the same time: give each one an id (`$env:POKEDS_EMU_ID = "test1"`), and
`start`/`keys`/`stop` only affect that one (`stopall` stops them all). The `[Instance1]`… sections of `melonDS.toml` need
the same keys as `[Instance0]`.

## Command-line tool

```
pokeds info    <rom.nds>                     ROM information, detected game, missing expected files
pokeds ls      <rom.nds> [folder]            File tree
pokeds extract <rom.nds> <path> <output>     Extracts a file (a NARC is unpacked)
pokeds text    <rom.nds> <bank> [--story]    Prints a text bank
pokeds pokemon <rom.nds>                     Lists the Pokémon and their stats
pokeds verify  <rom.nds>                     Checks that the whole ROM is read and written back faithfully
pokeds rebuild <rom.nds> <output.nds>        Rebuilds the ROM without any change
pokeds validate <rom.nds|project.pdsproj>    Checks the data (exit code 3 if there are errors)
pokeds report   <rom.nds|project.pdsproj> <output.html>                Illustrated HTML report
pokeds project-build <project.pdsproj> <output.nds> [source-rom.nds]   Builds the ROM of a project
pokeds run <script.csx> <rom.nds|project.pdsproj> <output.nds|output.pdsproj> [arguments…]   Runs a C# script
pokeds transfer <project.pdsproj> <rom.nds> <output.nds|output.pdsproj> [--no-texts]
                                             Applies a project to another version of the game (exit code 3 if
                                             something must be redone by hand)
pokeds randomize <rom.nds> <output.nds> [--settings settings.json | --code PDS1-… | --preset Name] [--seed N] [--count N]
pokeds patch-create <original.nds> <modified.nds> <patch.bps>
pokeds patch-apply  <original.nds> <patch.bps> <output.nds>
pokeds text-search <rom.nds> <text>
pokeds text-export <rom.nds> <texts.csv>
pokeds text-import <rom.nds> <texts.csv> <output.nds>
```

Run `verify` first on a new ROM: it rebuilds the ROM, rewrites every archive, encodes every text and Pokémon entry
again, and reports any difference.

Example of `settings.json` (missing options keep their default value):

```json
{ "Seed": 1234, "BaseStats": "RandomKeepTotal", "Types": "Random", "Evolutions": "RandomSimilarStrength",
  "Movesets": "PreferSameType", "TmMoves": "Random", "TrainerPokemon": "KeepTypeTheme",
  "TrainerLevelPercent": 120, "WildPokemon": "AreaOneToOne", "MinimumCatchRate": 100 }
```

## Text syntax

| Syntax | Meaning |
|---|---|
| `\n` | line break |
| `\r` | wait for a button press, then scroll |
| `\f` | new dialogue box |
| `{0100:0000,0001}` | game command (variable, color…): id and parameters in hexadecimal |
| `\x01DE` | raw character code |
| `\\`, `\{`, `\}` | literal characters |

## Contributing

- Commit messages follow [Conventional Commits](https://www.conventionalcommits.org/).
- Commit messages, code comments and documentation are written in English.
- The C# conventions are defined in [.editorconfig](.editorconfig) and checked by every build: Allman braces
  wherever the language allows them (block bodies instead of `=>` members, braced `case` sections, `using` blocks; only
  lambdas and `switch` expressions stay short), one statement per line, explicit types unless the type is obvious, `_field` and `s_staticField`, `Async`
  suffix, and Boolean names such as `IsValid`, `HasItems` or `ShouldContinue`. Public members of `Nds` and `Core` have an
  XML documentation comment.
- Run `dotnet format` before committing. CI rejects any warning or formatting difference.
- Never commit ROMs, save files or assets extracted from the games.

## Credits

- [Universal Pokémon Randomizer ZX](https://github.com/Ajarmar/universal-pokemon-randomizer-zx) (GPL-3.0): inspiration
  for the randomizer, trainer lists, move and stat update lists, and the double battle code patch.
- [pret/pokeplatinum](https://github.com/pret/pokeplatinum) and [pret/pokeheartgold](https://github.com/pret/pokeheartgold):
  reference for the sprite encryption and several Gen 4 data structures.

The tables of script commands were deduced from the code of the games for this project: every command was run in a
processor emulator to see which parameters it reads.

## License

PokeDsStudio is distributed under the [GNU General Public License v3.0](LICENSE).

This is an unofficial fan project. It is not affiliated with or endorsed by Nintendo, Creatures Inc., GAME FREAK inc. or
The Pokémon Company. Pokémon and the names of its characters are trademarks of their respective owners.
