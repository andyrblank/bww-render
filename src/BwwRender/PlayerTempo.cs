namespace BwwRender;

/// <summary>The shared tempo rule for tune players.</summary>
public static class PlayerTempo
{
    /// <summary>The slowest tempo the player accepts, in beats per minute.</summary>
    public const int MinTempo = 20;

    /// <summary>The fastest tempo the player accepts, in beats per minute.</summary>
    public const int MaxTempo = 300;

    /// <summary>The tempo used when the tune names none, or one outside the range.</summary>
    public const int Default = 80;

    /// <summary>The tune's own tempo (its TuneTempo header) when it is 20 to 300, else <see cref="Default"/>.</summary>
    /// <param name="fromTune">The tempo the tune's header gives, or null when it has none.</param>
    public static int For(int? fromTune) => fromTune is >= MinTempo and <= MaxTempo ? fromTune.Value : Default;
}
