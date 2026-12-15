using System.Net;
using System.Text;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Graphics;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Trainers;
using PokeDsStudio.Nds.Graphics;

namespace PokeDsStudio.Core.Reports;

/// <summary>Report content.</summary>
public sealed record RomReportOptions
{
    /// <summary>Title of the report, or null for a default title.</summary>
    public string? Title { get; init; }

    /// <summary>Free text shown at the top (e.g. the randomizer seed and share code).</summary>
    public string? Summary { get; init; }

    /// <summary>True if the report includes the starters.</summary>
    public bool HasStarters { get; init; } = true;

    /// <summary>True if the report includes the Pokémon.</summary>
    public bool HasPokemon { get; init; } = true;

    /// <summary>True if the report includes the trainers.</summary>
    public bool HasTrainers { get; init; } = true;

    /// <summary>True if the report includes the encounters.</summary>
    public bool HasEncounters { get; init; } = true;

    /// <summary>True if the report includes the TM/HM.</summary>
    public bool HasMachines { get; init; } = true;

    /// <summary>Text appended as an annex, as is (e.g. the randomizer's Markdown log).</summary>
    public string? Appendix { get; init; }
}

/// <summary>
/// Self-contained HTML report (a single file, PNG images embedded as base64) describing the state of a ROM:
/// starters, Pokémon (stats, types, Abilities, evolutions), trainers, encounters and TM/HM.
/// Serves as the randomizer's illustrated log and as an export from the UI. Each section is
/// optional, and an unreadable section is replaced by a message instead of making the report fail.
/// Icons are embedded only once (CSS classes) to keep the file small.
/// </summary>
public static class RomReport
{
    private static readonly string[] s_typeColors =
    [
        "#9FA19F", "#FF8000", "#81B9EF", "#9141CB", "#915121", "#AFA981", "#91A119", "#704170", "#60A1B8",
        "#E62829", "#2980EF", "#3FA129", "#FAC000", "#EF4179", "#3DCEF3", "#5060E1", "#624D4E",
    ];

    /// <summary>Builds the HTML report of the project and returns it as one string.</summary>
    public static string Generate(RomProject project, RomReportOptions? options = null)
    {
        options ??= new RomReportOptions();
        var ctx = new Context(project);
        var body = new StringBuilder();

        string title = options.Title ?? $"PokeDsStudio — {project.Game.DisplayName}";
        body.Append($"<h1>{H(title)}</h1>\n<p class=\"muted\">{H(project.Game.ToString())} · généré le {DateTime.Now:dd/MM/yyyy HH:mm}</p>\n");
        if (!string.IsNullOrWhiteSpace(options.Summary))
        {
            body.Append($"<pre class=\"summary\">{H(options.Summary)}</pre>\n");
        }

        var sections = new List<(string Id, string Title, Action<StringBuilder> Write)>();
        if (options.HasStarters && project.Game.Generation == 4)
        {
            sections.Add(("starters", "Starters", sb => WriteStarters(sb, ctx)));
        }

        if (options.HasPokemon && project.Has(GameFile.PokemonPersonal))
        {
            sections.Add(("pokemon", "Pokémon", sb => WritePokemon(sb, ctx)));
        }

        if (options.HasTrainers && project.Has(GameFile.TrainerData) && project.Has(GameFile.TrainerPokemon))
        {
            sections.Add(("dresseurs", "Dresseurs", sb => WriteTrainers(sb, ctx)));
        }

        if (options.HasEncounters && project.Has(GameFile.WildEncounters))
        {
            sections.Add(("rencontres", "Rencontres sauvages", sb => WriteEncounters(sb, ctx)));
        }

        if (options.HasMachines)
        {
            sections.Add(("ct", "CT / CS", sb => WriteMachines(sb, ctx)));
        }

        if (!string.IsNullOrWhiteSpace(options.Appendix))
        {
            sections.Add(("annexe", "Journal", sb => sb.Append($"<pre class=\"log\">{H(options.Appendix!)}</pre>\n")));
        }

        body.Append("<nav>");
        foreach ((string id, string t, Action<StringBuilder> _) in sections)
        {
            body.Append($"<a href=\"#{id}\">{H(t)}</a>");
        }

        body.Append("</nav>\n");

        foreach ((string id, string t, Action<StringBuilder> write) in sections)
        {
            body.Append($"<section id=\"{id}\"><h2>{H(t)}</h2>\n");
            try
            {
                write(body);
            }
            catch (Exception ex)
            {
                body.Append($"<p class=\"warn\">Section illisible : {H(ex.Message)}</p>\n");
            }

            body.Append("</section>\n");
        }

        var html = new StringBuilder();
        html.Append("<!DOCTYPE html>\n<html lang=\"fr\"><head><meta charset=\"utf-8\">");
        html.Append($"<title>{H(title)}</title><style>{Css}");
        html.Append(ctx.ImageCss);
        html.Append("</style></head><body>\n");
        html.Append(body);
        html.Append("</body></html>\n");
        return html.ToString();
    }

    // ------------------------------------------------------------------ Sections

    private static void WriteStarters(StringBuilder sb, Context ctx)
    {
        if (!Pokemon.Starters.IsSupported(ctx.Project) || Pokemon.Starters.Load(ctx.Project) is not { } starters)
        {
            sb.Append("<p class=\"muted\">Starters non détectés (déjà modifiés ou format inconnu).</p>\n");
            return;
        }

        sb.Append("<div class=\"cards\">");
        foreach (int s in starters)
        {
            sb.Append("<div class=\"card center\">");
            sb.Append(ctx.Sprite(s));
            sb.Append($"<div><b>{H(ctx.Name(s))}</b> <span class=\"muted\">#{s:D3}</span></div>");
            sb.Append($"<div>{ctx.Types(s)}</div></div>");
        }

        sb.Append("</div>\n");
    }

    private static void WritePokemon(StringBuilder sb, Context ctx)
    {
        var evolutions = new Dictionary<int, EvolutionSet>();
        if (ctx.Project.Has(GameFile.Evolutions))
        {
            foreach (EvolutionSet e in ctx.Project.LoadEvolutions())
            {
                evolutions[e.Index] = e;
            }
        }

        IReadOnlyList<string> abilities = ctx.Project.AbilityNames;
        bool isGen5 = ctx.Project.Game.Generation == 5;

        sb.Append("<table class=\"grid\"><thead><tr><th></th><th>#</th><th>Nom</th><th>Types</th>");
        sb.Append("<th>PV</th><th>Att</th><th>Déf</th><th>Vit</th><th>A.Spé</th><th>D.Spé</th><th>Total</th>");
        sb.Append("<th>Talents</th><th>Évolutions</th></tr></thead><tbody>\n");
        for (int s = 1; s <= ctx.SpeciesCount && s < ctx.Personal.Count; s++)
        {
            PokemonPersonal p = ctx.Personal[s];
            sb.Append($"<tr><td>{ctx.Icon(s)}</td><td class=\"muted\">{s:D3}</td><td>{H(ctx.Name(s))}</td><td>{ctx.Types(s)}</td>");
            foreach (byte b in p.BaseStats)
            {
                sb.Append($"<td class=\"num\">{b}</td>");
            }

            sb.Append($"<td class=\"num\"><b>{p.BaseStatTotal}</b></td>");
            IEnumerable<string> abil = p.Abilities.Take(isGen5 ? 3 : 2).Where(a => a != 0).Distinct()
                .Select((a, i) => (i == 2 ? "<i>" : "") + H(abilities.ElementAtOrDefault(a) ?? $"#{a}") + (i == 2 ? "</i>" : ""));
            sb.Append($"<td>{string.Join("<br>", abil)}</td><td>");
            if (evolutions.TryGetValue(s, out EvolutionSet? set))
            {
                foreach (Evolution e in set.Evolutions.Where(e => e.Target > 0 && e.Target <= ctx.SpeciesCount))
                {
                    EvolutionMethod method = set.MethodOf(e);
                    string param = method.ParameterKind() switch
                    {
                        EvolutionParameterKind.Level => $" {e.Parameter}",
                        EvolutionParameterKind.Item => $" ({ctx.Project.ItemNames.ElementAtOrDefault(e.Parameter)})",
                        EvolutionParameterKind.Move => $" ({ctx.Project.MoveNames.ElementAtOrDefault(e.Parameter)})",
                        EvolutionParameterKind.Species => $" ({ctx.Name(e.Parameter)})",
                        _ => "",
                    };
                    sb.Append($"<div class=\"evo\">{ctx.Icon(e.Target)} {H(ctx.Name(e.Target))} <span class=\"muted\">{H(method.Label() + param)}</span></div>");
                }
            }

            sb.Append("</td></tr>\n");
        }

        sb.Append("</tbody></table>\n");
    }

    private static void WriteTrainers(StringBuilder sb, Context ctx)
    {
        List<Trainer> trainers = ctx.Project.LoadTrainers();
        List<string> names = ctx.Project.TrainerNames().Lines;
        IReadOnlyList<string> classes = ctx.Project.TrainerClassNames();
        IReadOnlyList<string> items = ctx.Project.ItemNames;
        sb.Append("<div class=\"trainers\">\n");
        foreach (Trainer t in trainers.Where(t => t.Team.Count > 0))
        {
            // Gen 5: U+2486 U+2487 = "PK MN" glyphs of the game font.
            string cls = (classes.ElementAtOrDefault(t.Class) ?? $"Classe {t.Class}").Replace("\u2486\u2487", "PKMN");
            string name = names.ElementAtOrDefault(t.Index) ?? "";
            sb.Append($"<div class=\"card trainer\">{ctx.TrainerSprite(t.Class)}<div class=\"tbody\">");
            sb.Append($"<div><span class=\"muted\">#{t.Index}</span> <b>{H(cls)} {H(name)}</b>");
            if (t.BattleType != BattleType.Single)
            {
                sb.Append($" <span class=\"tag\">{H(t.BattleType.ToString())}</span>");
            }

            sb.Append("</div><div class=\"team\">");
            foreach (TrainerPokemon mon in t.Team)
            {
                var tip = new StringBuilder($"{ctx.Name(mon.Species)} N{mon.Level}");
                if (mon.HeldItem != 0)
                {
                    tip.Append($" @ {items.ElementAtOrDefault(mon.HeldItem)}");
                }

                if (t.HasMoves)
                {
                    tip.Append(" — " + string.Join(", ", mon.Moves.Where(m => m != 0).Select(m => ctx.Project.MoveNames.ElementAtOrDefault(m))));
                }

                sb.Append($"<span class=\"mon\" title=\"{H(tip.ToString())}\">{ctx.Icon(mon.Species)}<small>{mon.Level}</small></span>");
            }

            sb.Append("</div></div></div>\n");
        }

        sb.Append("</div>\n");
    }

    private static void WriteEncounters(StringBuilder sb, Context ctx)
    {
        List<EncounterZone> zones = ctx.Project.LoadEncounters();
        foreach (EncounterZone zone in zones.Where(z => z.HasEncounters))
        {
            sb.Append($"<details><summary><b>{H(zone.DisplayName)}</b> <span class=\"muted\">n°{zone.Index}</span> ");
            foreach (int sp in zone.AllSlots.Select(x => x.Species).Where(x => x > 0).Distinct().Take(14))
            {
                sb.Append(ctx.Icon(sp));
            }

            sb.Append("</summary>");
            foreach (EncounterTable table in zone.Tables)
            {
                if (zone.Tables.Count > 1)
                {
                    sb.Append($"<h4>{H(table.Name)}</h4>");
                }

                foreach (EncounterSection section in table.Sections.Where(s => !s.IsEmpty))
                {
                    sb.Append($"<div class=\"enc\"><span class=\"sec\">{H(section.Name)}</span>");
                    foreach (EncounterSlot slot in section.Slots.Where(x => x.Species > 0))
                    {
                        string lv = !slot.HasLevels ? "" : slot.HasLevelRange && slot.MinLevel != slot.MaxLevel
                            ? $"{slot.MinLevel}-{slot.MaxLevel}" : $"{slot.MinLevel}";
                        string pct = slot.Percent > 0 ? $" {slot.Percent} %" : "";
                        sb.Append($"<span class=\"mon\" title=\"{H(ctx.Name(slot.Species))}{(lv.Length > 0 ? " N" + lv : "")}{pct}\">{ctx.Icon(slot.Species)}<small>{lv}</small></span>");
                    }

                    sb.Append("</div>");
                }
            }

            sb.Append("</details>\n");
        }
    }

    private static void WriteMachines(StringBuilder sb, Context ctx)
    {
        MachineTable? table = ctx.Project.LoadMachines();
        if (table is null)
        {
            sb.Append("<p class=\"muted\">Table des CT/CS introuvable.</p>\n");
            return;
        }

        sb.Append("<div class=\"machines\">");
        for (int i = 0; i < table.Count; i++)
        {
            sb.Append($"<div class=\"{(table.IsHm(i) ? "hm" : "tm")}\"><b>{H(table.Label(i))}</b> {H(ctx.Project.MoveNames.ElementAtOrDefault(table.Moves[i]) ?? "?")}</div>");
        }

        sb.Append("</div>\n");
    }

    // ------------------------------------------------------------------ Context and images

    private sealed class Context
    {
        private readonly PokemonSprites _sprites;
        private readonly PokemonIcons _icons;
        private readonly TrainerSprites? _trainerSprites;
        private readonly Dictionary<string, string?> _classes = [];
        private readonly StringBuilder _css = new();

        public RomProject Project { get; }
        public List<PokemonPersonal> Personal { get; }
        public int SpeciesCount { get; }
        private readonly IReadOnlyList<string> _names;
        private readonly IReadOnlyList<string> _types;

        public Context(RomProject project)
        {
            Project = project;
            _sprites = new PokemonSprites(project);
            _icons = new PokemonIcons(project);
            try
            {
                _trainerSprites = new TrainerSprites(project);
            }
            catch (Exception)
            {
                _trainerSprites = null;
            }

            Personal = project.Has(GameFile.PokemonPersonal) ? project.LoadPersonal() : [];
            SpeciesCount = GameFiles.SpeciesCount(project.Game);
            _names = project.PokemonNames;
            _types = project.TypeNames;
        }

        public string ImageCss
        {
            get
            {
                return _css.ToString();
            }
        }

        public string Name(int species)
        {
            return _names.ElementAtOrDefault(species) is { Length: > 0 } n ? n : $"#{species}";
        }

        public string Types(int species)
        {
            if (species <= 0 || species >= Personal.Count)
            {
                return "";
            }

            PokemonPersonal p = Personal[species];
            int[] list = p.Type1 == p.Type2 ? new[] { (int)p.Type1 } : [p.Type1, p.Type2];
            return string.Concat(list.Select(t => $"<span class=\"type\" style=\"background:{TypeColor(t)}\">{H(_types.ElementAtOrDefault(t) ?? "?")}</span>"));
        }

        private string TypeColor(int type)
        {
            if (Project.Game.Generation == 4)
            {
                if (type == 9)
                {
                    return "#68A090";
                }

                if (type > 9)
                {
                    type--;
                }
            }

            return type >= 0 && type < s_typeColors.Length ? s_typeColors[type] : "#888";
        }

        /// <summary>32x32 icon (shared CSS class).</summary>
        public string Icon(int species)
        {
            return Image($"i{species}", () => _icons.GetIcon(species), "icon", Name(species));
        }

        public string Sprite(int species)
        {
            return Image($"s{species}", () => _sprites.GetFront(species), "sprite", Name(species));
        }

        public string TrainerSprite(int classId)
        {
            return Image($"t{classId}", () => _trainerSprites?.IsSupported == true ? _trainerSprites.GetFront(classId) : null, "tsprite", "");
        }

        private string Image(string key, Func<RgbaImage?> load, string kind, string alt)
        {
            if (!_classes.TryGetValue(key, out string? cls))
            {
                cls = null;
                try
                {
                    if (load() is { } img)
                    {
                        cls = key;
                        _css.Append($".{key}{{width:{img.Width}px;height:{img.Height}px;background-image:url(data:image/png;base64,{Convert.ToBase64String(PngCodec.EncodeRgba(img))})}}\n");
                    }
                }
                catch (Exception)
                {
                    // Unreadable image: only the name is shown.
                }

                _classes[key] = cls;
            }

            return cls is null
                ? $"<span class=\"{kind} missing\" title=\"{H(alt)}\"></span>"
                : $"<span class=\"img {kind} {cls}\" title=\"{H(alt)}\"></span>";
        }
    }

    private static string H(string text)
    {
        return WebUtility.HtmlEncode(text);
    }

    private const string Css = """
        body{font-family:"Segoe UI",system-ui,sans-serif;margin:24px;background:#fafafb;color:#1d1d22}
        h1{margin:0}h2{border-bottom:2px solid #ddd;padding-bottom:4px;margin-top:32px}h4{margin:8px 0 4px}
        .muted{color:#777}.warn{color:#c33}.num{text-align:right}
        nav{position:sticky;top:0;background:#fafafb;padding:8px 0;border-bottom:1px solid #e3e3e8;z-index:2}
        nav a{margin-right:16px;text-decoration:none;color:#2463c7;font-weight:600}
        pre.summary,pre.log{background:#f0f0f4;padding:12px;border-radius:8px;white-space:pre-wrap}
        .img{display:inline-block;image-rendering:pixelated;vertical-align:middle;background-repeat:no-repeat}
        .icon.missing{display:inline-block;width:32px;height:32px}
        .sprite{transform:scale(1.5);margin:20px}
        .type{display:inline-block;color:#fff;border-radius:10px;padding:1px 8px;margin-right:4px;font-size:12px;font-weight:600}
        .cards{display:flex;gap:16px;flex-wrap:wrap}
        .card{background:#fff;border:1px solid #e1e1e6;border-radius:8px;padding:10px}
        .center{text-align:center;min-width:160px}
        table.grid{border-collapse:collapse;font-size:13px}
        table.grid th{position:sticky;top:40px;background:#eef;text-align:left;padding:4px}
        table.grid td{border-top:1px solid #eee;padding:2px 6px;vertical-align:middle}
        .evo{white-space:nowrap}
        .trainers{display:grid;grid-template-columns:repeat(auto-fill,minmax(360px,1fr));gap:8px}
        .trainer{display:flex;gap:8px;align-items:center}
        .tsprite{flex:none}.tsprite.missing{width:80px;height:80px}
        .team{margin-top:4px}
        .mon{display:inline-flex;flex-direction:column;align-items:center;margin-right:2px}
        .mon small{font-size:10px;color:#555;line-height:1}
        .tag{background:#eee;border-radius:6px;padding:0 6px;font-size:11px}
        details{background:#fff;border:1px solid #e1e1e6;border-radius:8px;margin:4px 0;padding:4px 10px}
        summary{cursor:pointer}
        .enc{margin:2px 0}.sec{display:inline-block;width:170px;color:#555;font-size:13px}
        .machines{display:grid;grid-template-columns:repeat(auto-fill,minmax(200px,1fr));gap:4px}
        .machines div{background:#fff;border:1px solid #e1e1e6;border-radius:6px;padding:3px 8px}
        .machines .hm{background:#fff6dd}

        """;
}
