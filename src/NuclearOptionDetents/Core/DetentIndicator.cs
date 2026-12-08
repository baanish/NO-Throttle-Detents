using System;
using System.Globalization;

namespace NuclearOptionDetents.Core;

/// <summary>HUD detent text derived from runtime state; value equality avoids per-frame string allocations.</summary>
public readonly record struct DetentIndicator(
    string? Endpoint = null,
    double? DryPercent = null,
    int? HoldPercent = null)
{
    public bool Visible => Endpoint is not null || DryPercent.HasValue;

    public static DetentIndicator FromEndpoint(
        in DetentRuntimeSnapshot runtime,
        double idleHoldMilliseconds,
        double afterburnerHoldMilliseconds,
        bool enabled,
        bool idleHoldReleases = true,
        bool afterburnerHoldReleases = true)
    {
        if (!enabled || runtime.IsBypassed || !runtime.IsHeld)
        {
            return default;
        }

        return runtime.IdleHeld
            ? Create("IDLE", null, idleHoldReleases ? runtime.IdleState : EndpointDetentState.Locked,
                runtime.IdleElapsedSeconds, idleHoldMilliseconds)
            : Create("AB", null, afterburnerHoldReleases ? runtime.AfterburnerState : EndpointDetentState.Locked,
                runtime.AfterburnerElapsedSeconds, afterburnerHoldMilliseconds);
    }

    internal static DetentIndicator FromInterior(
        in InteriorDetentSnapshot runtime,
        double holdMilliseconds,
        bool enabled) =>
        enabled && runtime.IsHeld
            ? Create(null, runtime.DryPercent, runtime.State, runtime.ElapsedHoldSeconds, holdMilliseconds)
            : default;

    public override string ToString()
    {
        var boundary = Endpoint ?? (DryPercent is { } dry ? dry.ToString("0.##", CultureInfo.InvariantCulture) + "%" : null);
        return boundary is null ? string.Empty : HoldPercent is { } hold ? $"{boundary} HOLD {hold}%" : $"{boundary} LOCK";
    }

    private static DetentIndicator Create(
        string? endpoint,
        double? dryPercent,
        EndpointDetentState state,
        double elapsedSeconds,
        double holdMilliseconds)
    {
        int? holdPercent = null;
        if (state == EndpointDetentState.Holding)
        {
            var durationSeconds = Math.Max(0, holdMilliseconds) / 1000.0;
            var progress = durationSeconds <= 0 ? 0 : Math.Clamp(elapsedSeconds / durationSeconds, 0, 1);
            holdPercent = (int)Math.Round(progress * 100, MidpointRounding.AwayFromZero);
        }

        return new(endpoint, dryPercent, holdPercent);
    }
}
