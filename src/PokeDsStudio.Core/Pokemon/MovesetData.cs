using PokeDsStudio.Core.Games;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Pokemon;

/// <summary>
/// Access to the level-up moves, evolutions and Egg moves of a <see cref="RomProject"/>.
/// Writes are queued and actually performed on <see cref="RomProject.Save"/>.
/// </summary>
public static class MovesetData
{
    // ------------------------------------------------------------------ Level-up moves

    public static List<Learnset> LoadLearnsets(this RomProject project)
    {
        var narc = project.GetNarc(GameFile.Learnsets);
        return narc.Files.Select((f, i) => Learnset.Read(project.Game.Generation, i, f)).ToList();
    }

    public static void SaveLearnsets(this RomProject project, IEnumerable<Learnset> learnsets)
    {
        var narc = project.GetNarc(GameFile.Learnsets);
        foreach (var l in learnsets)
            narc[l.Index] = l.Write();
        project.MarkDirty(GameFile.Learnsets);
    }

    // ------------------------------------------------------------------ Evolutions

    public static List<EvolutionSet> LoadEvolutions(this RomProject project)
    {
        var narc = project.GetNarc(GameFile.Evolutions);
        return narc.Files.Select((f, i) => EvolutionSet.Read(project.Game.Generation, i, f)).ToList();
    }

    public static void SaveEvolutions(this RomProject project, IEnumerable<EvolutionSet> evolutions)
    {
        var narc = project.GetNarc(GameFile.Evolutions);
        foreach (var e in evolutions)
            narc[e.Index] = e.Write();
        project.MarkDirty(GameFile.Evolutions);
    }

    // ------------------------------------------------------------------ Egg moves

    /// <summary>Location of the Egg moves in the game.</summary>
    public sealed record EggMoveLocation(string Description, string? NarcPath, int? Overlay, int Offset, int Length);

    /// <summary>
    /// Locates the Egg moves. DP/Pt: table searched for in the overlays (overlay 5 in DP);
    /// HGSS: a/2/2/9; BW: a/1/2/3; B2W2: a/1/2/4.
    /// </summary>
    public static EggMoveLocation? FindEggMoves(this RomProject project)
    {
        switch (project.Game.Family)
        {
            case GameFamily.HeartGoldSoulSilver:
                return project.Rom.FileExists("a/2/2/9") ? new("a/2/2/9 (fichier unique)", "a/2/2/9", null, 0, 0) : null;
            case GameFamily.BlackWhite:
                return project.Rom.FileExists("a/1/2/3") ? new("a/1/2/3 (une entrée par espèce)", "a/1/2/3", null, 0, 0) : null;
            case GameFamily.Black2White2:
                return project.Rom.FileExists("a/1/2/4") ? new("a/1/2/4 (une entrée par espèce)", "a/1/2/4", null, 0, 0) : null;
        }

        // DP / Platinum: the table is in an overlay. Overlay 5 is tried first (DP), then all the others.
        var ids = project.Rom.Arm9Overlays.Select(o => (int)o.Id).OrderBy(id => id == 5 ? -1 : id);
        foreach (int id in ids)
        {
            var data = project.Rom.GetOverlay(id);
            int start = EggMoveTable.FindGen4Table(data);
            if (start < 0)
                continue;
            EggMoveTable.ReadGen4(data, start, out int length);
            // After a table shortened by the editor, the freed space is filled with 0xFF: it is reclaimed.
            // (In the original ROMs, the word following the terminator is not 0xFFFF.)
            while (start + length + 2 <= data.Length && data[start + length] == 0xFF && data[start + length + 1] == 0xFF)
                length += 2;
            return new($"overlay {id} @ 0x{start:X} ({length} octets)", null, id, start, length);
        }
        return null;
    }

    public static EggMoveTable? LoadEggMoves(this RomProject project)
    {
        var loc = project.FindEggMoves();
        if (loc is null)
            return null;

        if (project.Game.Generation == 5)
            return EggMoveTable.ReadGen5(Narc.Parse(project.Rom.GetFile(loc.NarcPath!)).Files);

        if (loc.NarcPath is not null)
            return EggMoveTable.ReadGen4(Narc.Parse(project.Rom.GetFile(loc.NarcPath))[0], 0, out _);

        var overlay = project.Rom.GetOverlay(loc.Overlay!.Value);
        var table = EggMoveTable.ReadGen4(overlay, loc.Offset, out int len);
        table.MaxGen4Bytes = len;
        return table;
    }

    public static void SaveEggMoves(this RomProject project, EggMoveTable table)
    {
        var loc = project.FindEggMoves() ?? throw new NotSupportedException("Capacités Œuf introuvables dans ce jeu.");

        if (project.Game.Generation == 5)
        {
            var narc = Narc.Parse(project.Rom.GetFile(loc.NarcPath!));
            for (int s = 0; s < narc.Count; s++)
                narc[s] = table.WriteGen5Entry(s);
            project.Rom.SetFile(loc.NarcPath!, narc.ToBytes());
            return;
        }

        if (loc.NarcPath is not null)
        {
            var narc = Narc.Parse(project.Rom.GetFile(loc.NarcPath));
            narc[0] = table.WriteGen4();
            project.Rom.SetFile(loc.NarcPath, narc.ToBytes());
            return;
        }

        // Overlay: the new table must fit in the original space; the rest is filled with 0xFF.
        var bytes = table.WriteGen4();
        if (bytes.Length > loc.Length)
            throw new InvalidOperationException(
                $"Trop de capacités Œuf : {bytes.Length} octets pour {loc.Length} disponibles dans ce jeu.");
        var overlay = (byte[])project.Rom.GetOverlay(loc.Overlay!.Value).Clone();
        overlay.AsSpan(loc.Offset, loc.Length).Fill(0xFF);
        bytes.CopyTo(overlay, loc.Offset);
        project.Rom.SetOverlay(loc.Overlay.Value, overlay);
    }
}
