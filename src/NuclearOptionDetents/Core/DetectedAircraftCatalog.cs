using System;
using System.Collections.Generic;
using System.Linq;

namespace NuclearOptionDetents.Core;

/// <summary>Persistent, deterministic list of aircraft IDs found in the installed catalog or during seat entry.</summary>
internal sealed class DetectedAircraftCatalog
{
    private readonly Dictionary<string, string> _displayNames =
        new(StringComparer.OrdinalIgnoreCase);

    public DetectedAircraftCatalog(string serialized)
    {
        foreach (var record in (serialized ?? string.Empty).Split(';'))
        {
            var separator = record.IndexOf('=');
            if (separator <= 0 || !HasValidPercentEncoding(record))
            {
                continue;
            }

            try
            {
                Register(
                    Uri.UnescapeDataString(record[..separator]),
                    Uri.UnescapeDataString(record[(separator + 1)..]));
            }
            catch (UriFormatException)
            {
                // Ignore malformed hand-edited records; a bad catalog must not stop the mod loading.
            }
        }
    }

    public int Count => _displayNames.Count;

    public IReadOnlyList<(string Id, string DisplayName)> All =>
        _displayNames
            .OrderBy(pair => pair.Value, StringComparer.OrdinalIgnoreCase)
            .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => (pair.Key, pair.Value))
            .ToArray();

    public bool Contains(string id) =>
        _displayNames.ContainsKey((id ?? string.Empty).Trim());

    public bool Register(string id, string displayName)
    {
        id = (id ?? string.Empty).Trim();
        if (id.Length == 0)
        {
            return false;
        }

        displayName = (displayName ?? string.Empty).Trim();
        if (displayName.Length == 0)
        {
            displayName = id;
        }

        if (_displayNames.TryGetValue(id, out var existing) &&
            string.Equals(existing, displayName, StringComparison.Ordinal))
        {
            return false;
        }

        _displayNames[id] = displayName;
        return true;
    }

    public string DisplayNameFor(string id) =>
        _displayNames.TryGetValue(id ?? string.Empty, out var displayName)
            ? displayName
            : id ?? string.Empty;

    public string Serialize() =>
        string.Join(
            ";",
            _displayNames
                .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Select(pair =>
                    $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));

    private static bool HasValidPercentEncoding(string value)
    {
        for (var index = value.IndexOf('%'); index >= 0; index = value.IndexOf('%', index + 3))
        {
            if (!Uri.IsHexEncoding(value, index))
            {
                return false;
            }
        }

        return true;
    }
}
