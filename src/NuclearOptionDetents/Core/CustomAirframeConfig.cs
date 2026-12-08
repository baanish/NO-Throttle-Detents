using System;
using System.Globalization;

namespace NuclearOptionDetents.Core;

/// <summary>An opt-in user profile for one exact aircraft ID. Invalid fields fail open to vanilla behavior.</summary>
internal sealed record CustomAirframeConfig
{
    private const int MaximumDryDetents = 8;

    public static CustomAirframeConfig Disabled { get; } = new(
        false,
        string.Empty,
        AirbrakePath.None,
        false,
        1,
        0.9f,
        1f,
        string.Empty,
        200);

    public CustomAirframeConfig(
        bool enabled,
        string aircraftId,
        AirbrakePath airbrakePath,
        bool hasAfterburner,
        int afterburnerNozzleCount,
        float afterburnerStart,
        float afterburnerEnd,
        string dryDetentPercentages,
        int dryDetentHoldMilliseconds,
        bool detectEndpoints = true)
    {
        Enabled = enabled;
        AircraftId = (aircraftId ?? string.Empty).Trim();
        AirbrakePath = airbrakePath;
        HasAfterburner = hasAfterburner;
        AfterburnerNozzleCount = afterburnerNozzleCount;
        AfterburnerStart = afterburnerStart;
        AfterburnerEnd = afterburnerEnd;
        DryDetentPercentages = (dryDetentPercentages ?? string.Empty).Trim();
        DryDetentHoldMilliseconds = dryDetentHoldMilliseconds;
        DetectEndpoints = detectEndpoints;
    }

    public bool Enabled { get; }
    public string AircraftId { get; }
    public AirbrakePath AirbrakePath { get; }
    public bool HasAfterburner { get; }
    public int AfterburnerNozzleCount { get; }
    public float AfterburnerStart { get; }
    public float AfterburnerEnd { get; }
    public string DryDetentPercentages { get; }
    public int DryDetentHoldMilliseconds { get; }
    public bool DetectEndpoints { get; }

    private bool HasEnabledProfile => Enabled && AircraftId.Length > 0;
    private bool DefinesEndpoints => AirbrakePath != AirbrakePath.None || HasAfterburner;

    public bool Matches(string aircraftId) =>
        HasEnabledProfile && string.Equals(AircraftId, aircraftId, StringComparison.OrdinalIgnoreCase);

    public bool AllowsGaugeDetection(string aircraftId) =>
        !Matches(aircraftId) || (DetectEndpoints && !DefinesEndpoints);

    public bool TryCreatePreset(out AirframePreset preset)
    {
        preset = null!;
        if (!HasEnabledProfile || !DefinesEndpoints ||
            AirbrakePath < AirbrakePath.None || AirbrakePath > AirbrakePath.Split)
        {
            return false;
        }

        if (HasAfterburner && (AfterburnerNozzleCount <= 0 ||
            !(AfterburnerStart >= 0f && AfterburnerStart < AfterburnerEnd && AfterburnerEnd <= 1f)))
        {
            return false;
        }

        preset = new AirframePreset(
            AircraftId,
            AircraftId,
            collective: false,
            AirbrakePath,
            HasAfterburner,
            AirbrakePath == AirbrakePath.None ? null : 0f,
            HasAfterburner ? AfterburnerNozzleCount : null,
            HasAfterburner ? AfterburnerStart : null,
            HasAfterburner ? AfterburnerEnd : null);
        return true;
    }

    /// <summary>Parses a compact comma-separated list such as "67,82.5" into sorted cockpit-display fractions.</summary>
    public bool TryGetDryDetentFractions(out double[] fractions)
    {
        fractions = Array.Empty<double>();
        if (!HasEnabledProfile)
        {
            return false;
        }

        if (DryDetentPercentages.Length == 0)
        {
            return true;
        }

        var tokens = DryDetentPercentages.Split(',');
        if (tokens.Length > MaximumDryDetents)
        {
            return false;
        }

        var parsed = new double[tokens.Length];
        for (var index = 0; index < tokens.Length; index++)
        {
            if (!double.TryParse(tokens[index].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var percent) ||
                percent is not (> 0 and < 100))
            {
                return false;
            }

            parsed[index] = percent / 100.0;
        }

        Array.Sort(parsed);
        var count = 0;
        var previous = double.NegativeInfinity;
        foreach (var fraction in parsed)
        {
            if (fraction - previous > 0.000001)
            {
                parsed[count++] = fraction;
            }
            previous = fraction;
        }

        Array.Resize(ref parsed, count);
        fractions = parsed;
        return true;
    }
}
