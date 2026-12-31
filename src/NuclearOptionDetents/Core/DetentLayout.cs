using System.Globalization;

namespace NuclearOptionDetents.Core;

/// <summary>Where one aircraft's detents are. An endpoint is null until live parts confirm it.</summary>
/// <param name="Custom">The profile's own detents, in ascending order.</param>
internal sealed record DetentLayout(
    double? Idle, double? Afterburner, IReadOnlyList<CustomDetent> Custom, double CustomHoldSeconds)
{
    public bool HasDetents => Idle.HasValue || Afterburner.HasValue || Custom.Count > 0;

    /// <summary>
    /// Places custom detents on the throttle gauge's percentage range, so the detent and the gauge agree. They park
    /// inside that range: parking outside it would open the airbrake or light the afterburner.
    /// </summary>
    public static CustomDetent[] PlaceOnGauge(IEnumerable<double> fractions, (double Start, double End) range)
    {
        const double offset = EndpointDetent.ParkOffset;
        double Park(double throttle) => Math.Clamp(throttle, range.Start + offset, range.End - offset);

        return fractions.Select(fraction =>
        {
            var position = range.Start + (range.End - range.Start) * fraction;
            var label = (fraction * 100).ToString("0.##", CultureInfo.InvariantCulture) + "%";
            return new CustomDetent(position, Park(position - offset), Park(position + offset), label);
        }).ToArray();
    }
}
