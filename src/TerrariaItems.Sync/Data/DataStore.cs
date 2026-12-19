using System.Collections;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using TerrariaItems.Sync.Model;

namespace TerrariaItems.Sync.Data;

/// <summary>Reads and writes the dataset JSON file.</summary>
public static class DataStore
{
    public static JsonSerializerOptions Options(bool indented) => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = null,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = indented,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { SkipEmptyCollectionsAndFalse } },
    };

    /// <summary>Omits empty lists/dictionaries and false booleans to keep the file small; they deserialize back to defaults.</summary>
    private static void SkipEmptyCollectionsAndFalse(JsonTypeInfo info)
    {
        if (info.Type == typeof(Dataset)) return;
        foreach (var prop in info.Properties)
        {
            if (typeof(ICollection).IsAssignableFrom(prop.PropertyType))
                prop.ShouldSerialize = (_, value) => value is ICollection { Count: > 0 };
            else if (prop.PropertyType == typeof(bool))
                prop.ShouldSerialize = (_, value) => value is true;
        }
    }

    public static async Task SaveAsync(Dataset dataset, string path, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        await using (var stream = File.Create(tmp))
            await JsonSerializer.SerializeAsync(stream, dataset, Options(indented: true), ct);
        File.Move(tmp, path, overwrite: true);
    }

    public static async Task<Dataset> LoadAsync(string path, CancellationToken ct = default)
    {
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<Dataset>(stream, Options(indented: false), ct)
               ?? throw new InvalidDataException($"{path} is empty");
    }
}
