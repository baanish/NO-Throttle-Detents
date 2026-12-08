using System;
using System.Linq.Expressions;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOptionDetents.Core;

namespace NuclearOptionDetents.Compatibility;

internal sealed record PrfThrottleInput(
    Func<float, float> RelativeInput,
    Func<bool> DigitalIsRelative,
    Func<bool> SplitAxisIsRelative,
    Func<(bool Idle, bool Afterburner)> ActiveDetents)
{
    public static PrfThrottleInput? TryBind(Type type)
    {
        try
        {
            if (AccessTools.DeclaredMethod(type, "GetRelativeInput", new[] { typeof(float) }) is not { } input ||
                AccessTools.DeclaredMethod(type, "ShouldUseRelativeHandling") is not { } relative)
            {
                return null;
            }

            var enabled = AccessTools.DeclaredField(type, "_relativeThrottleDetents");
            var duration = AccessTools.DeclaredField(type, "_relativeDetentHoldMilliseconds");
            var airbrake = AccessTools.DeclaredField(type, "_hasAirbrakeDetent");
            var afterburner = AccessTools.DeclaredField(type, "_hasAfterburnerDetent");
            Func<(bool Idle, bool Afterburner)> detents = static () => default;
            if (enabled is not null || duration is not null || airbrake is not null || afterburner is not null)
            {
                if (enabled?.GetValue(null) is not ConfigEntry<bool> toggle ||
                    duration?.GetValue(null) is not ConfigEntry<int> hold ||
                    airbrake is not { IsStatic: true } || afterburner is not { IsStatic: true })
                {
                    return null;
                }
                static Func<bool> ReadFlag(FieldInfo field) =>
                    Expression.Lambda<Func<bool>>(Expression.Field(null, field)).Compile();
                var hasAirbrake = ReadFlag(airbrake);
                var hasAfterburner = ReadFlag(afterburner);
                detents = () => toggle.Value && hold.Value > 0 ? (hasAirbrake(), hasAfterburner()) : default;
            }

            var kind = relative.GetParameters()[0].ParameterType;
            Func<bool> RelativeFor(string name) => Expression.Lambda<Func<bool>>(
                Expression.Call(relative, Expression.Constant(Enum.Parse(kind, name), kind))).Compile();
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
