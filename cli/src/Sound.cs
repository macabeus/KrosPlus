using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace KrosPlus.Cli;

// The macOS sound bug: a game update (or a launcher repair) sometimes leaves Krosmaga.app without
// Contents/PlugIns/fmodstudio.bundle, the FMOD library all of the game's audio goes through. The
// game then starts with no sound at all, and its log has "could not load library ... fmodstudio".
//
// The plugin belongs to Ankama and Firelight (FMOD), so KrosPlus cannot ship it. Instead, each
// time krosplus runs and finds the plugin in place, it keeps a copy in its own folder; fix-sound
// puts that copy back. Without one, it looks for another Krosmaga copy on this Mac, or takes
// a copy given with --from.
public sealed class Sound
{
    public const string BundleName = "fmodstudio.bundle";
    static readonly string Binary = Path.Combine("Contents", "MacOS", "fmodstudio");

    readonly Game game;
    readonly string store;
    readonly string log;
    readonly Func<IEnumerable<string>> searchDisk;

    public Sound(Game game, string? store = null, string? log = null, Func<IEnumerable<string>>? searchDisk = null)
    {
        this.game = game;
        this.store = store ?? Path.Combine(Paths.Home, BundleName);
        this.log = log ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Logs", "Ankama", "Krosmaga", "Player.log");
        this.searchDisk = searchDisk ?? Spotlight;
    }

    public bool Applies => game.AppContents != null;
    public string? PluginPath => game.AppContents == null ? null : Path.Combine(game.AppContents, "PlugIns", BundleName);
    string RecordPath => store + ".json";

    public sealed record State(bool Applies, bool PluginPresent, bool CopyKept, string? CopyGameVersion, bool LastLaunchSilent)
    {
        public string Summary =>
            !Applies ? "not needed on this system"
            : !PluginPresent ? "MISSING: the game has no sound (run krosplus fix-sound)"
            : LastLaunchSilent ? "plugin in place; the last launch had no sound, so start the game again"
            : CopyKept ? "ok (a copy is kept for fix-sound)"
            : "ok";
    }

    public State Status()
    {
        if (!Applies) return new(false, true, false, null, false);
        var record = ReadRecord();
        return new(true, IsBundle(PluginPath!), IsBundle(store), (string?)record?["gameVersion"], LastLaunchSilent());
    }

    // Keeps a copy of the game's plugin, if it is in place and differs from the copy already kept.
    // Returns true when it saved one. Never throws: this runs as a side effect of other commands.
    public bool Keep()
    {
        try
        {
            if (!Applies || !IsBundle(PluginPath!)) return false;
            var hash = Hash(PluginPath!);
            if (IsBundle(store) && Hash(store) == hash) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(store)!);
            var temp = store + ".new";
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
            CopyDir(PluginPath!, temp);
            if (Directory.Exists(store)) Directory.Delete(store, true);
            Directory.Move(temp, store);
            File.WriteAllText(RecordPath, new JsonObject
            {
                ["gameVersion"] = game.Version(), ["sha256"] = hash, ["savedAt"] = DateTime.UtcNow.ToString("o"),
            }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return true;
        }
        catch { return false; }
    }

    // Puts the plugin back. Returns where it came from, or null when nothing was missing.
    public string? Fix(string? from)
    {
        if (!Applies) throw new CliError("The sound fix is for the macOS game only.");
        var target = PluginPath!;
        if (from == null && IsBundle(target)) return null;

        string source;
        if (from != null)
            source = FindIn(Path.GetFullPath(from))
                ?? throw new CliError($"No {BundleName} in {from}. Give the bundle itself, or a Krosmaga.app that has one.");
        else if (IsBundle(store)) source = store;
        else
            source = searchDisk().FirstOrDefault(p => IsBundle(p) && !SamePath(p, target))
                ?? throw new CliError(
                    $"The game is missing {BundleName}, and krosplus has no copy of it (it keeps one only once it has seen the plugin in place).\n" +
                    "Try, in order:\n" +
                    "  1. Ankama Launcher: Krosmaga's settings → Repair, then run krosplus fix-sound again.\n" +
                    $"  2. Copy it from another Mac or a backup of Krosmaga.app: krosplus fix-sound --from <Krosmaga.app or {BundleName}>");

        var temp = target + ".krosplus-new";
        if (Directory.Exists(temp)) Directory.Delete(temp, true);
        CopyDir(source, temp);
        if (Directory.Exists(target)) Directory.Delete(target, true);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        Directory.Move(temp, target);
        if (OperatingSystem.IsMacOS()) Run("xattr", "-dr", "com.apple.quarantine", target);
        if (!IsBundle(target)) throw new CliError("The copy did not take: " + target);
        Keep();
        return source;
    }

    // The game's log of its last launch shows the plugin failing to load.
    bool LastLaunchSilent()
    {
        try
        {
            if (!File.Exists(log)) return false;
            foreach (var line in File.ReadLines(log))
                if (line.Contains("fmodstudio", StringComparison.OrdinalIgnoreCase)
                    && (line.Contains("could not load", StringComparison.OrdinalIgnoreCase) || line.Contains("DllNotFoundException")))
                    return true;
        }
        catch { }
        return false;
    }

    // A bundle given directly, or found inside a Krosmaga.app or a folder holding one.
    static string? FindIn(string path)
    {
        if (IsBundle(path)) return path;
        foreach (var rel in new[] { Path.Combine("Contents", "PlugIns", BundleName), Path.Combine("Krosmaga.app", "Contents", "PlugIns", BundleName), BundleName })
            if (IsBundle(Path.Combine(path, rel))) return Path.Combine(path, rel);
        return null;
    }

    // Other Krosmaga copies on this Mac (an older install, a backup), via Spotlight. Only plugins
    // inside a Krosmaga.app: another game's FMOD may be a different version.
    static IEnumerable<string> Spotlight()
    {
        if (!OperatingSystem.IsMacOS()) return Array.Empty<string>();
        var output = Run("mdfind", $"kMDItemFSName == '{BundleName}'");
        return (output ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => p.Contains("/Krosmaga.app/Contents/PlugIns/"));
    }

    JsonNode? ReadRecord()
    {
        try { return File.Exists(RecordPath) ? JsonNode.Parse(File.ReadAllText(RecordPath)) : null; }
        catch { return null; }
    }

    static bool IsBundle(string dir) => File.Exists(Path.Combine(dir, Binary));

    static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('/'), Path.GetFullPath(b).TrimEnd('/'), StringComparison.Ordinal);

    static string Hash(string bundle) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(bundle, Binary))));

    // Copies a folder, keeping symbolic links as links and the files' permissions (File.Copy keeps
    // them on macOS), so the library stays executable and its signature valid.
    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var entry in new DirectoryInfo(from).EnumerateFileSystemInfos())
        {
            var dest = Path.Combine(to, entry.Name);
            if (entry.LinkTarget != null)
            {
                if (entry is DirectoryInfo) Directory.CreateSymbolicLink(dest, entry.LinkTarget);
                else File.CreateSymbolicLink(dest, entry.LinkTarget);
            }
            else if (entry is DirectoryInfo d) CopyDir(d.FullName, dest);
            else File.Copy(entry.FullName, dest, true);
        }
    }

    static string? Run(string file, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(15000);
            return output;
        }
        catch { return null; }
    }
}

// Where krosplus keeps its own files: KROSPLUS_HOME, else the user's application data folder.
public static class Paths
{
    public static string Home
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("KROSPLUS_HOME");
            if (!string.IsNullOrWhiteSpace(env)) return env;
            return OperatingSystem.IsMacOS()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "KrosPlus")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KrosPlus");
        }
    }
}
