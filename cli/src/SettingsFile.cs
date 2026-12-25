using System.Text.Json;
using System.Text.Json.Nodes;

namespace KrosPlus.Cli;

// KrosPlus.json beside the mod: { "features": { "cardTracker": true, ... } }. The mod checks it
// every two seconds, so a change applies while the game runs. Missing keys mean "on".
public sealed class SettingsFile
{
    readonly string path;
    readonly Dictionary<string, bool> values = new(StringComparer.OrdinalIgnoreCase);

    public SettingsFile(string path)
    {
        this.path = path;
        foreach (var f in Features.All) values[f.Key] = true;
        if (!File.Exists(path)) return;
        try
        {
            if (JsonNode.Parse(File.ReadAllText(path))?["features"] is JsonObject o)
                foreach (var (k, v) in o)
                    if (Features.Find(k) is { } f && v is JsonValue jv && jv.TryGetValue<bool>(out var b)) values[f.Key] = b;
        }
        catch (JsonException) { /* unreadable: start from the defaults */ }
    }

    public bool this[string key] => values[key];

    public void Set(string key, bool on)
    {
        var f = Features.Find(key) ?? throw new CliError($"Unknown feature '{key}'. Features: {string.Join(", ", Features.All.Select(x => x.Key))}");
        values[f.Key] = on;
    }

    public void Save()
    {
        var features = new JsonObject();
        foreach (var f in Features.All) features[f.Key] = values[f.Key];
        File.WriteAllText(path, new JsonObject { ["features"] = features }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
    }
}
