using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PokeDsStudio.Automation;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Script of the list: an example, or a file of the user.</summary>
public sealed record AutomationEntry(string Name, string? Path)
{
    public bool IsExample
    {
        get
        {
            return Path is null;
        }
    }

    public string Details
    {
        get
        {
            return IsExample ? "Exemple" : "Mon script";
        }
    }
}

/// <summary>
/// "Automatisation" tab: C# scripts that change the project. The files of the user are kept in their Documents folder
/// and saved when leaving them or running them.
/// </summary>
public partial class AutomationViewModel : ObservableObject
{
    private const int MaxTrustedScripts = 500;
    private const int MaxOutputLines = 5000;
    private const string NewScript = """
        // Ce script modifie le projet ouvert. « Project » donne accès à toutes les données,
        // « Print » écrit dans le résultat.

        Print($"{Project.Game.DisplayName} : {Project.LoadTrainers().Count} dresseurs");
        """;

    private readonly Func<AutomationScript, AutomationContextFactory, Task> _run;
    private readonly ConcurrentQueue<string> _pending = new();
    private readonly List<string> _lines = [];
    private CancellationTokenSource? _stop;
    private string _savedCode = "";

    /// <summary>The content shown was written here or already accepted: no confirmation before running it.</summary>
    private bool _isTrusted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReadOnly))]
    private AutomationEntry? _selectedEntry;

    [ObservableProperty] private string _code = "";
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _arguments = "";
    [ObservableProperty] private string _output = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _isRunning;

    /// <summary>Creates the tab.</summary>
    /// <param name="run">Runs a compiled script on a copy of the project and keeps the result if it succeeds.</param>
    public AutomationViewModel(Func<AutomationScript, AutomationContextFactory, Task> run)
    {
        _run = run;
        Reload(AutomationExamples.All[0].Name);
    }

    /// <summary>Scripts of the user, then examples.</summary>
    public ObservableCollection<AutomationEntry> Entries { get; } = [];

    /// <summary>Errors and warnings of the last compilation.</summary>
    public ObservableCollection<ScriptProblem> Problems { get; } = [];

    /// <summary>Asks the user before running a script that comes from elsewhere. Returns false to give up.</summary>
    public Func<string, Task<bool>>? ConfirmUntrusted { get; set; }

    public bool IsReadOnly
    {
        get
        {
            return SelectedEntry is not { IsExample: false };
        }
    }

    /// <summary>Folder of the scripts of the user (POKEDS_SCRIPTS_DIR replaces it, for the automatic checks).</summary>
    public static string Folder
    {
        get
        {
            return Environment.GetEnvironmentVariable("POKEDS_SCRIPTS_DIR") is { Length: > 0 } forced
                ? forced
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PokeDsStudio", "Automatisations");
        }
    }

    // ------------------------------------------------------------------ List of scripts

    /// <summary>Reads the folder again (a script may have been added with the file explorer).</summary>
    public void Refresh()
    {
        Save();
        Reload(SelectedEntry?.Name);
    }

    private void Reload(string? selected)
    {
        Entries.Clear();
        if (Directory.Exists(Folder))
        {
            foreach (string path in Directory.EnumerateFiles(Folder, "*" + AutomationScript.Extension).Order(StringComparer.CurrentCultureIgnoreCase))
            {
                Entries.Add(new AutomationEntry(Path.GetFileNameWithoutExtension(path), path));
            }
        }

        foreach (AutomationExample example in AutomationExamples.All)
        {
            Entries.Add(new AutomationEntry(example.Name, null));
        }

        SelectedEntry = Entries.FirstOrDefault(e => e.Name == selected) ?? Entries[0];
    }

    partial void OnSelectedEntryChanging(AutomationEntry? value)
    {
        Save();
    }

    partial void OnSelectedEntryChanged(AutomationEntry? value)
    {
        if (value is null)
        {
            return;
        }

        try
        {
            Code = value.Path is { } path ? File.ReadAllText(path) : AutomationExamples.All.First(e => e.Name == value.Name).Source;
            Message = "";
        }
        catch (Exception ex)
        {
            Code = "";
            Message = $"Script illisible : {ex.Message}";
        }

        _savedCode = Code;
        _isTrusted = value.IsExample || Preferences.Current.TrustedScripts.Contains(HashOf(Code));
        Name = value.Name;
        Problems.Clear();
    }

    /// <summary>Writes the script of the user if it was changed.</summary>
    public void Save()
    {
        if (SelectedEntry is not { Path: { } path } || Code == _savedCode)
        {
            return;
        }

        try
        {
            File.WriteAllText(path, Code);
            _savedCode = Code;
            if (_isTrusted)
            {
                Trust(Code);
            }
        }
        catch (Exception ex)
        {
            Message = $"Script non enregistré : {ex.Message}";
        }
    }

    private static string HashOf(string code)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
    }

    private static void Trust(string code)
    {
        List<string> trusted = Preferences.Current.TrustedScripts;
        string hash = HashOf(code);
        if (trusted.Contains(hash))
        {
            return;
        }

        trusted.Add(hash);
        if (trusted.Count > MaxTrustedScripts)
        {
            trusted.RemoveRange(0, trusted.Count - MaxTrustedScripts);
        }

        Preferences.Current.Save();
    }

    /// <summary>Creates a script.</summary>
    [RelayCommand]
    private void New()
    {
        Create("Nouveau script", NewScript);
    }

    /// <summary>Copies the selected script, to adapt an example.</summary>
    [RelayCommand]
    private void Duplicate()
    {
        if (SelectedEntry is { } entry)
        {
            Create(entry.Name, Code, _isTrusted);
        }
    }

    private void Create(string name, string code, bool isTrusted = true)
    {
        try
        {
            Save();
            Directory.CreateDirectory(Folder);
            string unique = name;
            for (int i = 2; File.Exists(PathOf(unique)); i++)
            {
                unique = $"{name} {i}";
            }

            File.WriteAllText(PathOf(unique), code);
            if (isTrusted)
            {
                Trust(code);
            }

            Reload(null);
            SelectedEntry = Entries.First(e => e.Path == PathOf(unique));
        }
        catch (Exception ex)
        {
            Message = $"Script non créé : {ex.Message}";
        }
    }

    private static string PathOf(string name)
    {
        return Path.Combine(Folder, name + AutomationScript.Extension);
    }

    /// <summary>Renames the file with the name typed.</summary>
    [RelayCommand]
    private void Rename()
    {
        string name = Name.Trim();
        if (SelectedEntry is not { Path: { } path } entry || name.Length == 0 || name == entry.Name)
        {
            return;
        }

        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || File.Exists(PathOf(name)))
        {
            Message = "Ce nom est déjà pris ou contient un caractère interdit.";
            return;
        }

        try
        {
            Save();
            File.Move(path, PathOf(name));
            Reload(null);
            SelectedEntry = Entries.First(e => e.Path == PathOf(name));
        }
        catch (Exception ex)
        {
            Message = $"Script non renommé : {ex.Message}";
        }
    }

    /// <summary>Deletes the file of the selected script (the view asks for a confirmation first).</summary>
    public void Delete()
    {
        if (SelectedEntry is not { Path: { } path })
        {
            return;
        }

        try
        {
            File.Delete(path);
            _savedCode = Code; // nothing left to save
            Reload(null);
        }
        catch (Exception ex)
        {
            Message = $"Script non supprimé : {ex.Message}";
        }
    }

    // ------------------------------------------------------------------ Execution

    /// <summary>Compiles the script without running it.</summary>
    [RelayCommand]
    private async Task CheckAsync()
    {
        if (await CompileAsync() is not null)
        {
            Message = "Aucune erreur.";
        }
    }

    private async Task<AutomationScript?> CompileAsync()
    {
        Save();
        string code = Code;
        string name = SelectedEntry?.Name ?? "script";
        Message = "Compilation…";
        (AutomationScript? script, IReadOnlyList<ScriptProblem> problems) = await Task.Run(() => AutomationScript.Compile(code, name));
        Problems.Clear();
        foreach (ScriptProblem problem in problems)
        {
            Problems.Add(problem);
        }

        Message = script is null ? $"{problems.Count(p => p.IsError)} erreur(s) : le script n'a pas été exécuté." : "";
        return script;
    }

    /// <summary>Compiles then runs the script on the project.</summary>
    [RelayCommand]
    private async Task RunAsync()
    {
        if (IsRunning || SelectedEntry is null)
        {
            return;
        }

        IsRunning = true;
        try
        {
            if (!_isTrusted)
            {
                if (ConfirmUntrusted is not { } confirm || !await confirm(SelectedEntry.Name))
                {
                    return;
                }

                _isTrusted = true;
                Trust(Code);
            }

            if (await CompileAsync() is not { } script)
            {
                return;
            }

            await ExecuteAsync(script);
        }
        finally
        {
            IsRunning = false;
        }
    }

    private async Task ExecuteAsync(AutomationScript script)
    {
        IReadOnlyList<string> arguments = AutomationContext.SplitArguments(Arguments);
        _lines.Clear();
        _pending.Clear();
        Output = "";
        Message = "Exécution…";
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => ShowPending());
        timer.Start();
        using (_stop = new CancellationTokenSource())
        {
            CancellationToken stop = _stop.Token;
            try
            {
                await _run(script, new AutomationContextFactory(SelectedEntry!.Name, _pending.Enqueue, arguments, stop));
                Message = "Terminé.";
            }
            catch (OperationCanceledException)
            {
                Message = "Script arrêté : le projet n'a pas changé.";
            }
            catch (Exception ex)
            {
                Message = $"Erreur{(script.LineOf(ex) is { } line ? $" ligne {line}" : "")} : {ex.Message} Le projet n'a pas changé.";
            }
            finally
            {
                timer.Stop();
                ShowPending();
                _stop = null;
            }
        }
    }

    /// <summary>Stops the running script; the project stays as it was.</summary>
    [RelayCommand]
    private void Stop()
    {
        _stop?.Cancel();
    }

    /// <summary>Shows the lines printed since the last time (the script runs on another thread).</summary>
    private void ShowPending()
    {
        if (_pending.IsEmpty)
        {
            return;
        }

        while (_pending.TryDequeue(out string? line))
        {
            _lines.Add(line);
        }

        if (_lines.Count > MaxOutputLines)
        {
            _lines.RemoveRange(0, _lines.Count - MaxOutputLines);
        }

        Output = string.Join('\n', _lines);
    }
}

/// <summary>What the tab gives to a run; the project is added by the main window.</summary>
/// <param name="Name">Name of the script.</param>
/// <param name="Output">Receives the printed lines, from any thread.</param>
/// <param name="Arguments">Arguments typed by the user.</param>
/// <param name="Stop">Raised by the "Arrêter" button.</param>
public sealed record AutomationContextFactory(string Name, Action<string> Output, IReadOnlyList<string> Arguments, CancellationToken Stop)
{
    public AutomationContext Create(Core.RomProject project)
    {
        return new AutomationContext(project, Output, Arguments, Stop);
    }
}
