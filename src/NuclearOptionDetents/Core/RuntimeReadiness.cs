namespace NuclearOptionDetents.Core;

internal readonly record struct EndpointDetents(bool Idle, bool Afterburner)
{
    public bool Any => Idle || Afterburner;
}

internal readonly record struct RuntimeReadinessInput(
    bool MasterEnabled,
    EndpointDetents Enabled,
    bool? ThrottleObserverActive,
    bool HasPlayerAircraft,
    bool AirframeSupported,
    bool IsCollective,
    bool? RelativeInput,
    EndpointDetents? Expected,
    EndpointDetents Confirmed,
    EndpointDetents Yielded = default,
    bool? CustomDetents = null,
    bool ForeignThrottle = false);

internal static class RuntimeReadinessPolicy
{
    public static string Evaluate(RuntimeReadinessInput input)
    {
        if (!input.MasterEnabled)
            return "OFF - Mod disabled";
        if (!input.Enabled.Any && input.CustomDetents is null)
            return "OFF - Both detents disabled";
        if (input.ThrottleObserverActive is null)
            return "WAITING - Mod is starting";
        if (input.ThrottleObserverActive == false)
            return "NO - Throttle observer unavailable";
        if (!input.HasPlayerAircraft)
            return "WAITING - Start or resume a flight";
        if (!input.AirframeSupported)
            return "UNSUPPORTED - Not in preset";
        if (input.IsCollective)
            return "NOT APPLICABLE - Collective aircraft";
        if (input.ForeignThrottle)
            return "NOT APPLICABLE - Another mod is controlling throttle";
        if (input.RelativeInput == false)
            return "NOT APPLICABLE - Absolute throttle axis";
        if (input.RelativeInput is null)
            return "WAITING - Press a throttle key";
        if (input.CustomDetents == false)
            return "CAUTION - Custom detent range unavailable";

        var capabilitiesKnown = input.Expected is { } expected &&
            (!input.Enabled.Idle || !expected.Idle || input.Confirmed.Idle) &&
            (!input.Enabled.Afterburner || !expected.Afterburner || input.Confirmed.Afterburner);
        if (!capabilitiesKnown && input.CustomDetents != true)
            return "CAUTION - Systems not confirmed";

        var idleApplies = input.Enabled.Idle && input.Confirmed.Idle && !input.Yielded.Idle;
        var afterburnerApplies = input.Enabled.Afterburner && input.Confirmed.Afterburner && !input.Yielded.Afterburner;
        var endpoints = (idleApplies, afterburnerApplies) switch
        {
            (true, true) => "Detected airbrake and afterburner",
            (true, false) => "Detected airbrake",
            (false, true) => "Detected afterburner",
            _ => null,
        };
        var yielded = (input.Yielded.Idle, input.Yielded.Afterburner) switch
        {
            (true, true) => "Airbrake and afterburner (PauelsRandomFixes)",
            (true, false) => "Airbrake (PauelsRandomFixes)",
            (false, true) => "Afterburner (PauelsRandomFixes)",
            _ => null,
        };
        if (endpoints is null && yielded is not null && input.CustomDetents != true)
            return $"NOT APPLICABLE - {yielded}";
        if (yielded is not null)
            endpoints = endpoints is null ? yielded : $"{endpoints} | {yielded}";
        if (input.CustomDetents == true)
            return endpoints is null ? "Custom detents enabled" : $"{endpoints} | Custom detents enabled";

        return endpoints ?? (!input.Confirmed.Any
            ? "NOT APPLICABLE - No matching capability"
            : "OFF - Matching detent disabled");
    }
}
