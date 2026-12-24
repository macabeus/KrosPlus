using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace KrosPlus.Cli;

// Installing means three changes in the game's data folder: KrosPlus.dll in Managed/, its name in
// ScriptingAssemblies.json, and its Bootstrap.Init in RuntimeInitializeOnLoads.json, which Unity
// calls at startup. A game update or a launcher repair rewrites the two JSON files, which undoes
// the install: `status` reports it and `install` fixes it. The first change keeps a copy of each
// JSON file (*.krosplus-backup). Uninstalling removes only our entries.
public sealed class Installer
{
    const string Dll = "KrosPlus.dll", Assembly = "KrosPlus";
    readonly Game game;

    public Installer(Game game) { this.game = game; }

    public Game Game => game;

    public string DllPath => Path.Combine(game.ManagedDir, Dll);
    public string SettingsPath => Path.Combine(game.ManagedDir, "KrosPlus.json");

    public static byte[] EmbeddedDll()
    {
        using var s = typeof(Installer).Assembly.GetManifestResourceStream(Dll)
            ?? throw new CliError("This krosplus build has no mod inside (mod/prebuilt/KrosPlus.dll was missing).");
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    public sealed record State(string DataDir, bool DllPresent, bool DllCurrent, bool InScriptingAssemblies,
        bool InRuntimeInitialize, bool GameRunning)
    {
        public bool Installed => DllPresent && InScriptingAssemblies && InRuntimeInitialize;
        public string Summary =>
            Installed && DllCurrent ? "installed"
            : Installed ? "installed, older version (run install to update)"
            : DllPresent ? "not active: a game update undid the install (run install again)"
            : "not installed";
    }

    public State Status() => new(
        game.DataDir,
        File.Exists(DllPath),
        File.Exists(DllPath) && Hash(File.ReadAllBytes(DllPath)) == Hash(EmbeddedDll()),
        Names().Contains(Dll),
        Entries().Any(e => (string?)e?["assemblyName"] == Assembly),
        game.IsRunningHere());

    public void Install()
    {
        RefuseWhileRunning();
        Backup(game.ScriptingAssemblies);
        Backup(game.RuntimeInitializeOnLoads);

        File.WriteAllBytes(DllPath, EmbeddedDll());

        var sa = Read(game.ScriptingAssemblies);
        var names = sa["names"]!.AsArray();
        var types = sa["types"]!.AsArray();
        if (!names.Any(n => (string?)n == Dll)) { names.Add((JsonNode?)JsonValue.Create(Dll)); types.Add((JsonNode?)JsonValue.Create(16)); }   // 16: a user assembly
        Write(game.ScriptingAssemblies, sa);

        var ri = Read(game.RuntimeInitializeOnLoads);
        var root = ri["root"]!.AsArray();
        if (!root.Any(e => (string?)e?["assemblyName"] == Assembly))
            root.Add((JsonNode)new JsonObject
            {
                ["assemblyName"] = Assembly, ["nameSpace"] = "KrosPlus", ["className"] = "Bootstrap",
                ["methodName"] = "Init", ["loadTypes"] = 0, ["isUnityClass"] = false,
            });
        Write(game.RuntimeInitializeOnLoads, ri);

        if (!File.Exists(SettingsPath)) new SettingsFile(SettingsPath).Save();

        var s = Status();
        if (!s.Installed || !s.DllCurrent) throw new CliError("The install did not take: " + s.Summary);
    }

    public void Uninstall()
    {
        RefuseWhileRunning();
        RemoveEntries(Dll, Assembly);
        File.Delete(DllPath);
        // KrosPlus.json stays, so a later install keeps the same choices.
    }

    void RemoveEntries(string dll, string assembly)
    {
        var sa = Read(game.ScriptingAssemblies);
        var names = sa["names"]!.AsArray();
        var types = sa["types"]!.AsArray();
        for (int i = names.Count - 1; i >= 0; i--)
            if ((string?)names[i] == dll) { names.RemoveAt(i); if (i < types.Count) types.RemoveAt(i); }
        Write(game.ScriptingAssemblies, sa);

        var ri = Read(game.RuntimeInitializeOnLoads);
        var root = ri["root"]!.AsArray();
        for (int i = root.Count - 1; i >= 0; i--)
            if ((string?)root[i]?["assemblyName"] == assembly) root.RemoveAt(i);
        Write(game.RuntimeInitializeOnLoads, ri);
    }

    void RefuseWhileRunning()
    {
        if (game.IsRunningHere()) throw new CliError("Quit Krosmaga first: the game reads these files only when it starts.");
    }

    List<string?> Names() => Read(game.ScriptingAssemblies)["names"]!.AsArray().Select(n => (string?)n).ToList();
    List<JsonNode?> Entries() => Read(game.RuntimeInitializeOnLoads)["root"]!.AsArray().ToList();

    static JsonObject Read(string path) =>
        JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new CliError("Unexpected content in " + path);

    // The game writes these files compactly; keep that.
    static void Write(string path, JsonObject o) => File.WriteAllText(path, o.ToJsonString(new JsonSerializerOptions { WriteIndented = false }));

    static void Backup(string path)
    {
        var copy = path + ".krosplus-backup";
        if (!File.Exists(copy)) File.Copy(path, copy);
    }

    static string Hash(byte[] b) => Convert.ToHexString(SHA256.HashData(b));
}
