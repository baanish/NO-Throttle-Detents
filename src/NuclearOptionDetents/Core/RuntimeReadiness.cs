namespace NuclearOptionDetents.Core;

internal readonly record struct EndpointDetents(bool Idle, bool Afterburner)
{
    public bool Any => Idle || Afterburner;

    public EndpointDetents Intersect(EndpointDetents other) =>
        new(Idle && other.Idle, Afterburner && other.Afterburner);

    public (EndpointDetents Local, EndpointDetents Yielded) Resolve(EndpointDetents confirmed, EndpointDetents claimed)
    {
        var configured = Intersect(confirmed);
        var local = new EndpointDetents(configured.Idle && !claimed.Idle, configured.Afterburner && !claimed.Afterburner);
        return (local, configured.Intersect(claimed));
    }
}

internal enum ThrottleObserverState
{
    Starting,
    Unavailable,
    Active,
}

internal enum ThrottleInputState
{
    Unobserved,
    Absolute,
    Relative,
}

internal enum CustomDetentState
{
    NotConfigured,
    RangeUnavailable,
    Enabled,
}

internal readonly record struct RuntimeReadinessInput(
    bool MasterEnabled,
    EndpointDetents Enabled,
    ThrottleObserverState ThrottleObserver,
    bool HasPlayerAircraft,
    bool AirframeSupported,
    bool IsCollective,
    ThrottleInputState ThrottleInput,
    EndpointDetents? Expected,
    EndpointDetents Confirmed,
    EndpointDetents Yielded = default,
    CustomDetentState CustomDetents = CustomDetentState.NotConfigured,
    bool ForeignThrottle = false);

internal static class RuntimeReadinessPolicy
{
    public static string Evaluate(RuntimeReadinessInput input)
    {
        if (!input.MasterEnabled)
            return "OFF - Mod disabled";
        if (!input.Enabled.Any && input.CustomDetents == CustomDetentState.NotConfigured)
            return "OFF - Both detents disabled";
        if (input.ThrottleObserver == ThrottleObserverState.Starting)
            return "WAITING - Mod is starting";
        if (input.ThrottleObserver == ThrottleObserverState.Unavailable)
            return "NO - Throttle observer unavailable";
        if (!input.HasPlayerAircraft)
            return "WAITING - Start or resume a flight";
        if (!input.AirframeSupported)
            return "UNSUPPORTED - Not in preset";
        if (input.IsCollective)
            return "NOT APPLICABLE - Collective aircraft";
        if (input.ForeignThrottle)
            return "NOT APPLICABLE - Another mod is controlling throttle";
        if (input.ThrottleInput == ThrottleInputState.Absolute)
            return "NOT APPLICABLE - Absolute throttle axis";
        if (input.ThrottleInput == ThrottleInputState.Unobserved)
            return "WAITING - Press a throttle key";
        if (input.CustomDetents == CustomDetentState.RangeUnavailable)
            return "CAUTION - Custom detent range unavailable";

        var capabilitiesKnown = input.Expected is { } expected &&
            (!input.Enabled.Idle || !expected.Idle || input.Confirmed.Idle) &&
            (!input.Enabled.Afterburner || !expected.Afterburner || input.Confirmed.Afterburner);
        var customDetentsEnabled = input.CustomDetents == CustomDetentState.Enabled;
        if (!capabilitiesKnown && !customDetentsEnabled)
            return "CAUTION - Systems not confirmed";

        var (local, _) = input.Enabled.Resolve(input.Confirmed, input.Yielded);
        var endpoints = local switch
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
        if (yielded is not null)
        {
            if (endpoints is null && !customDetentsEnabled)
                return $"NOT APPLICABLE - {yielded}";
            endpoints = endpoints is null ? yielded : $"{endpoints} | {yielded}";
        }
        if (customDetentsEnabled)
            return endpoints is null ? "Custom detents enabled" : $"{endpoints} | Custom detents enabled";

        return endpoints ?? (!input.Confirmed.Any
            ? "NOT APPLICABLE - No matching capability"
            : "OFF - Matching detent disabled");
    }
}
