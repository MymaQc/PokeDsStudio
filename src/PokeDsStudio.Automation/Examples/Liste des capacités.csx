// Changes nothing: prints the moves as a table that can be pasted into a spreadsheet.

Print("N°;Nom;Type;Catégorie;Puissance;Précision;PP");
foreach (var move in Project.LoadMoves().Where(m => m.Index > 0 && m.Index < Project.MoveNames.Count))
{
    Print(string.Join(";", move.Index, Project.MoveNames[move.Index], Project.TypeNames[move.Type], move.Category, move.Power, move.Accuracy, move.PP));
}
