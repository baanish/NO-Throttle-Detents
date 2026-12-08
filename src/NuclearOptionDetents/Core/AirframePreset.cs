using System;
using System.Collections.Generic;

namespace NuclearOptionDetents.Core;

/// <summary>
/// Explicit compatibility data for one Nuclear Option airframe.
/// </summary>
internal sealed class AirframePreset
{
    public AirframePreset(
        string id,
        string displayName,
        bool collective,
        AirbrakePath airbrakePath,
        bool hasAfterburner,
        float? idleAirbrakeBoundary,
        int? afterburnerNozzleCount,
        float? afterburnerStart,
        float? afterburnerEnd,
        float? afterburnerDetentBoundary = null)
    {
        (Id, DisplayName, Collective, AirbrakePath, HasAfterburner,
            IdleAirbrakeBoundary, AfterburnerNozzleCount, AfterburnerStart, AfterburnerEnd) =
            (id, displayName, collective, airbrakePath, hasAfterburner,
            idleAirbrakeBoundary, afterburnerNozzleCount, afterburnerStart, afterburnerEnd);
        AfterburnerDetentBoundary = afterburnerDetentBoundary ?? afterburnerStart;
    }

    public string Id { get; }

    public string DisplayName { get; }

    public bool Collective { get; }

    public AirbrakePath AirbrakePath { get; }

    public bool HasAirbrake => AirbrakePath != NuclearOptionDetents.Core.AirbrakePath.None;

    public bool HasAfterburner { get; }

    public float? IdleAirbrakeBoundary { get; }

    public int? AfterburnerNozzleCount { get; }

    public float? AfterburnerStart { get; }

    public float? AfterburnerEnd { get; }

    public float? AfterburnerDetentBoundary { get; }
}

internal enum AirbrakePath
{
    None = 0,
    Component = 1,
    Split = 2,
}

/// <summary>
/// Read-only afterburner data for one local JetNozzle. A range is deliberately
/// represented per stage so compatibility cannot be established by an aggregate
/// min/max that hides a mismatched or unpinned stage.
/// </summary>
internal readonly struct AfterburnerRangeSample
{
    public AfterburnerRangeSample(float start, float end)
    {
        (Start, End) = (start, end);
    }

    public float Start { get; }
    public float End { get; }
}

internal readonly struct AfterburnerNozzleSample
{
    public AfterburnerNozzleSample(
        bool capabilityReadable,
        bool hasAfterburner,
        bool rangesReadable,
        IReadOnlyList<AfterburnerRangeSample> ranges)
    {
        (CapabilityReadable, HasAfterburner, RangesReadable, Ranges) =
            (capabilityReadable, hasAfterburner, rangesReadable, ranges);
    }

    public bool CapabilityReadable { get; }
    public bool HasAfterburner { get; }
    public bool RangesReadable { get; }
    public IReadOnlyList<AfterburnerRangeSample> Ranges { get; }
}

internal static class AfterburnerCompatibility
{
    public static float ResolveDetentBoundary(
        AirframePreset? preset,
        bool liveRangeConfirmed,
        float liveStart)
    {
        var presetStart = Math.Min(preset?.AfterburnerDetentBoundary ?? 1f, preset?.AfterburnerStart ?? 1f);
        return liveRangeConfirmed && RangeIsFinite(liveStart)
            ? Math.Min(presetStart, liveStart)
            : presetStart;
    }

    /// <summary>
    /// Requires every local nozzle to expose the pinned preset range. Any
    /// unreadable, unpinned, mixed-capability, or mismatched nozzle rejects
    /// confirmation and leaves vanilla behavior unchanged.
    /// </summary>
    public static bool TryAggregatePinnedRanges(
        AirframePreset? preset,
        IReadOnlyList<AfterburnerNozzleSample> nozzles,
        out float start,
        out float end)
    {
        start = 0f;
        end = 0f;
        if (preset?.AfterburnerStart is not float expectedStart ||
            preset.AfterburnerEnd is not float expectedEnd ||
            preset.AfterburnerNozzleCount is not int expectedNozzleCount ||
            nozzles.Count != expectedNozzleCount)
        {
            return false;
        }

        return TryAggregateRanges(nozzles, (expectedStart, expectedEnd), out start, out end);
    }

    public static float? InferDetentBoundary(float gaugeStart, IReadOnlyList<AfterburnerNozzleSample> nozzles) =>
        TryAggregateRanges(nozzles, null, out var start, out var end) &&
        start > ThrottleBoundaryHold.InwardOffset && end <= 1f
            ? Math.Min(gaugeStart, start)
            : null;

    private static bool TryAggregateRanges(
        IReadOnlyList<AfterburnerNozzleSample> nozzles,
        (float Start, float End)? expected,
        out float start,
        out float end)
    {
        start = 1f;
        end = 0f;
        foreach (var nozzle in nozzles)
        {
            if (!nozzle.CapabilityReadable || !nozzle.HasAfterburner || !nozzle.RangesReadable || nozzle.Ranges.Count == 0)
            {
                return false;
            }

            foreach (var range in nozzle.Ranges)
            {
                expected ??= (range.Start, range.End);
                if (!RangeIsFinite(range.Start) || !RangeIsFinite(range.End) ||
                    range.Start >= range.End ||
                    Math.Abs(range.Start - expected.Value.Start) > 0.0005f ||
                    Math.Abs(range.End - expected.Value.End) > 0.0005f)
                {
                    return false;
                }
                start = Math.Min(start, range.Start);
                end = Math.Max(end, range.End);
            }
        }

        return nozzles.Count > 0;
    }

    private static bool RangeIsFinite(float value) =>
        !float.IsNaN(value) && !float.IsInfinity(value);
}

/// <summary>
/// The allowlist and its fail-open gating policy.
/// </summary>
internal static class AirframePresetCatalog
{
    private static readonly AirframePreset[] Presets =
    {
        new("1509_palafighter1", "KR-33 Agni", false, AirbrakePath.Component, true, 0f, 1, 0.9f, 1f),
        new("AttackHelo1", "SAH-46 Chicane", true, AirbrakePath.None, false, null, null, null, null),
        new("Aryx_CargoPlane1", "MC-260 Chimera", false, AirbrakePath.Split, false, 0f, null, null, null),
        new("Aryx_F16M_KingViper", "F-16M King Viper", false, AirbrakePath.Component, true, 0f, 1, 0.9f, 1f),
        // Stop at the HUD military-power limit; engine validation still requires both nozzles at 0.95.
        new("Aryx_F22E_StrikeRaptor", "F-22E Strike Raptor", false, AirbrakePath.Component, true, 0f, 2, 0.95f, 1f, afterburnerDetentBoundary: 0.9f),
        new("Aryx_Interceptor1", "FS-41 Eclipse", false, AirbrakePath.Component, true, 0f, 2, 0.9f, 1f),
        new("Aryx_LightFighter1", "F-99 Shrike", false, AirbrakePath.Component, true, 0f, 2, 0.9f, 1f),
        new("Aryx_PropAttacker1", "OA-27 Cavalier", false, AirbrakePath.Split, false, 0f, null, null, null),
        new("baanish_centurion", "MRB-100 Centurion", false, AirbrakePath.Split, false, 0f, null, null, null),
        new("baanish_icarus", "F-204 Icarus II", false, AirbrakePath.Component, true, 0f, 1, 0.9f, 1f),
        new("CAS1", "A-19 Brawler", false, AirbrakePath.Split, false, 0f, null, null, null),
        new("COIN", "CI-22 Cricket", false, AirbrakePath.None, false, null, null, null, null),
        new("Darkreach", "SFB-81 Darkreach", false, AirbrakePath.Split, false, 0f, null, null, null),
        new("EW1", "EW-25 Medusa", false, AirbrakePath.None, false, null, null, null, null),
        new("FastBomber1", "Alkyon AB-4", false, AirbrakePath.Split, true, 0f, 4, 0.9f, 1f),
        new("Multirole1", "KR-67 Ifrit", false, AirbrakePath.Split, true, 0f, 2, 0.9f, 1f),
        new("P_Trisurface1", "FS-3 Ternion", false, AirbrakePath.Split, true, 0f, 2, 0.9f, 1f),
        new("PB22Trident", "PB-22 Trident", false, AirbrakePath.Split, true, 0f, 2, 0.9f, 1f),
        new("QuadVTOL1", "VL-49 Tarantula", true, AirbrakePath.None, false, null, null, null, null),
        new("Fighter1", "FS-12 Revoker", false, AirbrakePath.Component, true, 0f, 1, 0.9f, 1f),
        new("SmallFighter1", "FS-20 Vortex", false, AirbrakePath.Component, true, 0f, 1, 0.9f, 1f),
        new("trainer", "T/A-30 Compass", false, AirbrakePath.Component, false, 0f, null, null, null),
        new("UtilityHelo1", "UH-90 Ibis", true, AirbrakePath.None, false, null, null, null, null),
        new("VTOLTrainer1", "VT-7 Vagrant", false, AirbrakePath.Component, false, 0f, null, null, null),
    };

    private static readonly Dictionary<string, AirframePreset> PresetsById = CreateIndex();

    public static IReadOnlyList<AirframePreset> All => Presets;

    public static bool TryGet(string id, out AirframePreset preset)
    {
        if (string.IsNullOrEmpty(id))
        {
            preset = null!;
            return false;
        }

        return PresetsById.TryGetValue(id, out preset!);
    }

    /// <summary>Built-ins win; a matching custom profile is only a fallback for an otherwise unknown ID.</summary>
    public static bool TryGet(string id, CustomAirframeConfig custom, out AirframePreset preset)
    {
        if (TryGet(id, out preset))
        {
            return true;
        }

        return custom.Matches(id) && custom.TryCreatePreset(out preset);
    }

    public static bool AllowsNonCollectiveDetents(AirframePreset? preset, bool runtimeCollective) =>
        !runtimeCollective && preset is not { Collective: true };

    public static float? ResolveIdleBoundary(
        AirframePreset? preset, bool gaugeAirbrake, int ownedAirbrakes, int ownedSplitSurfaces) =>
        preset?.AirbrakePath switch
        {
            AirbrakePath.Component when ownedAirbrakes > 0 => preset.IdleAirbrakeBoundary ?? 0f,
            AirbrakePath.Split when ownedSplitSurfaces > 0 => preset.IdleAirbrakeBoundary ?? 0f,
            null when gaugeAirbrake && (ownedAirbrakes > 0 || ownedSplitSurfaces > 0) => 0f,
            _ => null,
        };

    private static Dictionary<string, AirframePreset> CreateIndex()
    {
        // The installed game emits some jsonKey values with different casing at runtime
        // (for example, the Trainer definition is reported as "trainer"). The key remains
        // explicit; only casing is normalized so new IDs remain outside the allowlist.
        var index = new Dictionary<string, AirframePreset>(StringComparer.OrdinalIgnoreCase);
        foreach (var preset in Presets)
        {
            index.Add(preset.Id, preset);
        }

        return index;
    }
}
