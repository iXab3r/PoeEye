using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PoeShared.Configuration;

/// <summary>Edits typed PoeShared configuration envelopes without resolving CLR types or rebuilding unrelated sections.</summary>
public sealed class LegacyConfigDocument
{
    private readonly JsonObject root;
    private readonly JsonArray items;

    private const string CombinedType = "PoeShared.Modularity.ConfigProviderFromFile+PoeEyeCombinedConfig";

    public LegacyConfigDocument() : this(Wrap(new JsonObject())) { }

    private static JsonObject Wrap(JsonObject combined) => new()
    {
        ["AssemblyName"] = "PoeShared", ["TypeName"] = CombinedType, ["Version"] = 1, ["ConfigValue"] = combined
    };

    private LegacyConfigDocument(JsonObject root)
    {
        this.root = root;
        root["AssemblyName"] ??= "PoeShared";
        root["Version"] ??= 1;
        var combined = root["TypeName"] is JsonValue && root["ConfigValue"] is JsonObject envelope ? envelope : root;
        items = combined["Items"] switch
        {
            JsonArray array => array,
            JsonObject wrapper when wrapper["$values"] is JsonArray values => values,
            _ => []
        };
        if (items.Parent == null) combined["Items"] = items;
        combined["Version"] ??= 1;
    }

    public static LegacyConfigDocument Read(string path)
    {
        var node = JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions
        {
            AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip
        });
        if (node is JsonArray array) return new(Wrap(new JsonObject { ["Items"] = array }));
        if (node is not JsonObject root) throw new JsonException("Expected a configuration envelope.");
        if (root["TypeName"] is JsonValue && root["ConfigValue"] is JsonObject section
            && section["Items"] == null)
            return new(Wrap(new JsonObject { ["Items"] = new JsonArray(root) }));
        return new(root["TypeName"]?.GetValue<string>() == CombinedType ? root : Wrap(root));
    }

    public JsonObject? GetSection(string type)
    {
        foreach (var item in items.OfType<JsonObject>())
        {
            if (item["TypeName"] is JsonValue name && name.TryGetValue<string>(out var value) && value == type)
                return (item["ConfigValue"] as JsonObject)?.DeepClone().AsObject();
        }
        return null;
    }

    public JsonObject GetOrAddSection(string assembly, string type, int version)
    {
        foreach (var item in items.OfType<JsonObject>())
        {
            if (item["TypeName"] is not JsonValue name || !name.TryGetValue<string>(out var value) || value != type) continue;
            if (item["ConfigValue"] is not JsonObject existing)
            {
                existing = new();
                item["ConfigValue"] = existing;
            }
            item["AssemblyName"] ??= assembly;
            item["Version"] = version;
            return existing;
        }
        var section = new JsonObject();
        items.Add((JsonNode)new JsonObject
        {
            ["AssemblyName"] = assembly, ["TypeName"] = type, ["Version"] = version, ["ConfigValue"] = section
        });
        return section;
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".new";
        try
        {
            File.WriteAllText(temporary, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), Encoding.Unicode);
            if (File.Exists(path)) File.Replace(temporary, path, Path.ChangeExtension(path, ".bak"));
            else File.Move(temporary, path);
        }
        finally { File.Delete(temporary); }
    }
}
