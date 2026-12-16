using PokeDsStudio.Core.Games;

namespace PokeDsStudio.Core.Scripts;

/// <summary>Ready-made event.</summary>
public enum ScriptTemplate
{
    /// <summary>The character says something.</summary>
    Dialogue,
    /// <summary>Question answered by Yes or No.</summary>
    YesNo,
    /// <summary>Gives an item, once.</summary>
    GiveItem,
    /// <summary>Gives a Pokémon, once.</summary>
    GivePokemon,
    /// <summary>Trainer battle, once.</summary>
    TrainerBattle,
    /// <summary>Wild battle, once.</summary>
    WildBattle,
    /// <summary>Heals the party.</summary>
    Heal,
    /// <summary>Sends the player to another area.</summary>
    Warp,
}

/// <summary>
/// Builds complete events out of commands known to work in the original scripts of each game. The values
/// (item, species, trainer, area…) are examples to be changed afterwards.
/// </summary>
/// <param name="document">File the commands are made for.</param>
/// <param name="catalog">Commands of the game.</param>
/// <param name="family">Version group of the game.</param>
/// <param name="addText">Adds a line to the texts of the area and returns its number.</param>
/// <param name="freeFlag">Returns an unused flag (for the events that only happen once).</param>
public sealed class ScriptTemplateBuilder(
    ScriptDocument document, ScriptCatalog catalog, GameFamily family, Func<string, int> addText, Func<int> freeFlag)
{
    private const int GoToIfEqual = 1;
    private const int GoToIfFalse = 255;

    // Examples, to be changed by the user.
    private const int GiftSpecies = 133;
    private const int GiftLevel = 10;
    private const int WildSpecies = 143;
    private const int WildLevel = 30;

    /// <summary>The templates and their French names.</summary>
    public static IReadOnlyList<(ScriptTemplate Template, string Name)> All { get; } =
    [
        (ScriptTemplate.Dialogue, "Dialogue simple"),
        (ScriptTemplate.YesNo, "Question (Oui / Non)"),
        (ScriptTemplate.GiveItem, "Donner un objet (une seule fois)"),
        (ScriptTemplate.GivePokemon, "Donner un Pokémon (une seule fois)"),
        (ScriptTemplate.TrainerBattle, "Combat de Dresseur (une seule fois)"),
        (ScriptTemplate.WildBattle, "Combat contre un Pokémon (une seule fois)"),
        (ScriptTemplate.Heal, "Soigner l'équipe"),
        (ScriptTemplate.Warp, "Envoyer le joueur ailleurs"),
    ];

    private bool IsGen5
    {
        get
        {
            return family is GameFamily.BlackWhite or GameFamily.Black2White2;
        }
    }

    private bool IsHgss
    {
        get
        {
            return family == GameFamily.HeartGoldSoulSilver;
        }
    }

    /// <summary>Example Trainer: a single Pokémon below level 8 (Youngsters Tristan, Joey, Jimmy and Terrell).</summary>
    private int TrainerId
    {
        get
        {
            return family switch
            {
                GameFamily.HeartGoldSoulSilver => 8,
                GameFamily.Black2White2 => 164,
                _ => 1,
            };
        }
    }

    /// <summary>Temporary variable that receives the answer of a command.</summary>
    private int Answer
    {
        get
        {
            return IsGen5 ? 0x8010 : 0x800C;
        }
    }

    /// <summary>Commands of a whole script, from the start of the conversation to the end of the script.</summary>
    public IReadOnlyList<ScriptNode> Build(ScriptTemplate template)
    {
        ScriptCommandNode release = Command(IsGen5 ? "dialogue_end" : "release_all");
        var nodes = new List<ScriptNode>();
        if (!IsGen5)
        {
            nodes.Add(Command("sound", 1500));
            nodes.Add(Command("lock_all"));
        }
        else
        {
            nodes.Add(Command("lock_all"));
            nodes.Add(Command("sound", 1351));
        }

        nodes.Add(Command("face_player"));
        var after = new List<ScriptNode>(); // blocks placed after the end of the script
        nodes.AddRange(template switch
        {
            ScriptTemplate.Dialogue => Say("Bonjour !"),
            ScriptTemplate.YesNo => YesNo(release),
            ScriptTemplate.GiveItem => Once(release, "Prends-en soin !", [.. Say("Tiens, c’est pour toi !"), .. GiveItem(17, 1)]),
            ScriptTemplate.GivePokemon => Once(release, "Comment va-t-il ?", GivePokemon(release, after)),
            ScriptTemplate.TrainerBattle => Once(release, "Tu es vraiment fort !", TrainerBattle(after)),
            ScriptTemplate.WildBattle => Once(release, "Il n’y a plus rien ici.", WildBattle(after)),
            ScriptTemplate.Heal => [.. Say("Je vais soigner tes Pokémon."), .. Heal(), .. Say("Voilà, ils sont en pleine forme !")],
            ScriptTemplate.Warp => [.. Say("En route !"), .. Warp()],
            _ => throw new ArgumentOutOfRangeException(nameof(template)),
        });

        nodes.Add(release);
        if (IsGen5)
        {
            nodes.Add(Command("release_all"));
        }

        nodes.Add(Command("end"));
        nodes.AddRange(after);
        return nodes;
    }

    private ScriptCommandNode Command(string key, params int[] values)
    {
        return document.CreateCommand(catalog.Opcode(key), values);
    }

    private ScriptCommandNode Jump(string key, ScriptNode target, params int[] values)
    {
        ScriptCommandNode command = Command(key, values);
        command.Target = target;
        return command;
    }

    private List<ScriptNode> Say(string text)
    {
        int line = addText(text);
        return IsGen5
            ? [Command("message_plain", 1024, line, 0, 0), Command("message_wait"), Command("message_close")]
            : [Command("message", line), Command("message_wait"), Command("message_close")];
    }

    /// <summary>Goes to <paramref name="target"/> if the answer of the previous command is <paramref name="value"/>.</summary>
    private List<ScriptNode> GoIfAnswer(int value, ScriptNode target)
    {
        return IsGen5
            ?
            [
                Command("push_var", Answer), Command("push_number", value), Command("operator", 5), // different: false if equal
                Jump("jump_if", target, GoToIfFalse),
            ]
            : [Command("compare", Answer, value), Jump("jump_if", target, GoToIfEqual)];
    }

    /// <summary>Plays the event if it did not happen yet, then raises a flag; afterwards, only a short text is shown.</summary>
    private List<ScriptNode> Once(ScriptNode end, string afterwards, List<ScriptNode> body)
    {
        int flag = freeFlag();
        List<ScriptNode> already = Say(afterwards);
        List<ScriptNode> test = IsGen5
            ? [Command("push_flag", flag), Command("push_number", 0), Command("operator", 1), Jump("jump_if", already[0], GoToIfFalse)]
            : [Command("flag_check", flag), Jump("jump_if", already[0], GoToIfEqual)];
        return [.. test, .. body, Command("flag_set", flag), Jump("jump", end), .. already];
    }

    private List<ScriptNode> YesNo(ScriptNode end)
    {
        int question = addText("Est-ce que tu t’amuses bien ?");
        List<ScriptNode> no = Say("Ah bon ? Dommage…");
        ScriptNode ask = IsGen5 ? Command("message_plain", 1024, question, 0, 0) : Command("message", question);
        List<ScriptNode> choice = IsHgss
            ? [Command("touch_hide"), Command("touch_yes_no", Answer), Command("touch_show")]
            : [Command("yes_no", Answer)];
        return [ask, .. choice, .. GoIfAnswer(1, no[0]), .. Say("Génial !"), Jump("jump", end), .. no];
    }

    private List<ScriptNode> GiveItem(int item, int quantity)
    {
        if (IsGen5)
        {
            // Shared script 2805: jingle, message and bag. Its parameters are saved and restored around the call.
            return
            [
                Command("push_var", 0x8000), Command("push_var", 0x8001),
                Command("var_set_any", 0x8000, item), Command("var_set_any", 0x8001, quantity),
                Command("call_common", 2805),
                Command("pop_var", 0x8001), Command("pop_var", 0x8000),
            ];
        }

        return
        [
            Command("var_set", 0x8004, item), Command("var_set", 0x8005, quantity),
            Command("call_common", IsHgss ? 2033 : 2016), Command("message_close"),
        ];
    }

    private List<ScriptNode> GivePokemon(ScriptNode end, List<ScriptNode> after)
    {
        List<ScriptNode> full = Say("Ton équipe est complète.\\nReviens avec de la place !");
        after.AddRange(full);
        after.Add(Jump("jump", end));
        ScriptCommandNode count = IsGen5 ? Command("party_count5", Answer, 0) : Command("party_count", Answer);
        ScriptCommandNode give = IsGen5 ? Command("pokemon_give5", Answer, GiftSpecies, 0, GiftLevel)
            : IsHgss ? Command("pokemon_give_hg", GiftSpecies, GiftLevel, 0, 0, 0, Answer)
            : Command("pokemon_give", GiftSpecies, GiftLevel, 0, Answer);
        return
        [
            .. Say("Tu veux bien t’occuper de lui ?"), count, .. GoIfAnswer(6, full[0]),
            Command("fanfare", IsGen5 ? 1302 : IsHgss ? 1187 : 1158), give, Command("fanfare_wait"),
        ];
    }

    private List<ScriptNode> TrainerBattle(List<ScriptNode> after)
    {
        ScriptCommandNode lost = Command("battle_lost");
        after.AddRange([lost, Command("release_all"), Command("end")]);
        ScriptCommandNode battle = IsGen5 ? Command("trainer_battle5", TrainerId, 0, 0)
            : IsHgss ? Command("trainer_battle_hg", TrainerId, 0, 0, 0)
            : Command("trainer_battle", TrainerId, 0);
        List<ScriptNode> nodes = [.. Say("Montre-moi ce que tu vaux !"), battle, Command("battle_won", Answer), .. GoIfAnswer(0, lost)];
        if (IsGen5)
        {
            nodes.Add(Command("battle_continue"));
        }

        return nodes;
    }

    private List<ScriptNode> WildBattle(List<ScriptNode> after)
    {
        ScriptCommandNode lost = Command(IsGen5 ? "wild_lost5" : "battle_lost");
        after.AddRange([lost, Command("release_all"), Command("end")]);
        List<ScriptNode> nodes = [Command("cry", WildSpecies, 0), Command("cry_wait")];
        if (IsGen5)
        {
            nodes.AddRange([Command("wild_battle5", WildSpecies, WildLevel, 0), Command("wild_won5", Answer), .. GoIfAnswer(0, lost), Command("wild_continue5")]);
        }
        else
        {
            nodes.AddRange([Command("wild_battle", WildSpecies, WildLevel), Command("battle_won", Answer), .. GoIfAnswer(0, lost)]);
        }

        return nodes;
    }

    private List<ScriptNode> Fade(bool isHiding)
    {
        ScriptCommandNode fade = IsGen5
            ? Command("fade5", 3, isHiding ? 0 : 16, isHiding ? 16 : 0, 2)
            : Command("fade", 6, 1, isHiding ? 0 : 1, 0);
        return [fade, Command("fade_wait")];
    }

    private List<ScriptNode> Heal()
    {
        return [.. Fade(true), Command("party_heal"), .. Fade(false)];
    }

    private List<ScriptNode> Warp()
    {
        return IsGen5
            ? [Command("warp_simple5", 9, 6, 9, 0)]
            : [.. Fade(true), IsHgss ? Command("warp", 62, 0, 11, 6, 1) : Command("warp", 414, 0, 4, 5, 1), .. Fade(false)];
    }
}
