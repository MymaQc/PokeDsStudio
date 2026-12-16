using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.ExceptionServices;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace PokeDsStudio.Automation;

/// <summary>Error or warning of the compiler.</summary>
/// <param name="Line">Line in the script, from 1.</param>
/// <param name="Column">Column in the script, from 1.</param>
/// <param name="Message">Message of the compiler.</param>
/// <param name="IsError">True if the script cannot run.</param>
public sealed record ScriptProblem(int Line, int Column, string Message, bool IsError)
{
    /// <inheritdoc />
    public override string ToString()
    {
        return $"{(IsError ? "Erreur" : "Avertissement")} ligne {Line} : {Message}";
    }
}

/// <summary>
/// C# script compiled in memory. A script is a list of statements, with the members of <see cref="AutomationContext"/>
/// and the namespaces of the application already available.
/// <para>
/// The compiler is used directly rather than through the Roslyn scripting API, which needs the assemblies as files and
/// therefore does not work in the published application (a single executable).
/// </para>
/// </summary>
public sealed class AutomationScript
{
    /// <summary>File extension of the scripts, including the dot.</summary>
    public const string Extension = ".csx";

    private static readonly string[] s_usings =
    [
        "System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Text",
        "PokeDsStudio.Core", "PokeDsStudio.Core.Battle", "PokeDsStudio.Core.Encounters", "PokeDsStudio.Core.Facilities",
        "PokeDsStudio.Core.Games", "PokeDsStudio.Core.Items", "PokeDsStudio.Core.Maps", "PokeDsStudio.Core.Moves",
        "PokeDsStudio.Core.Places", "PokeDsStudio.Core.Pokemon", "PokeDsStudio.Core.Projects", "PokeDsStudio.Core.Randomizer",
        "PokeDsStudio.Core.Scripts", "PokeDsStudio.Core.Sound", "PokeDsStudio.Core.Statics", "PokeDsStudio.Core.Text",
        "PokeDsStudio.Core.Trades", "PokeDsStudio.Core.Trainers", "PokeDsStudio.Core.Tutors", "PokeDsStudio.Core.Tweaks",
        "PokeDsStudio.Nds.Archives", "PokeDsStudio.Nds.Rom",
    ];

    private static readonly string[] s_frameworkAssemblies =
    [
        "System.Private.CoreLib", "System.Runtime", "System.Collections", "System.Console", "System.Linq", "System.Memory",
        "System.Runtime.Extensions", "System.Text.RegularExpressions", "System.Text.Json", "System.Collections.Immutable",
    ];

    private static readonly Lazy<IReadOnlyList<MetadataReference>> s_references = new(FindReferences);

    private readonly byte[] _assembly;
    private readonly byte[] _symbols;
    private readonly string _name;
    private readonly string _typeName;
    private readonly string _methodName;

    private AutomationScript(string name, byte[] assembly, byte[] symbols, IMethodSymbol entryPoint)
    {
        _name = name;
        _assembly = assembly;
        _symbols = symbols;
        _typeName = entryPoint.ContainingType.MetadataName;
        _methodName = entryPoint.MetadataName;
    }

    /// <summary>Compiles a script. The script is null if there are errors.</summary>
    public static (AutomationScript? Script, IReadOnlyList<ScriptProblem> Problems) Compile(string source, string name = "script")
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(SourceText.From(source, Encoding.UTF8),
            new CSharpParseOptions(LanguageVersion.Latest, kind: SourceCodeKind.Script), name);
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, usings: s_usings,
            optimizationLevel: OptimizationLevel.Debug, nullableContextOptions: NullableContextOptions.Annotations);
        var compilation = CSharpCompilation.CreateScriptCompilation("Automation", tree, s_references.Value, options,
            returnType: typeof(object), globalsType: typeof(AutomationContext));
        using (var stream = new MemoryStream())
        {
            using (var symbols = new MemoryStream())
            {
                EmitResult result = compilation.Emit(stream, symbols, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
                List<ScriptProblem> problems = [.. result.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).Select(Describe).OrderBy(p => p.Line)];
                AutomationScript? script = result.Success && compilation.GetEntryPoint(default) is { } entry
                    ? new AutomationScript(name, stream.ToArray(), symbols.ToArray(), entry)
                    : null;
                return (script, problems);
            }
        }
    }

    private static ScriptProblem Describe(Diagnostic diagnostic)
    {
        LinePosition start = diagnostic.Location.GetLineSpan().StartLinePosition;
        return new ScriptProblem(start.Line + 1, start.Character + 1, diagnostic.GetMessage(CultureInfo.CurrentUICulture),
            diagnostic.Severity == DiagnosticSeverity.Error);
    }

    /// <summary>
    /// Runs the script. What it changed is written into the ROM of the project in memory. Exceptions of the script are
    /// thrown as is.
    /// </summary>
    public async Task RunAsync(AutomationContext context)
    {
        var loader = new AssemblyLoadContext("PokeDsStudio.Automation", isCollectible: true);
        try
        {
            using (var stream = new MemoryStream(_assembly))
            {
                using (var symbols = new MemoryStream(_symbols))
                {
                    MethodInfo method = loader.LoadFromStream(stream, symbols).GetType(_typeName)!
                        .GetMethod(_methodName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
                    try
                    {
                        // Submission: slot 0 holds the context, slot 1 the instance of the script.
                        await (Task<object>)method.Invoke(null, [new object?[] { context, null }])!;
                    }
                    catch (TargetInvocationException ex) when (ex.InnerException is { } inner)
                    {
                        ExceptionDispatchInfo.Throw(inner);
                    }
                }
            }

            context.Project.Flush();
        }
        finally
        {
            loader.Unload();
        }
    }

    /// <summary>Line of the script that led to an exception thrown by <see cref="RunAsync"/>, or null.</summary>
    public int? LineOf(Exception exception)
    {
        return new StackTrace(exception, fNeedFileInfo: true).GetFrames()
            .FirstOrDefault(f => f.GetFileName() == _name)?.GetFileLineNumber();
    }

    /// <summary>
    /// References read from memory: in the published application, the assemblies are inside the executable and have no
    /// path.
    /// </summary>
    private static unsafe List<MetadataReference> FindReferences()
    {
        IEnumerable<Assembly> assemblies = s_frameworkAssemblies.Select(Assembly.Load)
            .Concat([typeof(AutomationContext).Assembly, typeof(Core.RomProject).Assembly, typeof(Nds.Rom.NdsRom).Assembly]);
        var references = new List<MetadataReference>();
        foreach (Assembly assembly in assemblies)
        {
            if (assembly.TryGetRawMetadata(out byte* blob, out int length))
            {
                references.Add(AssemblyMetadata.Create(ModuleMetadata.CreateFromMetadata((IntPtr)blob, length)).GetReference());
            }
        }

        return references;
    }
}
