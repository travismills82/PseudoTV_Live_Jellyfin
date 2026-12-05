using System.Text.Json;

namespace Jellyfin.Plugin.PseudoTV.Library;

internal static class AffiliationJson
{
    internal static JsonElement Field(this JsonElement value, string name)
        => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) ? property : default;

    internal static string? Text(this JsonElement value, string name)
        => value.Field(name) is { ValueKind: JsonValueKind.String } property ? property.GetString() : null;

    internal static IEnumerable<JsonElement> Rows(this JsonElement value, string name)
        => value.Field(name) is { ValueKind: JsonValueKind.Array } property ? property.EnumerateArray() : [];

    internal static int Number(this JsonElement value, string name)
        => value.Field(name) is { ValueKind: JsonValueKind.Number } property && property.TryGetInt32(out var number) ? number : 0;
}
