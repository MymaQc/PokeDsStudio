// Replaces a word in every text of the game (case matters).
// Arguments: the old word, then the new one.

if (Arguments.Count < 2)
{
    Print("Indiquez l'ancien mot puis le nouveau dans « Arguments ».");
    return;
}

foreach (var file in new[] { GameFile.TextSystem, GameFile.TextStory }.Where(Project.Has))
{
    for (int bank = 0; bank < Project.GetNarc(file).Count; bank++)
    {
        var text = Project.GetText(bank, file);
        int count = 0;
        for (int line = 0; line < text.Count; line++)
        {
            if (text[line].Contains(Arguments[0]))
            {
                text[line] = text[line].Replace(Arguments[0], Arguments[1]);
                count++;
            }
        }

        if (count > 0)
        {
            Project.MarkTextDirty(bank, file);
            Print($"Banque {bank} : {count} ligne(s)");
        }
    }
}
