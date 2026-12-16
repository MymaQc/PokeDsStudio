using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Styling;

namespace PokeDsStudio.App;

/// <summary>UI theme.</summary>
public enum ThemeMode
{
    /// <summary>Follows the Windows light/dark setting.</summary>
    System,
    Light,
    Dark,
}

/// <summary>Application preferences, saved in %APPDATA%\PokeDsStudio\preferences.json.</summary>
public sealed class Preferences
{
    public ThemeMode Theme { get; set; } = ThemeMode.System;

    /// <summary>Emulator launched by "Tester dans l'émulateur" (melonDS, DeSmuME…), chosen by the user.</summary>
    public string? EmulatorPath { get; set; }

    /// <summary>Fingerprints of the C# scripts written here or accepted by the user: they run without a
    /// question.</summary>
    public List<string> TrustedScripts { get; set; } = [];

    private static readonly JsonSerializerOptions s_json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Preferences file (POKEDS_PREFERENCES replaces it, so that the automatic checks do not touch the one of
    /// the user).</summary>
    public static string FilePath { get; } = Environment.GetEnvironmentVariable("POKEDS_PREFERENCES") is { Length: > 0 } forced
        ? forced
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PokeDsStudio", "preferences.json");

    public static Preferences Current { get; } = Load();

    private static Preferences Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FilePath), s_json) ?? new();
            }
        }
        catch (Exception)
        {
            // Unreadable file: start again from the default values rather than prevent startup.
        }

        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, s_json));
        }
        catch (Exception)
        {
            // Preference not saved: harmless, it stays active for this session.
        }
    }

    /// <summary>
    /// Theme to use at startup: the POKEDS_THEME environment variable (System, Light, Dark) takes priority,
    /// which is used for automatic screenshots without touching the user's preferences.
    /// </summary>
    public static ThemeMode StartupTheme
    {
        get
        {
            return Enum.TryParse<ThemeMode>(Environment.GetEnvironmentVariable("POKEDS_THEME"), true, out ThemeMode forced) ? forced : Current.Theme;
        }
    }

    public static void ApplyTheme(ThemeMode mode)
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = mode switch
            {
                ThemeMode.Light => ThemeVariant.Light,
                ThemeMode.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            };
        }
    }
}
