using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Places;
using PokeDsStudio.Core.Randomizer;

namespace PokeDsStudio.App.ViewModels;

// Special places (DP and HGSS).
public partial class RandomizerViewModel
{
    [ObservableProperty] private bool _shouldRandomizeSpecialPlaces;
    [ObservableProperty] private bool _shouldRandomizeSpecialPrizes;
    [ObservableProperty] private bool _shouldRandomizeTrees;

    public bool HasSpecialPlaces
    {
        get
        {
            return SpecialPlaces.IsSupported(_project);
        }
    }

    public string SpecialPlacesLabel
    {
        get
        {
            return _project.Game.Family == GameFamily.HeartGoldSoulSilver
                ? "Lieux spéciaux aléatoires (Coup d'Boule, Parc Safari, Concours de capture, Pokéwalker, fossiles)"
                : "Pokémon des fossiles aléatoires";
        }
    }

    public string SpecialPrizesLabel
    {
        get
        {
            return _project.Game.Family == GameFamily.HeartGoldSoulSilver
                ? "Lots aléatoires (Casino, boutique du Pokéathlon, Balls de Fargas, objets du Pokéwalker)"
                : "Lots du Casino aléatoires";
        }
    }

    public string TreesLabel
    {
        get
        {
            return _project.Game.Family == GameFamily.HeartGoldSoulSilver
                ? "Noigrumes des arbres aléatoires"
                : "Baies des arbres aléatoires (nouvelle partie)";
        }
    }

    private RandomizerSettings WithPlaces(RandomizerSettings s)
    {
        return s with
        {
            ShouldRandomizeSpecialPlaces = ShouldRandomizeSpecialPlaces,
            ShouldRandomizeSpecialPrizes = ShouldRandomizeSpecialPrizes,
            ShouldRandomizeTrees = ShouldRandomizeTrees,
        };
    }

    private void LoadPlaces(RandomizerSettings s)
    {
        ShouldRandomizeSpecialPlaces = s.ShouldRandomizeSpecialPlaces;
        ShouldRandomizeSpecialPrizes = s.ShouldRandomizeSpecialPrizes;
        ShouldRandomizeTrees = s.ShouldRandomizeTrees;
    }
}
