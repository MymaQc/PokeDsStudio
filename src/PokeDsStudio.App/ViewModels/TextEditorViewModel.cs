using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Text;

namespace PokeDsStudio.App.ViewModels;

public partial class TextEditorViewModel : ObservableObject
{
    private readonly RomProject _project;

    [ObservableProperty] private int _bankIndex;
    [ObservableProperty] private bool _isStoryText;
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private string _searchQuery = "";
    [ObservableProperty] private string _replacement = "";
    [ObservableProperty] private bool _isCaseSensitive;
    [ObservableProperty] private string _searchStatus = "";
    [ObservableProperty] private TextHit? _selectedHit;

    public ObservableCollection<TextHit> SearchResults { get; } = [];

    public ObservableCollection<TextLineViewModel> Lines { get; } = [];

    public bool HasStoryTexts
    {
        get
        {
            return _project.Has(GameFile.TextStory);
        }
    }

    public int BankCount
    {
        get
        {
            return _project.GetNarc(CurrentFile).Count;
        }
    }

    private GameFile CurrentFile
    {
        get
        {
            return IsStoryText ? GameFile.TextStory : GameFile.TextSystem;
        }
    }

    public TextEditorViewModel(RomProject project)
    {
        _project = project;
        _bankIndex = project.TextBanks.PokemonNames;
        Load();
    }

    partial void OnBankIndexChanged(int value)
    {
        Load();
    }

    partial void OnIsStoryTextChanged(bool value)
    {
        OnPropertyChanged(nameof(BankCount));
        BankIndex = 0;
        Load();
    }

    /// <summary>Searches all the banks (system + dialogue), limited to 500 results.</summary>
    public void Search()
    {
        SearchResults.Clear();
        if (string.IsNullOrEmpty(SearchQuery))
        {
            SearchStatus = "";
            return;
        }

        int total = 0;
        foreach (TextHit hit in TextTools.Search(_project, SearchQuery, IsCaseSensitive))
        {
            if (total++ < 500)
            {
                SearchResults.Add(hit);
            }
        }

        SearchStatus = total > 500 ? $"{total} résultats (500 affichés)" : $"{total} résultat(s)";
    }

    public void ReplaceAll()
    {
        if (string.IsNullOrEmpty(SearchQuery))
        {
            return;
        }

        int n = TextTools.ReplaceAll(_project, SearchQuery, Replacement, IsCaseSensitive);
        SearchStatus = $"{n} ligne(s) modifiée(s).";
        Load();
        SearchResults.Clear();
    }

    partial void OnSelectedHitChanged(TextHit? value)
    {
        if (value is null)
        {
            return;
        }

        bool isStory = value.File == GameFile.TextStory;
        if (isStory != IsStoryText)
        {
            _isStoryText = isStory;
            OnPropertyChanged(nameof(IsStoryText));
            OnPropertyChanged(nameof(BankCount));
        }

        if (BankIndex != value.Bank)
        {
            BankIndex = value.Bank;
        }
        else
        {
            Load();
        }

        HighlightedLine = Lines.ElementAtOrDefault(value.Line);
    }

    [ObservableProperty] private TextLineViewModel? _highlightedLine;

    // --- Preview with the game font ---
    private GameFont? _font;
    private bool _isFontLoaded;
    [ObservableProperty] private Avalonia.Media.Imaging.Bitmap? _preview;
    [ObservableProperty] private string _previewStatus = "Sélectionnez une ligne pour la voir avec la police du jeu.";
    [ObservableProperty] private bool _isPreviewOverflowing;

    /// <summary>Preview shown at 2x (crisp pixels).</summary>
    public double PreviewWidth
    {
        get
        {
            return (Preview?.PixelSize.Width ?? 0) * 2;
        }
    }

    public double PreviewHeight
    {
        get
        {
            return (Preview?.PixelSize.Height ?? 0) * 2;
        }
    }

    partial void OnPreviewChanged(Avalonia.Media.Imaging.Bitmap? value)
    {
        OnPropertyChanged(nameof(PreviewWidth));
        OnPropertyChanged(nameof(PreviewHeight));
    }

    private GameFont? Font
    {
        get
        {
            if (!_isFontLoaded)
            {
                _isFontLoaded = true;
                try
                {
                    _font = GameFont.Load(_project);
                }
                catch (Exception)
                {
                    _font = null;
                }
            }

            return _font;
        }
    }

    partial void OnHighlightedLineChanged(TextLineViewModel? oldValue, TextLineViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.PropertyChanged -= OnLineEdited;
        }

        if (newValue is not null)
        {
            newValue.PropertyChanged += OnLineEdited;
        }

        RefreshPreview();
    }

    private void OnLineEdited(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        RefreshPreview();
    }

    /// <summary>Draws the selected line in dialogue boxes, using the font read from the ROM.</summary>
    private void RefreshPreview()
    {
        if (HighlightedLine is not { } line)
        {
            Preview = null;
            return;
        }

        if (Font is not { } font)
        {
            PreviewStatus = "Police du jeu introuvable dans cette ROM : aperçu indisponible.";
            return;
        }

        try
        {
            Preview = Imaging.ToBitmap(font.Render(line.Text, maxPages: 6));
            int width = font.MeasureWidth(line.Text);
            int pages = GameFont.SplitPages(line.Text).Count;
            IsPreviewOverflowing = width > font.MaxLineWidth;
            PreviewStatus = (IsPreviewOverflowing
                    ? $"⚠ Ligne trop longue pour une boîte de dialogue : {width} px pour {font.MaxLineWidth} disponibles (en rouge). Ajoutez un \n."
                    : $"Ligne la plus large : {width} px sur {font.MaxLineWidth}.")
                + (pages > 1 ? $" {pages} boîtes." : "")
                + " Les variables (nom du joueur…) sont comptées pour 7 lettres. Hors dialogues (menus, Pokédex…), la largeur disponible diffère.";
        }
        catch (Exception ex)
        {
            PreviewStatus = $"Aperçu impossible : {ex.Message}";
        }
    }

    /// <summary>Lists the lines of the displayed bank that exceed the width of a dialogue box.</summary>
    public void CheckBank()
    {
        if (Font is not { } font)
        {
            PreviewStatus = "Police du jeu introuvable dans cette ROM.";
            return;
        }

        var overflows = font.FindOverflows(_project.GetText(BankIndex, CurrentFile)).ToList();
        PreviewStatus = overflows.Count == 0
            ? $"Banque {BankIndex} : aucune ligne de dialogue trop longue."
            : $"Banque {BankIndex} : {overflows.Count} ligne(s) trop longue(s) — n° {string.Join(", ", overflows.Select(o => o.Line).Distinct().Take(20))}"
            + (overflows.Count > 20 ? "…" : ".");
        if (overflows.Count > 0)
        {
            HighlightedLine = Lines.ElementAtOrDefault(overflows[0].Line);
        }
    }

    public string ExportCsv(string path)
    {
        TextTools.ExportCsv(_project, path);
        return $"Textes exportés : {Path.GetFileName(path)}";
    }

    public string ImportCsv(string path)
    {
        int n = TextTools.ImportCsv(_project, path);
        Load();
        return $"{n} ligne(s) importée(s) depuis {Path.GetFileName(path)}.";
    }

    private void Load()
    {
        Lines.Clear();
        Error = "";
        if (BankIndex < 0 || BankIndex >= BankCount)
        {
            return;
        }

        try
        {
            TextBank bank = _project.GetText(BankIndex, CurrentFile);
            for (int i = 0; i < bank.Count; i++)
            {
                Lines.Add(new TextLineViewModel(_project, bank, CurrentFile, BankIndex, i));
            }
        }
        catch (Exception ex)
        {
            Error = $"Banque illisible : {ex.Message}";
        }
    }
}

public partial class TextLineViewModel : ObservableObject
{
    private readonly RomProject _project;
    private readonly TextBank _bank;
    private readonly GameFile _file;
    private readonly int _bankIndex;

    public int Index { get; }

    public TextLineViewModel(RomProject project, TextBank bank, GameFile file, int bankIndex, int index)
    {
        _project = project;
        _bank = bank;
        _file = file;
        _bankIndex = bankIndex;
        Index = index;
    }

    public string Text
    {
        get
        {
            return _bank[Index];
        }
        set
        {
            if (value == _bank[Index])
            {
                return;
            }

            _bank[Index] = value;
            _project.MarkTextDirty(_bankIndex, _file);
            OnPropertyChanged();
        }
    }
}
