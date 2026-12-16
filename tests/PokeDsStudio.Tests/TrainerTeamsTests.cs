using PokeDsStudio.Core;
using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.Tests;

/// <summary>Places of the battles and rematches.</summary>
public class TrainerTeamsTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        return TestRoms.Accept(string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, name + ".nds"));
    }

    // first = first team of the character, later = rematch.
    [Theory]
    [InlineData("platinum", 267, 870, "Pokémon League")] // Cynthia
    [InlineData("heartgold", 20, 712, "Saffron City")] // Falkner, at the Dojo
    [InlineData("heartgold", 244, 701, "Pokémon League")] // Lance
    [InlineData("black", 228, 563, "Pokémon League")] // Shauntal
    [InlineData("black2", 38, 143, "Pokémon League")]
    public void Rematch_IsFoundWithItsPlace(string name, int first, int later, string place)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var teams = new TrainerTeams(RomProject.Open(path));
        Assert.True(teams.IsRematch(later));
        Assert.False(teams.IsRematch(first));
        Assert.Contains(first, teams.TeamsOf(later));
        Assert.Contains(place, teams.PlacesOf(later));
    }

    [Theory]
    [InlineData("diamond", 1, "Route 202")] // Youngster Tristan
    [InlineData("heartgold", 8, "Route 30")] // Youngster Joey
    [InlineData("black", 1, "Route 2")] // Youngster Jimmy
    [InlineData("black2", 164, "Route 20")] // Youngster Terrell
    public void PlaceOfACharacterOnTheMap(string name, int trainer, string place)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        Assert.Contains(place, new TrainerTeams(RomProject.Open(path)).PlacesOf(trainer));
    }
}
