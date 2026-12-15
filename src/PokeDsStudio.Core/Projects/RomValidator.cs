using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Statics;
using PokeDsStudio.Core.Text;
using PokeDsStudio.Core.Trades;
using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.Core.Projects;

/// <summary>Severity level of a validation issue.</summary>
public enum ValidationSeverity
{
    /// <summary>Information (e.g. unobtainable Pokémon): nothing abnormal in itself.</summary>
    Info,
    /// <summary>Needs checking: the game will work, but probably not as intended.</summary>
    Warning,
    /// <summary>Risk of a crash or a freeze in game.</summary>
    Error,
}

/// <summary>Problem or piece of information found when validating a ROM before export.</summary>
public sealed record ValidationIssue(ValidationSeverity Severity, string Module, string Message)
{
    /// <summary>Symbol representing the severity of the issue.</summary>
    public string Icon
    {
        get
        {
            return Severity switch
            {
                ValidationSeverity.Error => "⛔",
                ValidationSeverity.Warning => "⚠",
                _ => "ℹ",
            };
        }
    }

    /// <inheritdoc />
    public override string ToString()
    {
        return $"{Icon} {Module} : {Message}";
    }
}

/// <summary>
/// Checks before export: out-of-range values that would crash the game, inconsistencies
/// (evolution loops, Pokémon with no moves…) and useful information (unobtainable Pokémon).
/// Each module is checked separately: an unreadable module does not prevent the others.
/// </summary>
public static class RomValidator
{
    /// <summary>Maximum length of a Pokémon name in Gen 4/5.</summary>
    public const int MaxPokemonNameLength = 10;

    /// <summary>Maximum number of items cited in a message (the rest is summarized).</summary>
    private const int MaxListed = 8;

    /// <summary>Checks every module of the project and returns the issues found.</summary>
    public static List<ValidationIssue> Validate(RomProject p)
    {
        var issues = new List<ValidationIssue>();
        int species = GameFiles.SpeciesCount(p.Game);
        int moves = p.Game.Generation == 4 ? 467 : 559;
        string Name(int s)
        {
            return s >= 0 && s < p.PokemonNames.Count ? p.PokemonNames[s] : $"#{s}";
        }

        bool ValidSpecies(int s)
        {
            return s >= 1 && s <= species;
        }

        void Run(string module, Action check)
        {
            try
            {
                check();
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or KeyNotFoundException
                or FileNotFoundException or IndexOutOfRangeException or ArgumentException)
            {
                issues.Add(new(ValidationSeverity.Info, module, $"vérification impossible ({ex.Message})."));
            }
        }

        void Add(ValidationSeverity sev, string module, string what, IReadOnlyCollection<string> items)
        {
            if (items.Count == 0)
            {
                return;
            }

            string list = string.Join(", ", items.Take(MaxListed)) + (items.Count > MaxListed ? $"… (+{items.Count - MaxListed})" : "");
            issues.Add(new(sev, module, $"{what} : {list}"));
        }

        // --- Names
        // --- Dialogues too wide for the text box (measured with the game's font).
        // No original dialogue exceeds it: an alert therefore necessarily comes from a modified text.
        Run("Textes", () =>
        {
            if (Text.GameFont.Load(p) is not { } font)
            {
                return;
            }

            var overflows = new List<string>();
            foreach (GameFile file in new[] { GameFile.TextSystem, GameFile.TextStory })
            {
                if (!p.Has(file))
                {
                    continue;
                }

                int banks = p.GetNarc(file).Count;
                for (int b = 0; b < banks; b++)
                {
                    Text.TextBank bank;
                    try
                    {
                        bank = p.GetText(b, file);
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    foreach (TextOverflow o in font.FindOverflows(bank))
                    {
                        string line = bank[o.Line];
                        if (file == GameFile.TextStory || line.Contains(@"\r") || line.Contains(@"\f"))
                        {
                            overflows.Add($"{(file == GameFile.TextStory ? "dialogues" : "textes")} banque {b} ligne {o.Line} ({o.Width} px)");
                        }
                    }
                }
            }

            Add(ValidationSeverity.Warning, "Textes",
                $"lignes de dialogue plus larges que la boîte de texte ({font.MaxLineWidth} px) : elles déborderont à l'écran", overflows.Distinct().ToList());
        });

        Run("Noms", () =>
        {
            var tooLong = Enumerable.Range(1, Math.Min(species, p.PokemonNames.Count - 1))
                .Where(s => p.PokemonNames[s].Length > MaxPokemonNameLength)
                .Select(s => $"« {p.PokemonNames[s]} »").ToList();
            Add(ValidationSeverity.Warning, "Noms", $"noms de Pokémon de plus de {MaxPokemonNameLength} caractères (risque d'affichage tronqué)", tooLong);
        });

        // --- Evolutions
        List<EvolutionSet>? evolutions = null;
        Run("Évolutions", () =>
        {
            evolutions = p.LoadEvolutions();
            var bad = new List<string>();
            var self = new List<string>();
            var trade = new List<string>();
            foreach (EvolutionSet set in evolutions.Where(e => ValidSpecies(e.Index)))
            {
                foreach (Evolution e in set.Evolutions)
                {
                    if (!ValidSpecies(e.Target))
                    {
                        bad.Add($"{Name(set.Index)} → #{e.Target}");
                    }
                    else if (e.Target == set.Index)
                    {
                        self.Add(Name(set.Index));
                    }

                    EvolutionMethod method = set.MethodOf(e);
                    if (method is EvolutionMethod.Trade or EvolutionMethod.TradeItem or EvolutionMethod.TradeSpecies)
                    {
                        trade.Add($"{Name(set.Index)} → {Name(e.Target)}");
                    }
                }
            }

            Add(ValidationSeverity.Error, "Évolutions", "évolution vers une espèce inexistante", bad);
            Add(ValidationSeverity.Warning, "Évolutions", "Pokémon qui évoluent en eux-mêmes", self);

            // Loops: A → … → A.
            var next = evolutions.Where(e => ValidSpecies(e.Index))
                .ToDictionary(e => e.Index, e => e.Evolutions.Select(x => x.Target).Where(ValidSpecies).ToList());
            var loops = new List<string>();
            foreach (int start in next.Keys)
            {
                var seen = new HashSet<int>();
                var stack = new Stack<int>(next[start].Where(x => x != start)); // self-evolution already reported
                while (stack.Count > 0)
                {
                    int s = stack.Pop();
                    if (s == start)
                    {
                        loops.Add(Name(start));
                        break;
                    }

                    if (seen.Add(s) && next.TryGetValue(s, out List<int>? n))
                    {
                        foreach (int t in n)
                        {
                            stack.Push(t);
                        }
                    }
                }
            }

            Add(ValidationSeverity.Warning, "Évolutions", "chaînes d'évolution en boucle", loops);
            Add(ValidationSeverity.Info, "Évolutions",
                "évolutions par échange (impossibles en jouant seul ; l'option du randomizer « évolutions impossibles » les remplace)", trade);
        });

        // --- Learned moves
        Run("Attaques apprises", () =>
        {
            if (!p.Has(GameFile.Learnsets))
            {
                return;
            }

            var empty = new List<string>();
            var bad = new List<string>();
            foreach (Learnset l in p.LoadLearnsets().Where(l => ValidSpecies(l.Index)))
            {
                if (l.Entries.Count == 0)
                {
                    empty.Add(Name(l.Index));
                }

                foreach (LearnsetEntry e in l.Entries.Where(e => e.Move < 1 || e.Move > moves || e.Level < 1 || e.Level > 100))
                {
                    bad.Add($"{Name(l.Index)} (attaque #{e.Move}, N{e.Level})");
                }
            }

            Add(ValidationSeverity.Error, "Attaques apprises", "Pokémon sans aucune attaque (combat impossible)", empty);
            Add(ValidationSeverity.Error, "Attaques apprises", "attaques ou niveaux hors limites", bad);
        });

        // --- Trainers
        Run("Dresseurs", () =>
        {
            if (!p.Has(GameFile.TrainerData))
            {
                return;
            }

            var bad = new List<string>();
            foreach (Trainer t in p.LoadTrainers())
            {
                foreach (TrainerPokemon m in t.Team)
                {
                    if (!ValidSpecies(m.Species))
                    {
                        bad.Add($"#{t.Index} (espèce #{m.Species})");
                    }
                    else if (m.Level < 1 || m.Level > 100)
                    {
                        bad.Add($"#{t.Index} ({Name(m.Species)} N{m.Level})");
                    }
                    else if (t.HasMoves && m.Moves.Any(x => x > moves))
                    {
                        bad.Add($"#{t.Index} ({Name(m.Species)} : attaque inexistante)");
                    }
                }
            }

            Add(ValidationSeverity.Error, "Dresseurs", "Pokémon de dresseurs invalides", bad);
        });

        // --- Encounters
        HashSet<int> wild = [];
        Run("Rencontres", () =>
        {
            if (!p.Has(GameFile.WildEncounters))
            {
                return;
            }

            var bad = new List<string>();
            var levels = new List<string>();
            foreach (EncounterZone zone in p.LoadEncounters(shouldIncludeLocationNames: true).Where(z => z.HasEncounters))
            {
                foreach (EncounterSlot slot in zone.AllSlots)
                {
                    if (slot.Species == 0)
                    {
                        continue;
                    }

                    if (!ValidSpecies(slot.Species))
                    {
                        bad.Add($"{zone.DisplayName} (espèce #{slot.Species})");
                    }
                    else
                    {
                        wild.Add(slot.Species);
                    }

                    if (slot.HasLevels && (slot.MinLevel < 1 || slot.MaxLevel > 100))
                    {
                        bad.Add($"{zone.DisplayName} (N{slot.MinLevel}-{slot.MaxLevel})");
                    }
                    else if (slot.HasLevels && slot.MinLevel > slot.MaxLevel)
                    {
                        levels.Add($"{zone.DisplayName} ({Name(slot.Species)} N{slot.MinLevel}-{slot.MaxLevel})");
                    }
                }
            }

            Add(ValidationSeverity.Error, "Rencontres", "rencontres invalides", bad.Distinct().ToList());
            Add(ValidationSeverity.Warning, "Rencontres", "niveau minimum supérieur au maximum", levels.Distinct().ToList());
        });

        // --- Catch rates
        Run("Pokémon", () =>
        {
            List<PokemonPersonal> personal = p.LoadPersonal();
            var uncatchable = wild.Where(s => s < personal.Count && personal[s].CatchRate == 0).Select(Name).ToList();
            Add(ValidationSeverity.Warning, "Pokémon", "Pokémon sauvages impossibles à capturer (taux de capture 0)", uncatchable);
        });

        // --- Static Pokémon and trades
        HashSet<int> gifts = [];
        Run("Pokémon fixes", () =>
        {
            if (!StaticEncounterData.IsSupported(p))
            {
                return;
            }

            var bad = new List<string>();
            foreach (StaticEncounter e in p.LoadStaticEncounters())
            {
                if (!ValidSpecies(e.Species))
                {
                    bad.Add($"{e.Location} (espèce #{e.Species})");
                }
                else
                {
                    gifts.Add(e.Species);
                }

                if (e.HasLevel && (e.Level < 1 || e.Level > 100))
                {
                    bad.Add($"{e.Location} ({Name(e.Species)} N{e.Level})");
                }
            }

            Add(ValidationSeverity.Error, "Pokémon fixes", "Pokémon fixes invalides", bad);
        });
        Run("Échanges", () =>
        {
            if (!p.HasTrades())
            {
                return;
            }

            var bad = new List<string>();
            foreach (InGameTrade t in p.LoadTrades())
            {
                if (!ValidSpecies(t.GivenSpecies) || !ValidSpecies(t.RequestedSpecies))
                {
                    bad.Add($"échange #{t.Index}");
                }
                else
                {
                    gifts.Add(t.GivenSpecies);
                }
            }

            Add(ValidationSeverity.Error, "Échanges", "échanges avec une espèce inexistante", bad);
        });
        Run("Starters", () =>
        {
            if (Starters.Load(p) is { } st)
            {
                var bad = st.Where(s => !ValidSpecies(s)).Select(s => $"#{s}").ToList();
                Add(ValidationSeverity.Error, "Starters", "starters invalides", bad);
                gifts.UnionWith(st.Where(ValidSpecies));
            }
        });

        // --- Unobtainable Pokémon (approximation: capture, gifts, trades, then evolutions and breeding)
        if (evolutions is not null && wild.Count > 0)
        {
            var obtainable = new HashSet<int>(wild.Concat(gifts));
            var parents = new Dictionary<int, List<int>>();
            foreach (EvolutionSet set in evolutions.Where(e => ValidSpecies(e.Index)))
            {
                foreach (Evolution e in set.Evolutions.Where(e => ValidSpecies(e.Target)))
                {
                    (parents.TryGetValue(e.Target, out List<int>? l) ? l : parents[e.Target] = []).Add(set.Index);
                }
            }

            var children = evolutions.Where(e => ValidSpecies(e.Index))
                .ToDictionary(e => e.Index, e => e.Evolutions.Select(x => x.Target).Where(ValidSpecies).ToList());
            var queue = new Queue<int>(obtainable);
            while (queue.Count > 0)
            {
                int s = queue.Dequeue();
                IEnumerable<int> related = (children.TryGetValue(s, out List<int>? c) ? c : [])
                    .Concat(parents.TryGetValue(s, out List<int>? pa) ? pa : []);
                foreach (int r in related)
                {
                    if (obtainable.Add(r))
                    {
                        queue.Enqueue(r);
                    }
                }
            }

            var missing = Enumerable.Range(1, species).Where(s => !obtainable.Contains(s)).Select(Name).ToList();
            Add(ValidationSeverity.Info, "Pokédex",
                $"{missing.Count} espèce(s) introuvables en jeu (hors événements, Parc des Amis/Pokétransfert et échanges entre joueurs)", missing);
        }

        return [.. issues.OrderByDescending(i => i.Severity)];
    }
}
