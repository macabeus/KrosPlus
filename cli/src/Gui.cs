using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace KrosPlus.Cli;

// `krosplus gui`: a small page on 127.0.0.1 with the same controls as the CLI. Only this
// computer can reach it, and each request must carry the token in the page's address.
public static class Gui
{
    public static JsonObject StatusJson(Installer inst)
    {
        var sound = new Sound(inst.Game);
        sound.Keep();
        var ss = sound.Status();
        var s = inst.Status();
        var settings = new SettingsFile(inst.SettingsPath);
        return new JsonObject
        {
            ["ok"] = true,
            ["dataDir"] = s.DataDir,
            ["installed"] = s.Installed,
            ["upToDate"] = s.DllCurrent,
            ["gameRunning"] = s.GameRunning,
            ["summary"] = s.Summary,
            ["sound"] = new JsonObject
            {
                ["applies"] = ss.Applies, ["pluginPresent"] = ss.PluginPresent, ["copyKept"] = ss.CopyKept,
                ["copyGameVersion"] = ss.CopyGameVersion, ["lastLaunchSilent"] = ss.LastLaunchSilent, ["summary"] = ss.Summary,
            },
            ["features"] = new JsonArray(Features.All.Select(f => (JsonNode)new JsonObject
                { ["key"] = f.Key, ["title"] = f.Title, ["help"] = f.Help, ["on"] = settings[f.Key] }).ToArray()),
        };
    }

    public static int Run(string? gameDir, int port, bool openBrowser)
    {
        var inst = new Installer(Game.Locate(gameDir));
        if (port == 0) port = FreePort();
        var token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
        var prefix = $"http://127.0.0.1:{port}/";
        using var listener = new HttpListener();
        listener.Prefixes.Add(prefix);
        listener.Start();
        var url = prefix + "?t=" + token;
        Console.WriteLine($"KrosPlus settings: {url}\nPress Ctrl+C (or Quit on the page) to stop.");
        if (openBrowser) Open(url);

        while (listener.IsListening)
        {
            var ctx = listener.GetContext();
            try
            {
                if (!Handle(ctx, inst, token)) break;
            }
            catch (CliError e) { Send(ctx, 400, new JsonObject { ["ok"] = false, ["error"] = e.Message }); }
            catch (Exception e) { Send(ctx, 500, new JsonObject { ["ok"] = false, ["error"] = e.Message }); }
        }
        return 0;
    }

    // Returns false to stop the server.
    static bool Handle(HttpListenerContext ctx, Installer inst, string token)
    {
        var req = ctx.Request;
        var path = req.Url!.AbsolutePath;
        if (req.HttpMethod == "GET" && path == "/")
        {
            using var s = typeof(Gui).Assembly.GetManifestResourceStream("gui.html")!;
            using var r = new StreamReader(s);
            var bytes = Encoding.UTF8.GetBytes(r.ReadToEnd());
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.OutputStream.Write(bytes);
            ctx.Response.Close();
            return true;
        }
        if (req.Headers["X-KrosPlus-Token"] != token) { Send(ctx, 403, new JsonObject { ["ok"] = false, ["error"] = "bad token" }); return true; }
        switch (req.HttpMethod + " " + path)
        {
            case "GET /api/status": break;
            case "POST /api/install": inst.Install(); break;
            case "POST /api/uninstall": inst.Uninstall(); break;
            case "POST /api/fix-sound": new Sound(inst.Game).Fix(null); break;
            case "POST /api/features":
                var body = JsonNode.Parse(new StreamReader(req.InputStream).ReadToEnd()) as JsonObject ?? new JsonObject();
                var settings = new SettingsFile(inst.SettingsPath);
                foreach (var (k, v) in body) settings.Set(k, v!.GetValue<bool>());
                settings.Save();
                break;
            case "POST /api/quit":
                Send(ctx, 200, new JsonObject { ["ok"] = true });
                return false;
            default:
                Send(ctx, 404, new JsonObject { ["ok"] = false, ["error"] = "not found" });
                return true;
        }
        Send(ctx, 200, StatusJson(inst));
        return true;
    }

    static void Send(HttpListenerContext ctx, int code, JsonNode body)
    {
        var bytes = Encoding.UTF8.GetBytes(body.ToJsonString());
        ctx.Response.StatusCode = code;
        ctx.Response.ContentType = "application/json";
        ctx.Response.OutputStream.Write(bytes);
        ctx.Response.Close();
    }

    static int FreePort()
    {
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    static void Open(string url)
    {
        try
        {
            if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            else if (OperatingSystem.IsMacOS()) Process.Start("open", url);
            else Process.Start("xdg-open", url);
        }
        catch { Console.WriteLine("Open this address in your browser: " + url); }
    }
}
