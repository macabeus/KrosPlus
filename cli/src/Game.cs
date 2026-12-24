using System.Diagnostics;
using System.Text.Json.Nodes;

namespace KrosPlus.Cli;

// A Krosmaga install: the Unity data folder (holding Managed/ and the two JSON files we change).
public sealed class Game
{
    public string DataDir { get; }
    public string ManagedDir => Path.Combine(DataDir, "Managed");
    public string ScriptingAssemblies => Path.Combine(DataDir, "ScriptingAssemblies.json");
    public string RuntimeInitializeOnLoads => Path.Combine(DataDir, "RuntimeInitializeOnLoads.json");

    // The macOS app's Contents folder (Krosmaga.app/Contents), or null for the Windows layout.
    public string? AppContents
    {
        get
        {
            var resources = Path.GetDirectoryName(DataDir.TrimEnd('/', '\\'));
            var contents = resources == null ? null : Path.GetDirectoryName(resources);
            return Path.GetFileName(resources) == "Resources" && Path.GetFileName(contents) == "Contents" ? contents : null;
        }
    }

    // The game's version from the app's Info.plist (macOS), for the record kept with a plugin copy.
    public string? Version()
    {
        try
        {
            if (AppContents == null) return null;
            var plist = File.ReadAllText(Path.Combine(AppContents, "Info.plist"));
            var m = System.Text.RegularExpressions.Regex.Match(plist, @"<key>CFBundleShortVersionString</key>\s*<string>([^<]*)</string>");
            return m.Success ? m.Groups[1].Value : null;
        }
        catch { return null; }
    }

    Game(string dataDir) { DataDir = dataDir; }

    public static bool IsRunning() => Process.GetProcessesByName("Krosmaga").Length > 0;

    // Whether a Krosmaga process runs from this install (Krosmaga.app/Contents on macOS, the
    // folder holding Krosmaga_Data on Windows). A process whose path cannot be read counts as ours.
    public bool IsRunningHere()
    {
        var root = (AppContents ?? Path.GetDirectoryName(DataDir.TrimEnd('/', '\\')))!.TrimEnd('/', '\\');
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var p in Process.GetProcessesByName("Krosmaga"))
        {
            string? exe = null;
            try { exe = p.MainModule?.FileName; } catch { }
            if (exe == null) return true;
            if (exe.StartsWith(root + Path.DirectorySeparatorChar, cmp) || exe.StartsWith(root + "/", cmp)) return true;
        }
        return false;
    }

    // Finds the game: the given folder, else KROSPLUS_GAME_DIR, else where the Ankama launcher
    // installed it, else the usual install folders.
    public static Game Locate(string? given)
    {
        var tried = new List<string>();
        foreach (var dir in Candidates(given))
        {
            tried.Add(dir);
            var data = DataDirOf(dir);
            if (data != null) return new Game(data);
        }
        throw new CliError(
            "Krosmaga not found. Looked in:\n  " + string.Join("\n  ", tried.Distinct()) +
            "\nPass the game folder with --game-dir <folder>.");
    }

    static IEnumerable<string> Candidates(string? given)
    {
        if (!string.IsNullOrWhiteSpace(given)) { yield return Path.GetFullPath(given); yield break; }
        var env = Environment.GetEnvironmentVariable("KROSPLUS_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(env)) yield return env;
        var launcher = LauncherLocation();
        if (launcher != null) yield return launcher;
        if (OperatingSystem.IsMacOS())
        {
            yield return "/Applications/Ankama/Krosmaga";
            yield return Path.Combine(Home, "Applications/Ankama/Krosmaga");
        }
        else if (OperatingSystem.IsWindows())
        {
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ankama", "Games", "krosmaga");   // Ankama Launcher 2
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ankama", "Krosmaga");
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Ankama", "Krosmaga");
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Ankama", "Krosmaga");
        }
    }

    static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    // The Ankama launcher records each game's install folder. Launcher 2 (zaap2) keeps it in
    // games.json under gameReleases["krosmaga/main/<darwin|windows>"].installLocation; the older
    // launcher (zaap) in repositories/production/krosmaga/main/release.json as "location".
    static string? LauncherLocation()
    {
        var appData = OperatingSystem.IsMacOS()
            ? Path.Combine(Home, "Library", "Application Support")
            : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return LauncherLocation(appData, OperatingSystem.IsWindows() ? "windows" : "darwin");
    }

    public static string? LauncherLocation(string appData, string platform)
    {
        try
        {
            var games = Path.Combine(appData, "zaap2", "games.json");
            if (File.Exists(games)
                && JsonNode.Parse(File.ReadAllText(games))?["gameReleases"]?[$"krosmaga/main/{platform}"]?["installLocation"]?.GetValue<string>() is { } l2)
                return l2;
        }
        catch { }
        try
        {
            var release = Path.Combine(appData, "zaap", "repositories", "production", "krosmaga", "main", "release.json");
            if (File.Exists(release)) return JsonNode.Parse(File.ReadAllText(release))?["location"]?.GetValue<string>();
        }
        catch { }
        return null;
    }

    // Accepts the install folder, Krosmaga.app, the data folder or its Managed folder.
    public static string? DataDirOf(string dir)
    {
        if (!Directory.Exists(dir)) return null;
        var options = new List<string> { dir, Path.Combine(dir, "Contents", "Resources", "Data"),
            Path.Combine(dir, "Krosmaga.app", "Contents", "Resources", "Data") };
        if (Path.GetFileName(dir.TrimEnd('/', '\\')) == "Managed") options.Add(Path.GetDirectoryName(dir.TrimEnd('/', '\\'))!);
        try { options.AddRange(Directory.GetDirectories(dir, "*_Data")); } catch { }   // Windows: Krosmaga_Data
        foreach (var o in options)
            if (File.Exists(Path.Combine(o, "Managed", "Main.dll")) && File.Exists(Path.Combine(o, "ScriptingAssemblies.json")))
                return o;
        // A build compiled with IL2CPP has no Managed folder; the mod cannot load there.
        if (File.Exists(Path.Combine(dir, "GameAssembly.dll")))
            throw new CliError($"This Krosmaga build ({dir}) is compiled with IL2CPP: KrosPlus needs the Mono build and cannot be installed.");
        return null;
    }
}

public sealed class CliError : Exception { public CliError(string m) : base(m) { } }
