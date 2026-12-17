using System;
using System.Reflection;
using HarmonyLib;
using NuclearOptionDetents.Core;

namespace NuclearOptionDetents.Compatibility;

internal static class ThrottleGaugeData
{
    private static readonly MethodInfo? GetParameters = AccessTools.DeclaredMethod(
        typeof(Aircraft), "GetAircraftParameters", Type.EmptyTypes);
    private static readonly FieldInfo? AirbrakeField = AccessTools.DeclaredField(typeof(ThrottleGauge), "airbrake");
    private static readonly FieldInfo? AfterburnerField = AccessTools.DeclaredField(typeof(ThrottleGauge), "afterburner");
    private static readonly FieldInfo? RegionsField = AccessTools.DeclaredField(typeof(ThrottleGauge), "throttleRegions");
    private static readonly Type? RegionType = RegionsField?.FieldType.GetElementType();
    private static readonly FieldInfo? ShowPercentField = RegionType is null ? null : AccessTools.DeclaredField(RegionType, "showPercent");
    private static readonly FieldInfo? StartField = RegionType is null ? null : AccessTools.DeclaredField(RegionType, "start");
    private static readonly FieldInfo? EndField = RegionType is null ? null : AccessTools.DeclaredField(RegionType, "end");

    public static (bool Airbrake, float? Afterburner)? ReadEndpointHints(Aircraft aircraft)
    {
        var parameters = GetParameters?.Invoke(aircraft, null) as AircraftParameters;
        var extras = parameters != null && parameters.takeoffDistance > 0f ? parameters.HUDExtras : null;
        var gauge = extras != null ? extras.GetComponentInChildren<ThrottleGauge>(true) : null;
        if (gauge == null || AirbrakeField?.GetValue(gauge) is not bool airbrake ||
            AfterburnerField?.GetValue(gauge) is not bool afterburner)
        {
            return null;
        }

        float? boundary = null;
        if (afterburner && RegionsField?.GetValue(gauge) is Array { Length: > 0 } regions &&
            regions.GetValue(regions.Length - 1) is { } finalRegion &&
            StartField?.GetValue(finalRegion) is float start && EndField?.GetValue(finalRegion) is float end &&
            start > DetentRuntime.InwardOffset && start < end && end <= 1f)
        {
            boundary = start;
        }

        return (airbrake, boundary);
    }

    public static bool TryGetDryDisplayRange(ThrottleGauge gauge, out double start, out double end)
    {
        start = 0;
        end = 1;
        if (RegionsField?.GetValue(gauge) is not Array regions)
        {
            return false;
        }

        // A gauge without regions, such as the C-75's, shows the whole throttle travel as 0 to 100%.
        if (regions.Length == 0)
        {
            return true;
        }

        foreach (var region in regions)
        {
            if (region is not null && ShowPercentField?.GetValue(region) is true &&
                StartField?.GetValue(region) is float candidateStart && EndField?.GetValue(region) is float candidateEnd &&
                candidateEnd > candidateStart && candidateStart <= 0.5f && candidateEnd >= 0.5f)
            {
                start = candidateStart;
                end = candidateEnd;
                return true;
            }
        }

        return false;
    }
}
