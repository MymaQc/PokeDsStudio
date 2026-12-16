# Roadmap

Goal: make **everything that can be edited** in the Pokémon DS games editable (Gen 4: Diamond, Pearl, Platinum,
HeartGold, SoulSilver; Gen 5: Black, White, Black 2, White 2), both by hand (editors) **and** automatically
(randomizer), from the ROM provided by the user, then build a playable ROM.

Legend: ✅ done · 🚧 in progress · ⬜ to do · 💡 idea that goes beyond Universal Pokémon Randomizer ZX (UPR ZX)

---

## Phase 0: foundations ✅

| Item | Status |
|---|---|
| NDS ROM reading/writing (header, ARM9/ARM7, overlays, FNT/FAT, banner, DSi area) | ✅ |
| NARC archives (reading/writing) | ✅ |
| LZ10, LZ11 and BLZ compression (ARM9/overlays, compression that is safe in place) | ✅ |
| ARM9 and overlay decompression | ✅ |
| Detection of the 9 games and of the language (JP, EN, FR, DE, IT, ES, KR) | ✅ |
| Gen 4 texts (encryption and character table) and Gen 5 texts (encrypted UTF-16) | ✅ |
| NCGR/NCLR graphics, Gen 4 (decryption) and Gen 5 (96x96 OAM blocks) Pokémon sprites | ✅ |
| `pokeds` command-line tool (info, ls, extract, text, pokemon, verify, rebuild, randomize, validate, report, project-build, patch-create/apply, text-search/export/import) | ✅ |
| Avalonia UI with 25 tabs: home, Pokémon, texts, evolutions and learnsets, trainers, encounters, maps, areas, event scripts, special places, moves, TMs/HMs, items, found items, shops, static Pokémon, trades, tutors, battle facilities, type chart, tweaks, randomizer, music, comparison, files | ✅ |
| Light / dark / same-as-Windows theme (stored in `%APPDATA%\PokeDsStudio\preferences.json`) | ✅ |
| UI screenshots without a window (`tools/Screenshots`, Avalonia headless) | ✅ |
| **Validation on real ROMs** (US/EU versions): the nine games | ✅ `verify` is 100% faithful, sprites OK, automated tests (`POKEDS_ROM_DIR`) |
| Rebuilt ROMs start in an emulator | ✅ Diamond, Platinum, HeartGold, Black, Black 2 and White 2 start in melonDS and show the modified texts (`tools/emu.ps1`); fully randomized ROMs (rewritten ARM9) were played up to the start of a new game |
| In-game tests up to the starter selection | ✅ Black: selection screen (large sprite, silhouettes, type text), starter received, rival, first battle · Black 2: up to Aspertia City, selection screen not reached (its resources are identical to Black's, byte for byte) |
| Automated UI tests | ✅ full scenario without a window (`POKEDS_SCENARIO=1`): open, edit, undo/redo, randomize the project, save, reopen, validate, export |
| Non-English versions (FR, JP…): text bank indexes | ⬜ to be validated |
| **Published build**: self-contained `PokeDsStudio.exe` and `pokeds.exe`, icon, version number (`tools/publish.ps1` → `dist/`) | ✅ checked on Windows x64; Linux/macOS possible but not tested |

## Phase 1: data editors 🚧

### Pokémon
- ✅ Base stats, types, Abilities (and Hidden Ability in Gen 5), held items, catch rate, experience curve, gender, hatching
- ✅ Level-up moves
- ✅ Evolutions (method, parameter, target species; Gen 4 and Gen 5 codes)
- ✅ TM/HM compatibility · ✅ move tutors (moves and compatibility)
- ✅ Egg moves (the DP table is 100% full; the editor shows the remaining space)
- ✅ Pokédex: height, weight, category, description (feet/pounds texts rewritten, sort lists recomputed)
- ✅ Gen 4/5 sprites, normal and shiny, front and back · ✅ Pokémon icons
- ✅ PNG import/export of a sprite
- ✅ Animated preview of Gen 5 sprites, animated sheet as PNG; an imported image also replaces the battle animation (checked in game on Black 2)
- ✅ Comparison of 3 Pokémon side by side (stat chart, types, weaknesses, Abilities)

### Moves
- ✅ Power, accuracy, PP, type, category, priority, effect, target, flags, Gen 5 fields (critical hits, number of hits, recoil…) and Gen 4 contest data
- ✅ Names and descriptions (the uppercase copy is kept up to date)

### Trainers
- ✅ Team (species, level, item, moves, IVs/"difficulty"), class, name, trainer items, AI, battle type, trainer sprites
- ✅ Visual preview of the team · ✅ "out of progression" warning (trainer too strong or too weak compared with the neighboring Gym Leaders)
- ✅ PNG sprites: front (classes) and back (heroes, partners), checked in game on Diamond, HeartGold and Black 2
- ✅ Difficulty curve: trainer levels throughout the adventure, adjustable (trainer tab and randomizer)

### Wild encounters
- ✅ Grass (morning/day/night), Poké Radar, dual-slot mode (DPPt), radio and swarms (HGSS), Surf, fishing, Rock Smash, dark grass/rippling water/shadows (Gen 5), seasons (Gen 5)
- ✅ Tables named by area (route/city name read from the game texts)

### Items and shops
- ✅ Item data (price, effect, pocket, Natural Gift, Fling…), Gen 4 and Gen 5 icons · ✅ items on the ground (scripts) · ✅ hidden items · ✅ Pickup items (battle overlay, 9 games)
- ✅ Gen 4 and Gen 5 shops (B2W2: archives a/2/8/2 and a/2/8/3, 1 to 19 items per shop; checked in game on Black 2)

### World and events
- ✅ Gen 4 and Gen 5 starters (scripts), presentation texts (name, type, category) and Gen 5 selection screen (large sprite and palettes) · ✅ linked rival Pokémon
- ✅ Static/legendary Pokémon (scripted battles) and gift Pokémon (script disassembler, 5 command tables) · ✅ gift Eggs · ✅ roaming Pokémon (checked in memory on Diamond and HeartGold)
- ✅ In-game trades (requested/given species, nickname, original trainer, IVs, item)
- ✅ Texts: global search and replace, CSV export/import for translation
- ✅ Event scripts: full editor (commands, jumps, movements, texts) and 8 ready-made events, played in game in the 5 version groups · 🚧 names of the less common commands
- ✅ Area music (Gen 4 headers in the ARM9, Gen 5 in a/0/1/2) · ✅ battle music
- ✅ Maps (top view; NPCs, items, signposts and warps can be moved, added and deleted; two-way passages can be created)
- ✅ Weather, battle background and location names; League and Distortion World backgrounds usable anywhere (the game froze in ordinary battles: fixed, checked in game on Platinum and HeartGold)
- ✅ Type chart (effectiveness; the secondary copies of DP and B2W2 are kept up to date; Gen 4 is limited to 110 combinations other than ×1; checked in game on Diamond and Black)

## Phase 2: randomizer (inspired by UPR ZX) 🚧

Every option is **reproducible** from a seed and a settings file that can be shared.

### Pokémon traits
- ✅ Base stats: unchanged / shuffled / random with the same total, following evolutions
- ✅ Update of the stats to the values of Gen 6, 7 or 9
- ✅ Types: random, following evolutions, percentage of dual types
- ✅ Abilities: random, following evolutions, ban of Wonder Guard, trapping or negative Abilities
- ✅ Evolutions: random, similar stats, never weaker, no loops or legendaries · ✅ same type, at most 3 stages, maximum evolution level · ✅ "everyone evolves"
- ✅ Impossible evolutions made possible (trade → level 37 / held item day and night, Karrablast/Shelmet, places missing from HGSS) · ✅ easier evolutions, no time-based evolutions

### Starters, static Pokémon and trades
- ✅ Custom / random / random 3-stage starters, Gen 4 and Gen 5 (checked in game on Black)
- ✅ Static Pokémon: legendary ↔ legendary, similar stats, level percentage
- ✅ In-game trades: random (given, or requested and given), nicknames, original trainers, IVs, items

### Moves and learnsets
- ✅ Random power, accuracy, PP, types and categories (multi-hit moves, OHKO moves and moves that never miss are handled)
- ✅ Update of the moves to Gen 6 to 9 (UPR ZX lists, cumulative)
- ✅ Learnsets: random, same type preferred, guaranteed damaging move at the start · ✅ Metronome only, sorted by power, ban of broken moves, percentage of damaging moves

### Trainers
- ✅ Random Pokémon, type themes (from the original single-type teams), similar strength, recomputed moves
- ✅ Level percentage · ✅ the rival gets the line of the matching starter · ✅ fully evolved from a given level
- ✅ Extra Pokémon (regular / important trainers) · ✅ double battles (UPR ZX patch) · ✅ random held items
- ✅ Shuffled trainer names and classes (important characters optional)
- ✅ Battle Tower / Battle Subway: random Pokémon (legal moves, original items, no duplicates per trainer) · ✅ Pokémon set editor
- ✅ Expert AI for all trainers (basic, evaluation and expert flags; BW tutorials unchanged)

### Wild encounters
- ✅ Random, one-to-one by area, global one-to-one · ✅ "catch 'em all" (every species can be found: 100% in Gen 4 and Gen 5 on the tested ROMs)
- ✅ Similar strength, no legendaries, level percentage, minimum catch rate · ✅ type-themed areas · ✅ random or added held items · ✅ special places (Headbutt, Safari Zone, Bug-Catching Contest, Pokéwalker, fossils)

### TMs/HMs, tutors, items
- ✅ Random TMs (HMs are never changed), random / type-based / full compatibility (HMs kept)
- ✅ Random tutors (field moves optionally kept) and compatibility
- ✅ Random or shuffled items on the ground (TMs optionally kept), random shops, random held items · ✅ Pickup items

### Miscellaneous tweaks
- ✅ Shiny rate (1 in 8192 → 1 in 8; Black at 1 in 8 was played up to the first battle)
- ✅ Instant text, National Pokédex from the start (Gen 4, checked in game on Diamond; text also on HeartGold) · ✅ Gen 5 (automated tests)
- ✅ Experience speed ×0.5 to ×4 (recomputed growth curves, all games; ×4 checked in game on Diamond and Black)
- ✅ Level caps by badge (all games; 9 caps, 17 in HGSS; checked in game on Diamond and Black)
- ✅ Starting items and frequent Pokérus (items checked in game on HeartGold)
- ✅ Running indoors: already possible in every game (checked in game on Diamond)
- ✅ Reusable TMs (Gen 4, checked in game on Diamond) · ⬜ removal of the Day Care restrictions
- ✅ Random Hidden Grottoes (B2W2, 20 grottoes × 2 versions; items unchanged)

### Outputs
- ✅ Markdown randomization log (`.log.md`) · ✅ illustrated HTML report (sprites, starters, trainers, encounters)
- ✅ **BPS patch** export (UI and command line), patch application (command line)
- ✅ Batch randomization (N ROMs at once, derived seeds; UI and `--count` on the command line)

## Phase 3: beyond UPR ZX

- ✅ **Projects** (`.pdsproj`): only the differences with the original ROM are stored (the SHA-1 of the ROM is checked), notes, randomizer settings; history with undo/redo (50 steps, Ctrl+Z / Ctrl+Y); a project can be randomized while keeping the manual changes
- ✅ **Presets**: discovery, random adventure, Nuzlocke, hard, total chaos, monotype, Gen 1 Pokémon only · ✅ allowed species (generations, single type)
- ✅ **Shiny rate** · ✅ **experience multiplier** · ✅ Pokérus, starting items
- ✅ **Level caps** by badge (tweaks, randomizer, Nuzlocke preset)
- ✅ **Comparison** between the original ROM and the project (Markdown export)
- ✅ **Validation** before export: out-of-range values, broken or looping evolutions, names that are too long, Pokémon that cannot be obtained… · ✅ dialogue lines too wide for the text box
- ✅ **Text preview** with the game font (Gen 4: 216 px per line, Gen 5: 240 px)
- ✅ **C# scripts**: automate changes ("Automatisation" tab and `pokeds run`), see [AUTOMATION.md](AUTOMATION.md)
- ✅ **Sharing** of settings: `PDS1-…` code (seed and options) and JSON file
- ✅ Direct start of the emulator after export (F5, test ROM in %TEMP%)

## Phase 4: ideas found while exploring the ROMs

Systems found in the game files that go beyond what UPR ZX offers.

### Common to Gen 4 (DPPt / HGSS)
- ✅ **Experience curves** (`growtbl.narc`): experience speed ×0.5 to ×4
- ✅ **Trainer AI**: overall skill and behaviors (the programs of `tr_ai_seq.narc`), for one trainer, a class or everyone (checked in game on Diamond); also in Gen 5
- ✅ Trainer sprites: display and PNG replacement (front and back)
- ✅ **Battle Tower** (`btdpm`, `btdtr`): Pokémon sets (editor and randomizer) · 💡 Battle Frontier (Platinum/HGSS), editable trainers
- ✅ **In-game trades** and **gift Eggs**
- ✅ **Berry data** and DP **Berry trees** (automated tests) · 💡 **Poffins/Contests** (`contest_data`)
- ✅ Area and battle **music** (editor and randomizer)
- ✅ **Battle backgrounds**, **weather by area**, **location names** · 💡 background images (`batt_bg`)
- ✅ **Underground** (DP: chance of each wall item), **Game Corner** prizes (DP and HGSS, checked in game), **fossils** (DP, HGSS) · 💡 traps, slot machines (`slot.narc`)
- ✅ Pokédex height/weight and descriptions · 💡 footprints (`pokefoot`)
- ✅ **Maps** (`land_data`, `map_matrix`, events): top view, movable NPCs, items, signposts, warps and triggers, link to the encounters, adding/deleting · 💡 3D model

### HeartGold / SoulSilver only
- ✅ **Pokéwalker**: courses, Pokémon and items (cannot be tested in the emulator)
- ✅ **Headbutt trees**, **Bug-Catching Contest**, **Safari Zone** (decorations and Pokémon), checked in game on HeartGold
- ✅ **Pokéathlon** shop (checked in game on HeartGold) · ✅ **Apricorns** and Kurt's Poké Balls (automated tests)
- ✅ Gym Leader **rematches** (Dojo), second visit to the League and Red's team: ordinary trainers, now with their place and a filter

### Gen 5 only (BW, B2W2)
- ✅ **Seasons**: wild encounters by season
- ✅ **Hidden Grottoes** (B2W2, randomizer and comparison) and **rustling grass, rippling water and shadows**
- ✅ **Challenge Mode / Easy Mode** (B2W2): available from the start or forced, adjustable level gap by area (checked in game on Black 2)
- ✅ **Pokémon World Tournament**, **Black Tower / White Treehollow** (B2W2) and **Battle Subway**: Pokémon sets (automated tests) · 💡 **Join Avenue**, **Pokémon Musical**, **Medals**
- ✅ **Rematch trainers** and post-League teams (ordinary trainers, same filter)
- ✅ **Animated sprites**: preview of the battle animation of Pokémon and trainers

### Cross-cutting tools
- ✅ **Reapplying to another version**: a project made on one version applied to another language or to the twin version (by identifier, not by offset), with a report. Verified between twin versions (Black → White also in game); not tried on a non-English ROM
- ✅ Built-in **file explorer** (NitroFS tree, NARC members, hex and image preview, undoable extract/replace)

---

## Technical principles

- **No game data is distributed**: sprites, texts and data are read from the user's ROM.
- The original ROM is **never modified**; a new file is always written.
- Bytes that are not understood are **kept as they are** (faithful round trip, which `pokeds verify` can check).
- Layers: `Nds` (generic DS formats) → `Core` (Pokémon logic, editors, randomizer) → `App` (Avalonia) / `Cli`.

## Still to be checked in game

These features pass the automated tests (the ROM is written, then read back), but their effect was not observed in the
emulator (as of 2026-12-15):

- Non-English versions: no ROM available, nothing was checked.
- Ordinary tournaments of the Pokémon World Tournament: they open late in the story.
- White Treehollow (the Black Tower, which uses the same data, was checked).
- Replaced sprites: the small menu portraits of Black / White are not changed by the import.
- Pokéwalker: cannot be tested in the emulator.
