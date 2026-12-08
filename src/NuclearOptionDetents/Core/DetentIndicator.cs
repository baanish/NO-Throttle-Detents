using System;
using System.Globalization;

namespace NuclearOptionDetents.Core;

/// <summary>One boundary's HUD row: whether to draw it, its lock state, and release-hold progress in 0..1.</summary>
public readonly struct DetentIndicatorLine
{
    internal DetentIndicatorLine(
        bool visible,
        EndpointDetentState state,
        double progress,
        double boundaryPercent = 0)
    {
        Visible = visible;
        State = state;
        Progress = progress;
        BoundaryPercent = boundaryPercent;
    }

    public bool Visible { get; }
    public EndpointDetentState State { get; }
    public double Progress { get; }
    public double BoundaryPercent { get; }
}

/// <summary>What the HUD should show this frame for endpoint or custom detents.</summary>
public readonly struct DetentIndicatorSnapshot
{
    internal DetentIndicatorSnapshot(
        DetentIndicatorLine idle,
        DetentIndicatorLine afterburner,
        DetentIndicatorLine interior = default)
    {
        Idle = idle;
        Afterburner = afterburner;
        Interior = interior;
    }

    public DetentIndicatorLine Idle { get; }
    public DetentIndicatorLine Afterburner { get; }
    public DetentIndicatorLine Interior { get; }
    public bool Visible => Idle.Visible || Afterburner.Visible || Interior.Visible;

    public static DetentIndicatorSnapshot Hidden => new(default, default);
}

/// <summary>Derives HUD visibility from runtime state only; it touches no Unity object, so it stays testable off-engine.</summary>
public static class DetentIndicatorPolicy
{
    /// <summary>
    /// Shows a boundary only while the throttle is parked against it and the detent is still locked.
    /// Anything that makes this frame vanilla (indicator off, bypassed runtime, no boundary hold)
    /// hides both rows, so the HUD never claims a detent the runtime is not applying.
    /// </summary>
    public static DetentIndicatorSnapshot Evaluate(
        in DetentRuntimeSnapshot runtime,
        double throttle,
        double idleBoundary,
        double afterburnerBoundary,
        double endpointEpsilon,
        double idleHoldMilliseconds,
        double afterburnerHoldMilliseconds,
        bool enabled,
        bool boundaryHeld,
        bool idleApplies,
        bool afterburnerApplies,
        bool idleHoldReleases = true,
        bool afterburnerHoldReleases = true)
    {
        if (!enabled || !boundaryHeld || runtime.IsBypassed)
        {
            return DetentIndicatorSnapshot.Hidden;
        }

        var epsilon = Math.Max(0, endpointEpsilon);
        var idleVisible = idleApplies &&
                          runtime.IdleState != EndpointDetentState.Unlocked &&
                          throttle <= idleBoundary + epsilon;
        var afterburnerVisible = afterburnerApplies &&
                                 runtime.AfterburnerState != EndpointDetentState.Unlocked &&
                                 throttle >= afterburnerBoundary - epsilon;
        return new DetentIndicatorSnapshot(
            new DetentIndicatorLine(
                idleVisible,
                idleHoldReleases ? runtime.IdleState : EndpointDetentState.Locked,
                Progress(runtime.IdleElapsedSeconds, idleHoldMilliseconds)),
            new DetentIndicatorLine(
                afterburnerVisible,
                afterburnerHoldReleases ? runtime.AfterburnerState : EndpointDetentState.Locked,
                Progress(runtime.AfterburnerElapsedSeconds, afterburnerHoldMilliseconds)));
    }

    internal static DetentIndicatorSnapshot EvaluateInterior(
        in InteriorDetentSnapshot runtime,
        double holdMilliseconds,
        bool enabled)
    {
        if (!enabled || !runtime.IsHeld)
        {
            return DetentIndicatorSnapshot.Hidden;
        }

        return new DetentIndicatorSnapshot(
            default,
            default,
            new DetentIndicatorLine(
                visible: true,
                runtime.State,
                Progress(runtime.ElapsedHoldSeconds, holdMilliseconds),
                runtime.DryPercent));
    }

    /// <summary>Elapsed fraction of the configured release hold; a zero-length hold reports no progress rather than a full bar.</summary>
    private static double Progress(double elapsedSeconds, double holdMilliseconds)
    {
        var durationSeconds = Math.Max(0, holdMilliseconds) / 1000.0;
        if (durationSeconds <= 0)
        {
            return 0;
        }

        return Math.Max(0, Math.Min(1, elapsedSeconds / durationSeconds));
    }
}

internal readonly record struct DetentIndicatorText(string? Endpoint, double? DryPercent, int? HoldPercent)
{
    public static DetentIndicatorText FromSnapshot(in DetentIndicatorSnapshot snapshot)
    {
        if (snapshot.Idle.Visible)
        {
            return FromLine(snapshot.Idle, "IDLE");
        }
        if (snapshot.Afterburner.Visible)
        {
            return FromLine(snapshot.Afterburner, "AB");
        }

        return snapshot.Interior.Visible ? FromLine(snapshot.Interior, null) : default;
    }

    public override string ToString()
    {
        var boundary = Endpoint ?? (DryPercent is { } dry ? dry.ToString("0.##", CultureInfo.InvariantCulture) + "%" : null);
        return boundary is null ? string.Empty : HoldPercent is { } hold ? $"{boundary} HOLD {hold}%" : $"{boundary} LOCK";
    }

    private static DetentIndicatorText FromLine(in DetentIndicatorLine line, string? endpoint) =>
        new(endpoint, endpoint is null ? line.BoundaryPercent : null,
            line.State == EndpointDetentState.Holding
                ? (int)Math.Round(Math.Max(0, Math.Min(1, line.Progress)) * 100, MidpointRounding.AwayFromZero)
                : null);
}
