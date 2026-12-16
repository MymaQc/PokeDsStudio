using System.Reflection;

namespace PokeDsStudio.Automation;

/// <summary>Ready-made script, to run as is or to adapt.</summary>
/// <param name="Name">Displayed name.</param>
/// <param name="Source">Code of the script.</param>
public sealed record AutomationExample(string Name, string Source);

/// <summary>Scripts supplied with the application.</summary>
public static class AutomationExamples
{
    /// <summary>All the examples, sorted by name.</summary>
    public static IReadOnlyList<AutomationExample> All { get; } = Load();

    private static List<AutomationExample> Load()
    {
        Assembly assembly = typeof(AutomationExamples).Assembly;
        var examples = new List<AutomationExample>();
        foreach (string name in assembly.GetManifestResourceNames().Where(n => n.EndsWith(AutomationScript.Extension, StringComparison.Ordinal)).Order())
        {
            using (var reader = new StreamReader(assembly.GetManifestResourceStream(name)!))
            {
                examples.Add(new AutomationExample(Path.GetFileNameWithoutExtension(name), reader.ReadToEnd().ReplaceLineEndings("\n")));
            }
        }

        return examples;
    }
}
