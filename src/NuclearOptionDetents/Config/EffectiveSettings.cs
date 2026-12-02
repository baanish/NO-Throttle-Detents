using System;
using NuclearOptionDetents.Core;

namespace NuclearOptionDetents.Config;

/// <summary>Clamped snapshot of the config file; value equality tells the runtime when a live edit needs reconfiguration.</summary>
internal readonly struct EffectiveSettings : IEquatable<EffectiveSettings>
{
    public EffectiveSettings(
        bool enabled,
        bool debugLogging,
        bool indicatorEnabled,
        float throttleSensitivity,
        bool idleEnabled,
        int idleHoldMilliseconds,
        bool afterburnerEnabled,
        int afterburnerHoldMilliseconds,
        bool doubleTapAfterburner,
        bool doubleTapAirbrake,
        bool holdToRelease,
        int doubleTapMilliseconds,
        float endpointEpsilon,
        float resetHysteresis,
        CustomAirframeConfig customAirframe)
    {
        (Enabled, DebugLogging, IndicatorEnabled, ThrottleSensitivity, IdleEnabled, IdleHoldMilliseconds, AfterburnerEnabled,
            AfterburnerHoldMilliseconds, DoubleTapAfterburner, DoubleTapAirbrake, HoldToRelease, DoubleTapMilliseconds,
            EndpointEpsilon, ResetHysteresis, CustomAirframe) =
            (enabled, debugLogging, indicatorEnabled, throttleSensitivity, idleEnabled, idleHoldMilliseconds, afterburnerEnabled,
                afterburnerHoldMilliseconds, doubleTapAfterburner, doubleTapAirbrake, holdToRelease, doubleTapMilliseconds,
                endpointEpsilon, resetHysteresis, customAirframe);
    }

    public bool Enabled { get; }
    public bool DebugLogging { get; }
    public bool IndicatorEnabled { get; }
    /// <summary>Relative-throttle travel multiplier; exactly 1 means vanilla and skips the sensitivity path entirely.</summary>
    public float ThrottleSensitivity { get; }
    public bool IdleEnabled { get; }
    public int IdleHoldMilliseconds { get; }
    public bool AfterburnerEnabled { get; }
    public int AfterburnerHoldMilliseconds { get; }
    public bool DoubleTapAfterburner { get; }
    public bool DoubleTapAirbrake { get; }
    public bool HoldToRelease { get; }
    /// <summary>Release-to-press gap that lets a second tap skip an endpoint hold; only the toggles turn double tap off.</summary>
    public int DoubleTapMilliseconds { get; }
    /// <summary>Per-end window for <see cref="DetentRuntime"/>, where 0 means that end has no double tap.</summary>
    public int IdleDoubleTapMilliseconds => DoubleTapAirbrake ? DoubleTapMilliseconds : 0;
    public int AfterburnerDoubleTapMilliseconds => DoubleTapAfterburner ? DoubleTapMilliseconds : 0;
    /// <summary>
    /// Whether a held key passes an end after its hold time. Hold to Release off stops that only where double tap is on:
    /// an end without double tap always keeps its hold, so the throttle can never stick at a stop.
    /// </summary>
    public bool IdleHoldReleases => HoldToRelease || !DoubleTapAirbrake;
    public bool AfterburnerHoldReleases => HoldToRelease || !DoubleTapAfterburner;
    public float EndpointEpsilon { get; }
    public float ResetHysteresis { get; }
    public CustomAirframeConfig CustomAirframe { get; }

    public bool Equals(EffectiveSettings other) =>
        Enabled == other.Enabled &&
        DebugLogging == other.DebugLogging &&
        IndicatorEnabled == other.IndicatorEnabled &&
        ThrottleSensitivity.Equals(other.ThrottleSensitivity) &&
        IdleEnabled == other.IdleEnabled &&
        IdleHoldMilliseconds == other.IdleHoldMilliseconds &&
        AfterburnerEnabled == other.AfterburnerEnabled &&
        AfterburnerHoldMilliseconds == other.AfterburnerHoldMilliseconds &&
        DoubleTapAfterburner == other.DoubleTapAfterburner &&
        DoubleTapAirbrake == other.DoubleTapAirbrake &&
        HoldToRelease == other.HoldToRelease &&
        DoubleTapMilliseconds == other.DoubleTapMilliseconds &&
        EndpointEpsilon.Equals(other.EndpointEpsilon) &&
        ResetHysteresis.Equals(other.ResetHysteresis) &&
        CustomAirframe.Equals(other.CustomAirframe);

    public override bool Equals(object? obj) => obj is EffectiveSettings other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            var hash = Enabled ? 1 : 0;
            hash = (hash * 397) ^ (DebugLogging ? 1 : 0);
            hash = (hash * 397) ^ (IndicatorEnabled ? 1 : 0);
            hash = (hash * 397) ^ ThrottleSensitivity.GetHashCode();
            hash = (hash * 397) ^ (IdleEnabled ? 1 : 0);
            hash = (hash * 397) ^ IdleHoldMilliseconds;
            hash = (hash * 397) ^ (AfterburnerEnabled ? 1 : 0);
            hash = (hash * 397) ^ AfterburnerHoldMilliseconds;
            hash = (hash * 397) ^ (DoubleTapAfterburner ? 1 : 0);
            hash = (hash * 397) ^ (DoubleTapAirbrake ? 1 : 0);
            hash = (hash * 397) ^ (HoldToRelease ? 1 : 0);
            hash = (hash * 397) ^ DoubleTapMilliseconds;
            hash = (hash * 397) ^ EndpointEpsilon.GetHashCode();
            hash = (hash * 397) ^ ResetHysteresis.GetHashCode();
            return (hash * 397) ^ CustomAirframe.GetHashCode();
        }
    }

}
