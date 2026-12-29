using System.Text.Json;
using System.Text.Json.Nodes;
using KrosPlus.Cli;

// krosplus: installs the KrosPlus overlay into Krosmaga and turns its features on or off.
// Every command exits 0 on success and 1 on error; --json prints one JSON object (for scripts and
// coding agents).

const string Usage = """
krosplus — install the KrosPlus overlay for Krosmaga, and choose its features

Usage:
  krosplus install                 Install or update the overlay (quit the game first)
  krosplus uninstall               Remove it from the game (your feature choices are kept)
  krosplus status                  Is it installed, and which features are on
  krosplus list                    The features, with what each one does
  krosplus enable <feature>...     Turn features on  (all: every feature)
  krosplus disable <feature>...    Turn features off (all: every feature)
  krosplus fix-sound               macOS: bring back the game's sound when an update removed
                                   its audio plugin (see below)
  krosplus history                 Your last matches, from the match history file
  krosplus query "<sql>"           Run a read-only SQL query on the match history (for analysis)
  krosplus sim <command>           The simulator behind the game's OFFLINE matches: measure a deck,
                                   compare two, play the bot in the terminal (krosplus sim help)
  krosplus gui                     Open the same controls in your browser

Options:
  --game-dir <folder>   Krosmaga's install folder, if it is not found on its own
  --json                Print the result as JSON
  --port <n>            Port for gui (default: any free port)
  --no-browser          gui: print the address instead of opening it
  --from <path>         fix-sound: take the plugin from this Krosmaga.app or fmodstudio.bundle
  --limit <n>           history: how many matches (default 20)
  --version             Print the version

Feature changes apply while the game runs (within two seconds). In the game, the KROSPLUS item
in the game's menu (the gear) opens the same switches.

The sound fix: on macOS a game update sometimes leaves out fmodstudio.bundle, the plugin all the
game's audio goes through, and the game is silent from then on. Each time krosplus runs while the
plugin is in place, it keeps a copy (in ~/Library/Application Support/KrosPlus); fix-sound puts
it back.

Match history: with the history feature on, the game saves every match in a SQLite file,
~/Library/Application Support/KrosPlus/matches.db on macOS, %APPDATA%\KrosPlus\matches.db on
Windows. The Replays button in the game's main menu plays them again. Its tables are described in
docs/match-history.md; krosplus query runs SQL on it (sqlite3 works too).
""";

if (args.Length > 0 && args[0] == "sim") return KrosPlus.Cli.Simulator.SimCli.Run(args.Skip(1).ToList());

var rest = new List<string>();
string? gameDir = null, from = null; bool json = false, noBrowser = false; int port = 0, limit = 20;
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--game-dir": gameDir = Need(i++); break;
        case "--json": json = true; break;
        case "--port": port = int.Parse(Need(i++)); break;
        case "--no-browser": noBrowser = true; break;
        case "--from": from = Need(i++); break;
        case "--limit": limit = int.Parse(Need(i++)); break;
        case "--version": Console.WriteLine(typeof(Game).Assembly.GetName().Version?.ToString(3)); return 0;
        case "-h": case "--help": case "help": Console.Write(Usage); return 0;
        default: rest.Add(args[i]); break;
    }
    string Need(int at) => at + 1 < args.Length ? args[at + 1] : throw new CliError(args[at] + " needs a value");
}

try
{
    if (rest.Count == 0) { Console.Write(Usage); return 0; }
    var command = rest[0];
    var names = rest.Skip(1).ToList();
    switch (command)
    {
        case "list":
            if (json) Print(new JsonObject { ["features"] = new JsonArray(Features.All.Select(f => (JsonNode)new JsonObject { ["key"] = f.Key, ["title"] = f.Title, ["help"] = f.Help }).ToArray()) });
            else foreach (var f in Features.All) Console.WriteLine($"{f.Key,-14} {f.Title}\n{"",-14} {f.Help}\n");
            return 0;
        case "install":
        {
            var inst = new Installer(Game.Locate(gameDir));
            inst.Install();
            Report(inst, "Installed. Start Krosmaga: the overlay shows in matches; its settings are in the game's menu (the gear).");
            return 0;
        }
        case "uninstall":
        {
            var inst = new Installer(Game.Locate(gameDir));
            inst.Uninstall();
            Report(inst, "Removed.");
            return 0;
        }
        case "status":
            Report(new Installer(Game.Locate(gameDir)), null);
            return 0;
        case "fix-sound":
        {
            var game = Game.Locate(gameDir);
            var source = new Sound(game).Fix(from);
            Report(new Installer(game), source == null
                ? "The sound plugin is in place: nothing to fix. If the game is still silent, check the macOS output device and the game's volume settings."
                : $"Sound plugin restored from {source}." + (Game.IsRunning() ? " Restart Krosmaga to hear it." : ""));
            return 0;
        }
        case "enable":
        case "disable":
        {
            if (names.Count == 0) throw new CliError($"Name the features to {command}, or 'all'. See: krosplus list");
            var inst = new Installer(Game.Locate(gameDir));
            var settings = new SettingsFile(inst.SettingsPath);
            foreach (var n in names.SelectMany(n => n == "all" ? Features.All.Select(f => f.Key) : new[] { n }))
                settings.Set(n, command == "enable");
            settings.Save();
            Report(inst, null);
            return 0;
        }
        case "history":
        {
            var h = new HistoryFile();
            var (cols, rows) = h.Recent(limit);
            if (json) { var o = HistoryFile.ToJson(cols, rows); o["path"] = h.Path; Print(o); return 0; }
            Console.WriteLine($"Match history: {h.Path}" + (h.Exists ? (h.Count() is var n && n == 1 ? " (1 match)" : $" ({n} matches)") : " (no match saved yet)"));
            foreach (var r in rows) Console.WriteLine(HistoryFile.Line(cols, r));
            return 0;
        }
        case "query":
        {
            if (names.Count == 0) throw new CliError("Give the SQL to run, e.g. krosplus query \"SELECT result, COUNT(*) FROM matches GROUP BY result\"");
            var (cols, rows) = new HistoryFile().Query(string.Join(" ", names));
            if (json) Print(HistoryFile.ToJson(cols, rows));
            else
            {
                Console.WriteLine(string.Join("\t", cols));
                foreach (var r in rows) Console.WriteLine(string.Join("\t", r.Select(HistoryFile.Cell)));
            }
            return 0;
        }
        case "gui":
            return Gui.Run(gameDir, port, !noBrowser);
        default:
            throw new CliError($"Unknown command '{command}'. Run krosplus --help.");
    }
}
catch (CliError e)
{
    if (json) Print(new JsonObject { ["ok"] = false, ["error"] = e.Message });
    else Console.Error.WriteLine("krosplus: " + e.Message);
    return 1;
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException)
{
    var msg = e.Message + " (is the game folder writable, and the game closed?)";
    if (json) Print(new JsonObject { ["ok"] = false, ["error"] = msg });
    else Console.Error.WriteLine("krosplus: " + msg);
    return 1;
}

void Report(Installer inst, string? done)
{
    var sound = new Sound(inst.Game);
    sound.Keep();
    var s = inst.Status();
    var settings = new SettingsFile(inst.SettingsPath);
    if (json) { var o = Gui.StatusJson(inst); if (done != null) o["message"] = done; Print(o); return; }
    if (done != null) Console.WriteLine(done);
    Console.WriteLine($"Game data: {s.DataDir}");
    Console.WriteLine($"KrosPlus:  {s.Summary}{(s.GameRunning ? " (game running)" : "")}");
    var ss = sound.Status();
    if (ss.Applies) Console.WriteLine($"Sound:     {ss.Summary}");
    foreach (var f in Features.All) Console.WriteLine($"  [{(settings[f.Key] ? "x" : " ")}] {f.Key,-14} {f.Title}");
}

static void Print(JsonNode node) => Console.WriteLine(node.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
