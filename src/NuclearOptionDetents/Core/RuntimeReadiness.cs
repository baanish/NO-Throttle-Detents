namespace NuclearOptionDetents.Core;

internal readonly record struct RuntimeReadinessInput(
    bool MasterEnabled,
    bool IdleEnabled,
    bool AfterburnerEnabled,
    bool? ThrottleObserverActive,
    bool HasPlayerAircraft,
    bool AirframeSupported,
    bool IsCollective,
    ThrottleInputDevice ThrottleDevice,
    bool AircraftCapabilitiesKnown,
    bool HasAirbrake,
    bool HasAfterburner,
    bool InteriorDetentsEnabled = false,
    bool InteriorDetentsConfigured = false,
    bool RelativeThrottle = false,
    string? ThrottleBypassReason = null,
    (bool Idle, bool Afterburner) Yielded = default);

internal static class RuntimeReadinessPolicy
{
    public static bool AreEnabledCapabilitiesKnown(
        bool hasPreset,
        bool idleEnabled,
        bool afterburnerEnabled,
        bool presetHasAirbrake,
        bool presetHasAfterburner,
        bool airbrakeConfirmed,
        bool afterburnerConfirmed) =>
        hasPreset &&
        (!idleEnabled || !presetHasAirbrake || airbrakeConfirmed) &&
        (!afterburnerEnabled || !presetHasAfterburner || afterburnerConfirmed);

    public static string Evaluate(RuntimeReadinessInput input)
    {
        if (!input.MasterEnabled)
            return "OFF - Mod disabled";
        if (!input.IdleEnabled && !input.AfterburnerEnabled && !input.InteriorDetentsConfigured)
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
        if (input.ThrottleBypassReason is { } reason)
            return $"NOT APPLICABLE - {reason}";
        if (!input.RelativeThrottle && input.ThrottleDevice is ThrottleInputDevice.Analog or ThrottleInputDevice.SplitAnalog)
            return "NOT APPLICABLE - Absolute throttle axis";
        if (!input.RelativeThrottle && input.ThrottleDevice == ThrottleInputDevice.Unknown)
            return "WAITING - Press a throttle key";
        if (input.InteriorDetentsConfigured && !input.InteriorDetentsEnabled)
            return "CAUTION - Custom detent range unavailable";
        if (!input.AircraftCapabilitiesKnown && !input.InteriorDetentsEnabled)
            return "CAUTION - Systems not confirmed";

        var idleApplies = input.IdleEnabled && input.HasAirbrake && !input.Yielded.Idle;
        var afterburnerApplies = input.AfterburnerEnabled && input.HasAfterburner && !input.Yielded.Afterburner;
        var endpoints = (idleApplies, afterburnerApplies) switch
        {
            (true, true) => "Detected airbrake and afterburner",
            (true, false) => "Detected airbrake",
            (false, true) => "Detected afterburner",
            _ => null,
        };
        if (input.InteriorDetentsEnabled)
            return endpoints is null ? "Custom detents enabled" : $"{endpoints} | Custom detents enabled";

        return endpoints ?? (!input.HasAirbrake && !input.HasAfterburner
            ? "NOT APPLICABLE - No matching capability"
            : "OFF - Matching detent disabled");
    }
}
