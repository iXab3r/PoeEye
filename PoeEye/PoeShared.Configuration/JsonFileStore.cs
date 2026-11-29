using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace PoeShared.Configuration;

public sealed class JsonFileStore<T>(string path, JsonTypeInfo<T> contract) where T : class
{
    public T? Read()
    {
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize(stream, contract);
    }

    public void Write(T value)
    {
        var target = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Create(temporary))
                JsonSerializer.Serialize(stream, value, contract);
            File.Move(temporary, target, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
