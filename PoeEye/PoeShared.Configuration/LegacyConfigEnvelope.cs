using System.Text.Json;

namespace PoeShared.Configuration;

public static class LegacyConfigEnvelope
{
    /// <summary>Reads the typed sections of a PoeShared config.cfg without resolving their CLR types.</summary>
    public static IEnumerable<KeyValuePair<string, JsonElement>> ReadSections(string path)
    {
        // The file provider used both UTF-8 and BOM-prefixed UTF-16.
        using var document = JsonDocument.Parse(File.ReadAllText(path),
            new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        return Enumerate(document.RootElement).Select(pair =>
            KeyValuePair.Create(pair.Key, pair.Value.Clone())).ToArray();
    }

    private static IEnumerable<KeyValuePair<string, JsonElement>> Enumerate(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Array)
            foreach (var child in node.EnumerateArray())
                foreach (var section in Enumerate(child)) yield return section;
        if (node.ValueKind != JsonValueKind.Object) yield break;
        if (node.TryGetProperty("TypeName", out var type) && type.ValueKind == JsonValueKind.String &&
            node.TryGetProperty("ConfigValue", out var data))
        {
            yield return KeyValuePair.Create(type.GetString()!, data);
            foreach (var section in Enumerate(data)) yield return section;
        }
        foreach (var key in new[] { "Items", "$values" })
            if (node.TryGetProperty(key, out var items))
                foreach (var section in Enumerate(items)) yield return section;
    }
}
