using System.Globalization;

namespace NuclearOptionDetents.Core;

/// <summary>The settings a player saved for one aircraft. The default value is a profile that is switched off.</summary>
internal readonly record struct AircraftProfile(
    bool Enabled,
    AirbrakePath AirbrakePath,
    bool HasAfterburner,
    int AfterburnerNozzleCount,
    float AfterburnerStart,
    float AfterburnerEnd,
    string DryDetentPercentages,
    int DryDetentHoldMilliseconds,
    bool DetectEndpoints)
{
    private const int MaximumDryDetents = 8;

    private bool NamesEndpoints => AirbrakePath != AirbrakePath.None || HasAfterburner;

    /// <summary>The systems the profile names for an aircraft without a preset. Null when it names none or they are invalid.</summary>
    public AirframeSystems? Systems =>
        !Enabled || !NamesEndpoints || HasAfterburner && AfterburnerStart >= AfterburnerEnd
            ? null
            : AirframeSystems.With(AirbrakePath, HasAfterburner
                ? new(AfterburnerStart, AfterburnerNozzleCount, new(AfterburnerStart, AfterburnerEnd))
                : null);

    /// <summary>Whether the throttle gauge may name the systems instead. An invalid profile leaves them to the game.</summary>
    public bool AllowsGaugeDetection => !Enabled || DetectEndpoints && !NamesEndpoints;

    /// <summary>
    /// The player's own detents, such as "67, 82.5", as ascending fractions of the throttle gauge's percentage range.
    /// One bad value turns them all off.
    /// </summary>
    public double[] ParseDryDetents()
    {
        var tokens = Enabled && DryDetentPercentages.Length > 0 ? DryDetentPercentages.Split(',') : [];
        if (tokens.Length > MaximumDryDetents)
        {
            return [];
        }

        var fractions = new List<double>();
        foreach (var token in tokens)
        {
            if (!double.TryParse(token.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var percent) ||
                percent is not (> 0 and < 100))
            {
                return [];
            }

            fractions.Add(percent / 100);
        }

        fractions.Sort();
        return fractions.Where((fraction, index) => index == 0 || fraction - fractions[index - 1] > 0.000001).ToArray();
    }
}
