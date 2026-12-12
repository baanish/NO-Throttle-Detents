using NuclearOptionDetents.Core;

namespace NuclearOptionDetents.Config;

internal readonly record struct EffectiveSettings(
    bool Enabled,
    bool DebugLogging,
    bool IndicatorEnabled,
    float ThrottleSensitivity,
    bool IdleEnabled,
    int IdleHoldMilliseconds,
    bool AfterburnerEnabled,
    int AfterburnerHoldMilliseconds,
    bool DoubleTapAfterburner,
    bool DoubleTapAirbrake,
    bool HoldToRelease,
    int DoubleTapMilliseconds,
    float EndpointEpsilon,
    float ResetHysteresis,
    CustomAirframeConfig CustomAirframe)
{
    public EndpointDetents EnabledEndpoints => new(IdleEnabled, AfterburnerEnabled);
    public int IdleDoubleTapMilliseconds => DoubleTapAirbrake ? DoubleTapMilliseconds : 0;
    public int AfterburnerDoubleTapMilliseconds => DoubleTapAfterburner ? DoubleTapMilliseconds : 0;
    public bool IdleHoldReleases => HoldToRelease || !DoubleTapAirbrake;
    public bool AfterburnerHoldReleases => HoldToRelease || !DoubleTapAfterburner;
}
