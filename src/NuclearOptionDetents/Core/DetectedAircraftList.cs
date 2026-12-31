using System.Text.RegularExpressions;

namespace NuclearOptionDetents.Core;

/// <summary>The aircraft the mod has seen, saved in the config file as "id=name;id=name" with both escaped.</summary>
internal static class DetectedAircraftList
{
    /// <summary>Reads the saved list. A record broken by a hand edit is skipped.</summary>
    public static IEnumerable<(string Id, string Name)> Parse(string saved) =>
        from record in saved.Split(';')
        let separator = record.IndexOf('=')
        where separator > 0 && !Regex.IsMatch(record, "%(?![0-9A-Fa-f]{2})")
        let id = Uri.UnescapeDataString(record[..separator]).Trim()
        let name = Uri.UnescapeDataString(record[(separator + 1)..]).Trim()
        where id.Length > 0
        select (id, name.Length > 0 ? name : id);

    public static string Serialize(IEnumerable<(string Id, string Name)> aircraft) => string.Join(";", aircraft
        .OrderBy(entry => entry.Id, StringComparer.OrdinalIgnoreCase)
        .Select(entry => $"{Uri.EscapeDataString(entry.Id)}={Uri.EscapeDataString(entry.Name)}"));
}
