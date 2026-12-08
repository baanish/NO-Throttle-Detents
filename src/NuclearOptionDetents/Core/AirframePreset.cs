using System;
using System.Collections.Generic;
using System.Linq;

namespace NuclearOptionDetents.Core;

/// <summary>Explicit compatibility data for one Nuclear Option airframe.</summary>
internal sealed record AirframePreset(
    string Id,
    string DisplayName,
    bool Collective,
    AirbrakePath AirbrakePath,
    int? AfterburnerNozzleCount = null,
    float? AfterburnerStart = null,
    float? AfterburnerEnd = null,
    float? AfterburnerDetentBoundary = null)
{
    public bool HasAirbrake => AirbrakePath != AirbrakePath.None;
    public bool HasAfterburner => AfterburnerNozzleCount.HasValue;
    public float? IdleAirbrakeBoundary => HasAirbrake ? 0f : null;
    public float? AfterburnerDetentBoundary { get; } = AfterburnerDetentBoundary ?? AfterburnerStart;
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
internal readonly record struct AfterburnerRangeSample(float Start, float End);

internal static class AfterburnerCompatibility
{
    public static float ResolveDetentBoundary(
        AirframePreset? preset,
        bool liveRangeConfirmed,
        float liveStart)
    {
        var presetStart = Math.Min(preset?.AfterburnerDetentBoundary ?? 1f, preset?.AfterburnerStart ?? 1f);
        return liveRangeConfirmed && float.IsFinite(liveStart)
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
        IReadOnlyList<IReadOnlyList<AfterburnerRangeSample>?> nozzles,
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

    public static float? InferDetentBoundary(float gaugeStart, IReadOnlyList<IReadOnlyList<AfterburnerRangeSample>?> nozzles) =>
        TryAggregateRanges(nozzles, null, out var start, out var end) &&
        start > DetentRuntime.InwardOffset && end <= 1f
            ? Math.Min(gaugeStart, start)
            : null;

    private static bool TryAggregateRanges(
        IReadOnlyList<IReadOnlyList<AfterburnerRangeSample>?> nozzles,
        (float Start, float End)? expected,
        out float start,
        out float end)
    {
        start = 1f;
        end = 0f;
        foreach (var nozzle in nozzles)
        {
            if (nozzle is null || nozzle.Count == 0)
            {
                return false;
            }

            foreach (var range in nozzle)
            {
                expected ??= (range.Start, range.End);
                if (!float.IsFinite(range.Start) || !float.IsFinite(range.End) ||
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
}

/// <summary>The allowlist and its fail-open gating policy.</summary>
internal static class AirframePresetCatalog
{
    private static readonly AirframePreset[] Presets =
    {
        new("1509_palafighter1", "KR-33 Agni", false, AirbrakePath.Component, 1, 0.9f, 1f),
        new("AttackHelo1", "SAH-46 Chicane", true, AirbrakePath.None),
        new("Aryx_CargoPlane1", "MC-260 Chimera", false, AirbrakePath.Split),
        new("Aryx_F16M_KingViper", "F-16M King Viper", false, AirbrakePath.Component, 1, 0.9f, 1f),
        // Stop at the HUD military-power limit; engine validation still requires both nozzles at 0.95.
        new("Aryx_F22E_StrikeRaptor", "F-22E Strike Raptor", false, AirbrakePath.Component, 2, 0.95f, 1f, AfterburnerDetentBoundary: 0.9f),
        new("Aryx_Interceptor1", "FS-41 Eclipse", false, AirbrakePath.Component, 2, 0.9f, 1f),
        new("Aryx_LightFighter1", "F-99 Shrike", false, AirbrakePath.Component, 2, 0.9f, 1f),
        new("Aryx_PropAttacker1", "OA-27 Cavalier", false, AirbrakePath.Split),
        new("baanish_centurion", "MRB-100 Centurion", false, AirbrakePath.Split),
        new("baanish_icarus", "F-204 Icarus II", false, AirbrakePath.Component, 1, 0.9f, 1f),
        new("CAS1", "A-19 Brawler", false, AirbrakePath.Split),
        new("COIN", "CI-22 Cricket", false, AirbrakePath.None),
        new("Darkreach", "SFB-81 Darkreach", false, AirbrakePath.Split),
        new("EW1", "EW-25 Medusa", false, AirbrakePath.None),
        new("FastBomber1", "Alkyon AB-4", false, AirbrakePath.Split, 4, 0.9f, 1f),
        new("Multirole1", "KR-67 Ifrit", false, AirbrakePath.Split, 2, 0.9f, 1f),
        new("P_Trisurface1", "FS-3 Ternion", false, AirbrakePath.Split, 2, 0.9f, 1f),
        new("PB22Trident", "PB-22 Trident", false, AirbrakePath.Split, 2, 0.9f, 1f),
        new("QuadVTOL1", "VL-49 Tarantula", true, AirbrakePath.None),
        new("Fighter1", "FS-12 Revoker", false, AirbrakePath.Component, 1, 0.9f, 1f),
        new("SmallFighter1", "FS-20 Vortex", false, AirbrakePath.Component, 1, 0.9f, 1f),
        new("trainer", "T/A-30 Compass", false, AirbrakePath.Component),
        new("UtilityHelo1", "UH-90 Ibis", true, AirbrakePath.None),
        new("VTOLTrainer1", "VT-7 Vagrant", false, AirbrakePath.Component),
    };

    // The game emits some jsonKey values with different casing at runtime (e.g. "trainer").
    private static readonly Dictionary<string, AirframePreset> PresetsById =
        Presets.ToDictionary(preset => preset.Id, StringComparer.OrdinalIgnoreCase);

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
    public static bool TryGet(string id, CustomAirframeConfig custom, out AirframePreset preset) =>
        TryGet(id, out preset) || (custom.Matches(id) && custom.TryCreatePreset(out preset));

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
}
