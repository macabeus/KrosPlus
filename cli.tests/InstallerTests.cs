using System.Text.Json.Nodes;
using KrosPlus.Cli;
using Xunit;

// Each test builds a fake Krosmaga data folder: the two Unity JSON files and Managed/Main.dll.
public sealed class InstallerTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "krosplus-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(root, true); } catch { } }

    const string Scripting = """{"names":["Assembly-CSharp.dll","Main.dll"],"types":[16,16]}""";
    const string Runtime = """{"root":[{"assemblyName":"Main","nameSpace":"","className":"Boot","methodName":"Init","loadTypes":0,"isUnityClass":false}]}""";

    string MakeData(string dataDir, string scripting = Scripting, string runtime = Runtime)
    {
        Directory.CreateDirectory(Path.Combine(dataDir, "Managed"));
        File.WriteAllText(Path.Combine(dataDir, "Managed", "Main.dll"), "");
        File.WriteAllText(Path.Combine(dataDir, "ScriptingAssemblies.json"), scripting);
        File.WriteAllText(Path.Combine(dataDir, "RuntimeInitializeOnLoads.json"), runtime);
        return dataDir;
    }

    string MacLayout() => MakeData(Path.Combine(root, "Krosmaga", "Krosmaga.app", "Contents", "Resources", "Data"));

    static JsonObject Json(string path) => (JsonObject)JsonNode.Parse(File.ReadAllText(path))!;

    [Fact]
    public void FindsTheMacAppFromTheInstallFolder()
    {
        var data = MacLayout();
        Assert.Equal(data, Game.Locate(Path.Combine(root, "Krosmaga")).DataDir);
        Assert.Equal(data, Game.Locate(Path.Combine(data, "Managed")).DataDir);
    }

    [Fact]
    public void FindsTheWindowsDataFolder()
    {
        var data = MakeData(Path.Combine(root, "Krosmaga", "Krosmaga_Data"));
        Assert.Equal(data, Game.Locate(Path.Combine(root, "Krosmaga")).DataDir);
    }

    [Fact]
    public void RefusesAnIl2CppBuild()
    {
        var dir = Path.Combine(root, "Il2Cpp");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "GameAssembly.dll"), "");
        var e = Assert.Throws<CliError>(() => Game.Locate(dir));
        Assert.Contains("IL2CPP", e.Message);
    }

    [Fact]
    public void InstallRegistersOnceAndUninstallRemovesOnlyOurEntries()
    {
        var data = MacLayout();
        var inst = new Installer(Game.Locate(data));
        inst.Install();
        inst.Install();   // twice: no duplicates

        var sa = Json(Path.Combine(data, "ScriptingAssemblies.json"));
        Assert.Single(sa["names"]!.AsArray(), n => (string?)n == "KrosPlus.dll");
        Assert.Equal(sa["names"]!.AsArray().Count, sa["types"]!.AsArray().Count);
        var ri = Json(Path.Combine(data, "RuntimeInitializeOnLoads.json"));
        Assert.Single(ri["root"]!.AsArray(), e => (string?)e!["assemblyName"] == "KrosPlus");
        Assert.True(inst.Status().Installed);
        Assert.True(inst.Status().DllCurrent);
        Assert.True(File.Exists(Path.Combine(data, "Managed", "KrosPlus.json")));
        Assert.True(File.Exists(Path.Combine(data, "ScriptingAssemblies.json.krosplus-backup")));

        inst.Uninstall();
        Assert.Equal(Scripting, File.ReadAllText(Path.Combine(data, "ScriptingAssemblies.json")));
        Assert.Equal(Runtime, File.ReadAllText(Path.Combine(data, "RuntimeInitializeOnLoads.json")));
        Assert.False(File.Exists(Path.Combine(data, "Managed", "KrosPlus.dll")));
        Assert.True(File.Exists(Path.Combine(data, "Managed", "KrosPlus.json")));   // choices kept
    }

    [Fact]
    public void ReportsAnInstallUndoneByAGameUpdate()
    {
        var data = MacLayout();
        var inst = new Installer(Game.Locate(data));
        inst.Install();
        File.WriteAllText(Path.Combine(data, "ScriptingAssemblies.json"), Scripting);   // the launcher rewrote it
        Assert.False(inst.Status().Installed);
        Assert.Contains("game update", inst.Status().Summary);
        inst.Install();
        Assert.True(inst.Status().Installed);
    }

    [Fact]
    public void ReadsTheInstallFolderFromEitherLauncher()
    {
        var appData = Path.Combine(root, "AppData");
        Directory.CreateDirectory(Path.Combine(appData, "zaap", "repositories", "production", "krosmaga", "main"));
        File.WriteAllText(Path.Combine(appData, "zaap", "repositories", "production", "krosmaga", "main", "release.json"),
            """{"location":"C:\\Games\\Old"}""");
        Assert.Equal("C:\\Games\\Old", Game.LauncherLocation(appData, "windows"));

        Directory.CreateDirectory(Path.Combine(appData, "zaap2"));
        File.WriteAllText(Path.Combine(appData, "zaap2", "games.json"),
            """{"gameReleases":{"krosmaga/main/windows":{"installLocation":"C:\\Games\\Krosmaga"},"krosmaga/main/darwin":{"installLocation":"/Applications/Ankama/Krosmaga"}}}""");
        Assert.Equal("C:\\Games\\Krosmaga", Game.LauncherLocation(appData, "windows"));
        Assert.Equal("/Applications/Ankama/Krosmaga", Game.LauncherLocation(appData, "darwin"));
    }

    [Fact]
    public void SettingsKeepChoicesAndIgnoreUnknownKeys()
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "KrosPlus.json");
        File.WriteAllText(path, """{"features":{"opponentInfo":false,"somethingNew":false}}""");
        var s = new SettingsFile(path);
        Assert.False(s["opponentInfo"]);
        Assert.True(s["cardTracker"]);   // missing means on
        s.Set("CARDTRACKER", false);     // keys are case-insensitive
        s.Save();
        var saved = new SettingsFile(path);
        Assert.False(saved["cardTracker"]);
        Assert.Throws<CliError>(() => s.Set("nope", true));
    }
}
