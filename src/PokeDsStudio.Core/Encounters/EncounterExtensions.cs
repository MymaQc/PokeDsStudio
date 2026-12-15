using PokeDsStudio.Core.Games;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Encounters;

/// <summary>Access to wild encounters from a <see cref="RomProject"/>.</summary>
public static class EncounterExtensions
{
    /// <summary>Loads all the encounter zones, with the names of the locations that use them.</summary>
    public static List<EncounterZone> LoadEncounters(this RomProject project, bool shouldIncludeLocationNames = true)
    {
        Narc narc = project.GetNarc(GameFile.WildEncounters);
        GameFamily family = project.Game.Family;
        var zones = new List<EncounterZone>(narc.Count);
        for (int i = 0; i < narc.Count; i++)
        {
            zones.Add(EncounterCodec.Read(family, i, narc[i]));
        }

        if (shouldIncludeLocationNames)
        {
            List<string>[] names = EncounterLocations.ResolveZoneNames(project, narc.Count);
            foreach (EncounterZone zone in zones)
            {
                zone.LocationNames.AddRange(names[zone.Index]);
            }
        }

        return zones;
    }

    /// <summary>
    /// Rewrites the zones in the archive (only the files that were actually modified are replaced)
    /// and marks it as modified. Returns the number of files changed.
    /// </summary>
    public static int SaveEncounters(this RomProject project, IEnumerable<EncounterZone> zones)
    {
        Narc narc = project.GetNarc(GameFile.WildEncounters);
        GameFamily family = project.Game.Family;
        int changed = 0;
        foreach (EncounterZone zone in zones)
        {
            if (zone.Index < 0 || zone.Index >= narc.Count)
            {
                continue;
            }

            byte[] data = EncounterCodec.Write(family, zone);
            if (data.AsSpan().SequenceEqual(narc[zone.Index]))
            {
                continue;
            }

            narc[zone.Index] = data;
            changed++;
        }

        if (changed > 0)
        {
            project.MarkDirty(GameFile.WildEncounters);
        }

        return changed;
    }
}
