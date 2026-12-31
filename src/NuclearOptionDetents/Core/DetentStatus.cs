namespace NuclearOptionDetents.Core;

/// <summary>The status line in the F1 menu: what works on the current aircraft, or the first thing that stops it.</summary>
internal static class DetentStatus
{
    public static string Describe(bool patched, in DetentSettings settings, SeatedAircraft? aircraft)
    {
        if (!settings.Enabled)
            return "OFF - Mod disabled";
        if (!settings.Idle.Enabled && !settings.Afterburner.Enabled && aircraft is not { CustomDetentCount: > 0 })
            return "OFF - Both detents disabled";
        if (!patched)
            return "NO - Throttle observer unavailable";
        if (aircraft is null)
            return "WAITING - Start or resume a flight";
        if (!aircraft.IsSupported)
            return "UNSUPPORTED - Not in preset";
        if (aircraft.IsCollective)
            return "NOT APPLICABLE - Collective aircraft";

        var frame = aircraft.LastFrame;
        if (frame.ForeignControl)
            return "NOT APPLICABLE - Another mod is controlling throttle";
        if (!frame.Relative)
            return frame.Device == ThrottleDevice.Unknown
                ? "WAITING - Press a throttle key"
                : "NOT APPLICABLE - Absolute throttle axis";

        var layout = aircraft.Detents.Layout;
        var custom = layout.Custom.Count > 0;
        if (aircraft.CustomDetentCount > 0 && !custom)
            return "CAUTION - Custom detent range unavailable";

        var idle = settings.Idle.Enabled && layout.Idle.HasValue;
        var afterburner = settings.Afterburner.Enabled && layout.Afterburner.HasValue;
        var confirmed = aircraft.Systems is { } systems &&
            (idle || !settings.Idle.Enabled || !systems.HasAirbrake) &&
            (afterburner || !settings.Afterburner.Enabled || systems.Afterburner is null);
        if (!confirmed && !custom)
            return "CAUTION - Systems not confirmed";

        var pauels = frame.HeldByPauels;
        var own = (idle && !pauels.Idle, afterburner && !pauels.Afterburner) switch
        {
            (true, true) => "Detected airbrake and afterburner",
            (true, false) => "Detected airbrake",
            (false, true) => "Detected afterburner",
            _ => null,
        };
        var yielded = (idle && pauels.Idle, afterburner && pauels.Afterburner) switch
        {
            (true, true) => "Airbrake and afterburner (PauelsRandomFixes)",
            (true, false) => "Airbrake (PauelsRandomFixes)",
            (false, true) => "Afterburner (PauelsRandomFixes)",
            _ => null,
        };
        if (own is not null || custom)
            return string.Join(" | ", new[] { own, yielded, custom ? "Custom detents enabled" : null }.Where(part => part is not null));
        if (yielded is not null)
            return $"NOT APPLICABLE - {yielded}";
        return layout.Idle is null && layout.Afterburner is null
            ? "NOT APPLICABLE - No matching capability"
            : "OFF - Matching detent disabled";
    }
}
