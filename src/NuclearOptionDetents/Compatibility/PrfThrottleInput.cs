using System;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOptionDetents.Core;

namespace NuclearOptionDetents.Compatibility;

internal sealed record PrfThrottleInput(
    Func<float, float> RelativeInput,
    Func<bool> DigitalIsRelative,
    Func<bool> SplitAxisIsRelative,
    Func<EndpointDetents> ActiveDetents)
{
    public static PrfThrottleInput? TryBind(Type type)
    {
        try
        {
            if (AccessTools.DeclaredMethod(type, "GetRelativeInput", new[] { typeof(float) }) is not { } input ||
                AccessTools.DeclaredMethod(type, "ShouldUseRelativeHandling") is not { IsStatic: true } relative ||
                relative.ReturnType != typeof(bool) ||
                relative.GetParameters() is not [{ ParameterType.IsEnum: true } mode])
            {
                return null;
            }

            var enabled = AccessTools.DeclaredField(type, "_relativeThrottleDetents");
            var duration = AccessTools.DeclaredField(type, "_relativeDetentHoldMilliseconds");
            var airbrake = AccessTools.DeclaredField(type, "_hasAirbrakeDetent");
            var afterburner = AccessTools.DeclaredField(type, "_hasAfterburnerDetent");
            Func<EndpointDetents> detents = static () => default;
            if (enabled is not null || duration is not null || airbrake is not null || afterburner is not null)
            {
                if (enabled?.GetValue(null) is not ConfigEntry<bool> toggle ||
                    duration?.GetValue(null) is not ConfigEntry<int> hold ||
                    airbrake is not { IsStatic: true } || airbrake.FieldType != typeof(bool) ||
                    afterburner is not { IsStatic: true } || afterburner.FieldType != typeof(bool))
                {
                    return null;
                }
                detents = () => toggle.Value && hold.Value > 0
                    ? new EndpointDetents(Idle: (bool)airbrake.GetValue(null)!, Afterburner: (bool)afterburner.GetValue(null)!)
                    : default;
            }

            Func<bool> RelativeFor(string name)
            {
                var arguments = new[] { Enum.Parse(mode.ParameterType, name) };
                return () => (bool)relative.Invoke(null, arguments)!;
            }
            return new PrfThrottleInput(
                (Func<float, float>)input.CreateDelegate(typeof(Func<float, float>)),
                RelativeFor("IncrementalButton"), RelativeFor("IncrementalAxis"), detents);
        }
        catch (Exception exception)
        {
            RuntimeController.ReportPatchFailure("PRF ThrottleInputFix", exception);
            return null;
        }
    }
}
