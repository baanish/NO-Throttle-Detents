using System;
using System.Linq.Expressions;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOptionDetents.Core;

namespace NuclearOptionDetents.Compatibility;

internal sealed record PrfThrottleInput(
    ConfigEntry<bool> DetentsEnabled,
    ConfigEntry<int> DetentHold,
    Func<float, float> RelativeInput,
    Func<bool> DigitalIsRelative,
    Func<bool> SplitAxisIsRelative,
    Func<bool> HasAirbrakeDetent,
    Func<bool> HasAfterburnerDetent)
{
    public (bool Idle, bool Afterburner) ActiveDetents() =>
        DetentsEnabled.Value && DetentHold.Value > 0
            ? (HasAirbrakeDetent(), HasAfterburnerDetent())
            : default;

    public static PrfThrottleInput? TryBind(Type type)
    {
        try
        {
            if (AccessTools.DeclaredField(type, "_relativeThrottleDetents")?.GetValue(null) is not ConfigEntry<bool> enabled ||
                AccessTools.DeclaredField(type, "_relativeDetentHoldMilliseconds")?.GetValue(null) is not ConfigEntry<int> hold ||
                AccessTools.DeclaredMethod(type, "GetRelativeInput", new[] { typeof(float) }) is not { } input ||
                AccessTools.DeclaredMethod(type, "ShouldUseRelativeHandling") is not { } relative ||
                AccessTools.DeclaredField(type, "_hasAirbrakeDetent") is not { IsStatic: true } airbrake ||
                AccessTools.DeclaredField(type, "_hasAfterburnerDetent") is not { IsStatic: true } afterburner)
            {
                return null;
            }

            var kind = relative.GetParameters()[0].ParameterType;
            Func<bool> RelativeFor(string name) => Expression.Lambda<Func<bool>>(
                Expression.Call(relative, Expression.Constant(Enum.Parse(kind, name), kind))).Compile();
            return new PrfThrottleInput(enabled, hold,
                (Func<float, float>)input.CreateDelegate(typeof(Func<float, float>)),
                RelativeFor("IncrementalButton"), RelativeFor("IncrementalAxis"),
                Expression.Lambda<Func<bool>>(Expression.Field(null, airbrake)).Compile(),
                Expression.Lambda<Func<bool>>(Expression.Field(null, afterburner)).Compile());
        }
        catch (Exception exception)
        {
            RuntimeController.ReportPatchFailure("PRF ThrottleInputFix", exception);
            return null;
        }
    }
}
