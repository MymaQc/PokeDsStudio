using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core.Facilities;
using PokeDsStudio.Core.Randomizer;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Battle facility options (see RandomizerSettings.Facility.cs).</summary>
public partial class RandomizerViewModel
{
    [ObservableProperty] private bool _shouldRandomizeFacilityPokemon;
    [ObservableProperty] private bool _shouldFacilitiesKeepSimilarStrength;

    /// <summary>The game has a recognized battle facility (Battle Tower or Battle Subway).</summary>
    public bool HasFacility
    {
        get
        {
            return BattleFacility.IsSupported(_project);
        }
    }

    public string FacilityLabel
    {
        get
        {
            return _project.Game.Generation == 4
                ? "Pokémon de la Tour de Combat aléatoires"
                : "Pokémon du Métro de Combat aléatoires";
        }
    }

    private RandomizerSettings WithFacility(RandomizerSettings s)
    {
        return s with
        {
            ShouldRandomizeFacilityPokemon = ShouldRandomizeFacilityPokemon,
            ShouldFacilitiesKeepSimilarStrength = ShouldFacilitiesKeepSimilarStrength,
        };
    }

    private void LoadFacility(RandomizerSettings s)
    {
        ShouldRandomizeFacilityPokemon = s.ShouldRandomizeFacilityPokemon;
        ShouldFacilitiesKeepSimilarStrength = s.ShouldFacilitiesKeepSimilarStrength;
    }
}
