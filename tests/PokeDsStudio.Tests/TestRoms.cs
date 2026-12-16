using System.Reflection;

namespace PokeDsStudio.Tests;

/// <summary>
/// Selection of the real ROMs used by the tests (folder <c>POKEDS_ROM_DIR</c>).
/// To save memory and time, only one game per family is tested by default:
/// diamond, platinum, heartgold, black, black2. <c>POKEDS_TEST_ROMS=all</c> tests every ROM in the folder;
/// <c>POKEDS_TEST_ROMS=diamond,white</c> picks a list.
/// </summary>
internal static class TestRoms
{
    public static readonly string[] DefaultSet = ["diamond", "platinum", "heartgold", "black", "black2"];

    private static readonly HashSet<string>? s_enabled = ReadEnabled();

    private static HashSet<string>? ReadEnabled()
    {
        string? value = Environment.GetEnvironmentVariable("POKEDS_TEST_ROMS");
        if (string.Equals(value?.Trim(), "all", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string[] names = string.IsNullOrWhiteSpace(value)
            ? DefaultSet
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The path if the ROM exists and is one of the tested ROMs, otherwise null (the test then does
    /// nothing).</summary>
    public static string? Accept(string? path)
    {
        // Diagnostics (POKEDS_TEST_MEMLOG=file): live memory at the start of each ROM test.
        if (Environment.GetEnvironmentVariable("POKEDS_TEST_MEMLOG") is { Length: > 0 } log)
        {
            long live = GC.GetTotalMemory(forceFullCollection: true);
            MethodBase? caller = new System.Diagnostics.StackTrace().GetFrames()
                .Select(f => f.GetMethod()).FirstOrDefault(m => m?.DeclaringType?.Namespace == "PokeDsStudio.Tests" && m.Name != nameof(Accept) && m.Name != "Rom" && m.Name != "Open");
            File.AppendAllText(log, $"{live / (1 << 20),6} Mo  {caller?.DeclaringType?.Name}.{caller?.Name} {Path.GetFileName(path)}\n");
        }

        return path is not null && File.Exists(path) && (s_enabled is null || s_enabled.Contains(Path.GetFileNameWithoutExtension(path)))
            ? path
            : null;
    }
}

/// <summary>Memory-efficient tools for tests on real ROMs.</summary>
internal static class RomTestTools
{
    /// <summary>
    /// Saves the ROM to a temporary file then reads it back: the same check as a
    /// <c>FromBytes(ToBytes())</c> round trip, without keeping two copies of the whole ROM in memory.
    /// </summary>
    public static PokeDsStudio.Nds.Rom.NdsRom Reload(PokeDsStudio.Nds.Rom.NdsRom rom)
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"pokeds-test-{Guid.NewGuid():N}.nds");
        try
        {
            rom.Save(tmp);
            return PokeDsStudio.Nds.Rom.NdsRom.Load(tmp);
        }
        finally
        {
            File.Delete(tmp);
        }
    }

    /// <summary>SHA-256 fingerprint of the ROM as it would be saved (written to a temporary file).</summary>
    public static string SavedFileHash(PokeDsStudio.Nds.Rom.NdsRom rom)
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"pokeds-test-{Guid.NewGuid():N}.nds");
        try
        {
            rom.Save(tmp);
            return FileHash(tmp);
        }
        finally
        {
            File.Delete(tmp);
        }
    }

    /// <summary>Fingerprint of a file, read in chunks (to compare two saved ROMs).</summary>
    public static string FileHash(string path)
    {
        using (FileStream stream = File.OpenRead(path))
        {
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
        }
    }
}
