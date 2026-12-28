using System.Globalization;

namespace ZeroCoolVenue.Shared.UI.Features.PackageModeler;

public sealed record PackageModelDraftState(
    string? Name,
    DateOnly? EventDate,
    string? EventType,
    int GuestCount,
    decimal EventDurationHours,
    bool IncludesAlcoholService,
    Guid? SpaceId,
    Guid? PackageId,
    IReadOnlyDictionary<Guid, int> AddOnQuantities,
    string? Notes);

public static class PackageModelQueryCodec
{
    public static string BuildReturnPath(string basePath, PackageModelDraftState state, bool resumeSave = true)
    {
        ArgumentNullException.ThrowIfNull(state);

        var normalizedBase = string.IsNullOrWhiteSpace(basePath) ? "/package-builder" : basePath.Trim();
        var parts = new List<string>();

        if (!string.IsNullOrWhiteSpace(state.Name))
        {
            parts.Add($"name={Uri.EscapeDataString(state.Name.Trim())}");
        }

        if (state.EventDate.HasValue)
        {
            parts.Add($"date={state.EventDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
        }

        if (!string.IsNullOrWhiteSpace(state.EventType))
        {
            parts.Add($"type={Uri.EscapeDataString(state.EventType.Trim())}");
        }

        parts.Add($"guests={Math.Clamp(state.GuestCount, 1, 10000).ToString(CultureInfo.InvariantCulture)}");
        parts.Add($"hours={Math.Clamp(state.EventDurationHours, 0.5m, 24m).ToString("0.##", CultureInfo.InvariantCulture)}");

        if (state.IncludesAlcoholService)
        {
            parts.Add("alcohol=1");
        }

        if (state.SpaceId.HasValue && state.SpaceId.Value != Guid.Empty)
        {
            parts.Add($"space={state.SpaceId.Value:D}");
        }

        if (state.PackageId.HasValue && state.PackageId.Value != Guid.Empty)
        {
            parts.Add($"pkg={state.PackageId.Value:D}");
        }

        if (state.AddOnQuantities.Count > 0)
        {
            var encodedAddOns = state.AddOnQuantities
                .Where(kv => kv.Key != Guid.Empty && kv.Value > 0)
                .OrderBy(kv => kv.Key)
                .Select(kv => $"{kv.Key:N}:{Math.Clamp(kv.Value, 1, 100).ToString(CultureInfo.InvariantCulture)}")
                .ToArray();

            if (encodedAddOns.Length > 0)
            {
                parts.Add($"addons={Uri.EscapeDataString(string.Join(",", encodedAddOns))}");
            }
        }

        if (!string.IsNullOrWhiteSpace(state.Notes))
        {
            var trimmedNotes = state.Notes.Trim();
            if (trimmedNotes.Length > 300)
            {
                trimmedNotes = trimmedNotes[..300];
            }

            parts.Add($"notes={Uri.EscapeDataString(trimmedNotes)}");
        }

        if (resumeSave)
        {
            parts.Add("resume=1");
        }

        return parts.Count == 0
            ? normalizedBase
            : $"{normalizedBase}?{string.Join("&", parts)}";
    }

    public static Dictionary<Guid, int> ParseAddOns(string? rawAddOns)
    {
        var result = new Dictionary<Guid, int>();
        if (string.IsNullOrWhiteSpace(rawAddOns))
        {
            return result;
        }

        var segments = rawAddOns.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var segment in segments)
        {
            var pair = segment.Split(':', StringSplitOptions.TrimEntries);
            if (pair.Length != 2)
            {
                continue;
            }

            if (Guid.TryParse(pair[0], out var offeringId)
                && offeringId != Guid.Empty
                && int.TryParse(pair[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var quantity)
                && quantity is >= 1 and <= 100)
            {
                result[offeringId] = quantity;
            }
        }

        return result;
    }
}
