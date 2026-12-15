namespace PokeDsStudio.Core.Randomizer;

/// <summary>Background music of the areas.</summary>
public enum MusicMode
{
    Unchanged,
    /// <summary>
    /// 1-to-1 swap of area music: each track (with its day/night or seasonal variants)
    /// is replaced everywhere by one and the same other area track. A town keeps a single theme.
    /// </summary>
    ShuffleMapMusic,
    /// <summary>Each area receives a randomly drawn area track (independently of the others).</summary>
    Random,
}

// Area music (map headers). Fanfares, battle music and music played by scripts do not change.
public sealed partial record RandomizerSettings
{
    public MusicMode MapMusic { get; init; } = MusicMode.Unchanged;
    /// <summary>1-to-1 swap of battle music.</summary>
    public bool BattleMusic { get; init; }
}
