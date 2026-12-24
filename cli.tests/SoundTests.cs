using KrosPlus.Cli;
using Xunit;

// A fake Krosmaga.app with a fake fmodstudio.bundle; krosplus's own folder and the game log are
// temporary too, and the disk search is replaced.
public sealed class SoundTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "krosplus-sound-" + Guid.NewGuid().ToString("N"));
    string App => Path.Combine(root, "Krosmaga", "Krosmaga.app");
    string Plugin => Path.Combine(App, "Contents", "PlugIns", "fmodstudio.bundle");
    string Store => Path.Combine(root, "home", "fmodstudio.bundle");
    string Log => Path.Combine(root, "Player.log");

    public void Dispose() { try { Directory.Delete(root, true); } catch { } }

    Game MakeGame(bool withPlugin = true)
    {
        var data = Path.Combine(App, "Contents", "Resources", "Data");
        Directory.CreateDirectory(Path.Combine(data, "Managed"));
        File.WriteAllText(Path.Combine(data, "Managed", "Main.dll"), "");
        File.WriteAllText(Path.Combine(data, "ScriptingAssemblies.json"), """{"names":[],"types":[]}""");
        File.WriteAllText(Path.Combine(data, "RuntimeInitializeOnLoads.json"), """{"root":[]}""");
        File.WriteAllText(Path.Combine(App, "Contents", "Info.plist"),
            "<plist><dict><key>CFBundleShortVersionString</key>\n\t<string>1.17.7</string></dict></plist>");
        if (withPlugin) MakeBundle(Plugin, "fmod v1");
        return Game.Locate(Path.Combine(root, "Krosmaga"));
    }

    static void MakeBundle(string dir, string content)
    {
        Directory.CreateDirectory(Path.Combine(dir, "Contents", "MacOS"));
        var lib = Path.Combine(dir, "Contents", "MacOS", "fmodstudio");
        File.WriteAllText(lib, content);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(lib, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.WriteAllText(Path.Combine(dir, "Contents", "Info.plist"), "plist");
    }

    Sound MakeSound(Game g, params string[] onDisk) => new(g, Store, Log, () => onDisk);

    static string Lib(string bundle) => File.ReadAllText(Path.Combine(bundle, "Contents", "MacOS", "fmodstudio"));

    [Fact]
    public void KeepsACopyAndPutsItBack()
    {
        var sound = MakeSound(MakeGame());
        Assert.True(sound.Keep());
        Assert.False(sound.Keep());   // same plugin: nothing new to keep
        Assert.Contains("1.17.7", File.ReadAllText(Store + ".json"));

        Directory.Delete(Plugin, true);   // the update removed it
        Assert.False(sound.Status().PluginPresent);
        Assert.Contains("MISSING", sound.Status().Summary);

        Assert.Equal(Store, sound.Fix(null));
        Assert.Equal("fmod v1", Lib(Plugin));
        if (!OperatingSystem.IsWindows())
            Assert.True(File.GetUnixFileMode(Path.Combine(Plugin, "Contents", "MacOS", "fmodstudio")).HasFlag(UnixFileMode.UserExecute));
        Assert.Null(sound.Fix(null));   // nothing missing now
    }

    [Fact]
    public void KeepsTheNewPluginAfterAnUpdateChangesIt()
    {
        var sound = MakeSound(MakeGame());
        sound.Keep();
        MakeBundle(Plugin, "fmod v2");
        Assert.True(sound.Keep());
        Assert.Equal("fmod v2", Lib(Store));
    }

    [Fact]
    public void FallsBackToAnotherKrosmagaCopyOnDisk()
    {
        var backup = Path.Combine(root, "backup", "Krosmaga.app", "Contents", "PlugIns", "fmodstudio.bundle");
        MakeBundle(backup, "from backup");
        var sound = MakeSound(MakeGame(withPlugin: false), Path.Combine(root, "nowhere"), backup);
        Assert.Equal(backup, sound.Fix(null));
        Assert.Equal("from backup", Lib(Plugin));
    }

    [Fact]
    public void TakesACopyFromAGivenApp()
    {
        var other = Path.Combine(root, "other", "Krosmaga.app");
        MakeBundle(Path.Combine(other, "Contents", "PlugIns", "fmodstudio.bundle"), "given");
        var sound = MakeSound(MakeGame());   // --from replaces even a present plugin
        sound.Fix(other);
        Assert.Equal("given", Lib(Plugin));
        Assert.Throws<CliError>(() => sound.Fix(Path.Combine(root, "missing")));
    }

    [Fact]
    public void ExplainsWhatToDoWithoutAnyCopy()
    {
        var e = Assert.Throws<CliError>(() => MakeSound(MakeGame(withPlugin: false)).Fix(null));
        Assert.Contains("Repair", e.Message);
        Assert.Contains("--from", e.Message);
    }

    [Fact]
    public void ReadsASilentLaunchFromTheGameLog()
    {
        var sound = MakeSound(MakeGame());
        File.WriteAllText(Log, "Mono path[0] = ...\nFallback handler could not load library /x/MonoEmbedRuntime/osx/libfmodstudio.dylib\n");
        Assert.True(sound.Status().LastLaunchSilent);
        File.WriteAllText(Log, "[AudioManager] Boot successful.\n");
        Assert.False(sound.Status().LastLaunchSilent);
    }

    [Fact]
    public void DoesNotApplyToTheWindowsLayout()
    {
        var data = Path.Combine(root, "Win", "Krosmaga_Data");
        Directory.CreateDirectory(Path.Combine(data, "Managed"));
        File.WriteAllText(Path.Combine(data, "Managed", "Main.dll"), "");
        File.WriteAllText(Path.Combine(data, "ScriptingAssemblies.json"), "{}");
        var sound = MakeSound(Game.Locate(Path.Combine(root, "Win")));
        Assert.False(sound.Applies);
        Assert.False(sound.Keep());
        Assert.Throws<CliError>(() => sound.Fix(null));
    }
}
