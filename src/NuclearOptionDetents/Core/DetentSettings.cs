namespace NuclearOptionDetents.Core;

/// <summary>The settings the detents use, read from the config every frame so a change applies to a hold in progress.</summary>
internal readonly record struct DetentSettings(
    bool Enabled,
    double Sensitivity,
    EndpointSettings Idle,
    EndpointSettings Afterburner,
    double EndpointEpsilon,
    double ResetHysteresis);

/// <param name="HoldSeconds">How long a push must last to pass the detent. A shorter press can be the first tap of a double tap.</param>
/// <param name="DoubleTapSeconds">The longest gap between two taps that passes the detent, or null when double tap is off.</param>
/// <param name="HoldReleases">False when only a double tap passes the detent.</param>
internal readonly record struct EndpointSettings(bool Enabled, double HoldSeconds, double? DoubleTapSeconds, bool HoldReleases)
{
    /// <summary>
    /// Turning Hold to Release off only affects a detent with double tap on, and never one with a zero hold time:
    /// anything else would leave a detent the player cannot pass.
    /// </summary>
    public static EndpointSettings From(
        bool enabled, int holdMilliseconds, bool doubleTap, int doubleTapMilliseconds, bool holdToRelease) =>
        new(enabled,
            holdMilliseconds / 1000.0,
            doubleTap ? doubleTapMilliseconds / 1000.0 : null,
            holdToRelease || !doubleTap || holdMilliseconds == 0);
}
