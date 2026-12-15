using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core.Trainers;
using PokeDsStudio.Nds.Graphics;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Trainer sprites: PNG export and import, front (trainer class) or back (hero and partners).</summary>
public partial class TrainerEditorViewModel
{
    private TrainerSpriteEditor? _spriteEditor;

    private TrainerSpriteEditor SpriteEditor
    {
        get
        {
            return _spriteEditor ??= new TrainerSpriteEditor(_project, TrainerSprites);
        }
    }

    /// <summary>False: front sprite of the class; true: back sprite no. <see cref="BackIndex"/>.</summary>
    [ObservableProperty] private bool _isSpriteBack;
    [ObservableProperty] private int _backIndex;
    [ObservableProperty] private bool _keepAnimation;
    [ObservableProperty] private bool _isSpriteAnimated = true;
    [ObservableProperty] private string _spriteStatus = "";

    public bool HasAnimations
    {
        get
        {
            return SpriteEditor.HasAnimatedSheet;
        }
    }

    public bool CanEditSprites
    {
        get
        {
            return TrainerSprites.Count > 0;
        }
    }

    public IReadOnlyList<string> BackNames
    {
        get
        {
            return field ??= Enumerable.Range(0, SpriteEditor.Count(true))
                .Select(i => i switch { 0 => "Dos 0 (héros)", 1 => "Dos 1 (héroïne)", _ => $"Dos {i}" }).ToList();
        }
    }

    private int SpriteIndex
    {
        get
        {
            return IsSpriteBack ? BackIndex : Selected is { } e ? TrainerSprites.SpriteIndexOf(e.Data.Class) : -1;
        }
    }

    public Bitmap? EditedSprite
    {
        get
        {
            return SpriteIndex < 0 ? null : Imaging.ToBitmap(SpriteEditor.GetPicture(IsSpriteBack, SpriteIndex));
        }
    }

    public AnimatedSprite? EditedAnimation
    {
        get
        {
            return IsSpriteAnimated && HasAnimations && SpriteIndex >= 0 ? SpriteEditor.GetAnimation(IsSpriteBack, SpriteIndex) : null;
        }
    }

    public bool IsAnimationVisible
    {
        get
        {
            return EditedAnimation is not null;
        }
    }

    /// <summary>From the back, the second animation is the Poké Ball throw.</summary>
    public int EditedSequence
    {
        get
        {
            return IsSpriteBack ? 1 : 0;
        }
    }

    public string SpriteTitle
    {
        get
        {
            return IsSpriteBack ? "Sprite de dos" : $"Sprite de la classe {Selected?.ClassName}";
        }
    }

    /// <summary>Classes that share this sprite all change together.</summary>
    public string SpriteUsers
    {
        get
        {
            if (IsSpriteBack)
            {
                return "Vu pendant le lancer de Poké Ball, au début des combats.";
            }

            int sprite = SpriteIndex;
            var classes = Enumerable.Range(0, ClassNames.Count).Where(c => TrainerSprites.SpriteIndexOf(c) == sprite).ToList();
            var names = classes.Select(ClassName).Distinct().ToList();
            return $"Commun à tous les dresseurs de {(names.Count > 1 ? "ces classes : " : "la classe ")}{string.Join(", ", names.Take(6))}{(names.Count > 6 ? "…" : "")}.";
        }
    }

    public string SpriteFileName
    {
        get
        {
            return IsSpriteBack ? $"dos {BackIndex}" : $"classe {Selected?.Data.Class:D3} {Selected?.ClassName}";
        }
    }

    partial void OnIsSpriteBackChanged(bool value)
    {
        RefreshSprites();
    }

    partial void OnBackIndexChanged(int value)
    {
        RefreshSprites();
    }

    partial void OnIsSpriteAnimatedChanged(bool value)
    {
        RefreshSprites();
    }

    internal void RefreshSprites(bool keepStatus = false)
    {
        if (!keepStatus)
        {
            SpriteStatus = "";
        }

        OnPropertyChanged(nameof(EditedSprite));
        OnPropertyChanged(nameof(EditedSequence));
        OnPropertyChanged(nameof(EditedAnimation));
        OnPropertyChanged(nameof(IsAnimationVisible));
        OnPropertyChanged(nameof(SpriteTitle));
        OnPropertyChanged(nameof(SpriteUsers));
    }

    public void ExportSprite(string path, bool isAnimatedSheet)
    {
        try
        {
            File.WriteAllBytes(path, SpriteEditor.ExportPng(IsSpriteBack, SpriteIndex, isAnimatedSheet));
            SpriteStatus = $"Exporté : {Path.GetFileName(path)}";
        }
        catch (Exception ex)
        {
            SpriteStatus = $"Export impossible : {ex.Message}";
        }
    }

    public void ImportSprite(string path)
    {
        try
        {
            TrainerSpriteImport result = SpriteEditor.ImportPng(IsSpriteBack, SpriteIndex, File.ReadAllBytes(path), KeepAnimation);
            SpriteStatus = result.Message;
            foreach (TrainerEntryViewModel e in _all)
            {
                e.RefreshSprite();
            }

            RefreshSprites(keepStatus: true);
        }
        catch (Exception ex)
        {
            SpriteStatus = $"Import impossible : {ex.Message}";
        }
    }
}

public partial class TrainerEntryViewModel
{
    internal void RefreshSprite()
    {
        if (_spriteClass < 0)
        {
            return; // not displayed yet
        }

        _spriteClass = -1;
        OnPropertyChanged(nameof(Sprite));
    }
}
