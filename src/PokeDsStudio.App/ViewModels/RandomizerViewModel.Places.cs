using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Places;
using PokeDsStudio.Core.Randomizer;

namespace PokeDsStudio.App.ViewModels;

// Special places (DP and HGSS).
public partial class RandomizerViewModel
{
    [ObservableProperty] private bool _randomizeSpecialPlaces;
    [ObservableProperty] private bool _randomizeSpecialPrizes;
    [ObservableProperty] private bool _randomizeTrees;

    public bool HasSpecialPlaces => SpecialPlaces.IsSupported(_project);
    public string SpecialPlacesLabel => _project.Game.Family == GameFamily.HeartGoldSoulSilver
        ? "Lieux spéciaux aléatoires (Coup d'Boule, Parc Safari, Concours de capture, Pokéwalker, fossiles)"
        : "Pokémon des fossiles aléatoires";
    public string SpecialPrizesLabel => _project.Game.Family == GameFamily.HeartGoldSoulSilver
        ? "Lots aléatoires (Casino, boutique du Pokéathlon, Balls de Fargas, objets du Pokéwalker)"
        : "Lots du Casino aléatoires";

    public string TreesLabel => _project.Game.Family == GameFamily.HeartGoldSoulSilver
        ? "Noigrumes des arbres aléatoires"
        : "Baies des arbres aléatoires (nouvelle partie)";

    private RandomizerSettings WithPlaces(RandomizerSettings s) => s with
    {
        RandomizeSpecialPlaces = RandomizeSpecialPlaces,
        RandomizeSpecialPrizes = RandomizeSpecialPrizes,
        RandomizeTrees = RandomizeTrees,
    };

    private void LoadPlaces(RandomizerSettings s)
    {
        RandomizeSpecialPlaces = s.RandomizeSpecialPlaces;
        RandomizeSpecialPrizes = s.RandomizeSpecialPrizes;
        RandomizeTrees = s.RandomizeTrees;
    }
}
