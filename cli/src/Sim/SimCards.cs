using System.Text;
using System.Text.Json.Nodes;

namespace KrosPlus.Cli.Simulator;

using KrosPlus.Sim;

// What the simulator knows of a card. The card's words are the game's own: they are read from the
// history file, which the mod fills from the game, and are absent without it.
public static class SimCards
{
    static Dictionary<int, string>? texts;

    static string? TextOf(string name)
    {
        if (texts == null)
        {
            texts = new Dictionary<int, string>();
            try { foreach (var r in new HistoryFile().Query("SELECT id, text FROM cards WHERE text <> ''").Rows) texts[Convert.ToInt32(r[0])] = (string)r[1]; }
            catch (Exception e) when (e is CliError or InvalidOperationException or IOException) { }
        }
        int id = Registry.IdOf(name);
        return texts.TryGetValue(id, out var t) ? t : null;
    }

    public static string Line(string name)
    {
        var d = Registry.Get(name);
        return $"{d.Name} [{d.Cost} AP] {(d.IsMinion ? $"{d.Attack}/{d.Life} mp{d.Mp}" : "spell")}" + (TextOf(name) is string t ? " - " + t : "") + (d.EffectIgnored ? " (effect not simulated)" : "");
    }

    static List<string> Notes(string name)
    {
        string plain = Registry.Plain(name);
        return Registry.Sets.SelectMany(s => s.Notes).Where(n => n.Contains(plain, StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => !n.StartsWith(plain, StringComparison.OrdinalIgnoreCase)).Take(4).ToList();
    }

    static IEnumerable<string> Combos(CardDef d) => (d.Hint.Combo ?? Array.Empty<string[]>()).Concat(d.Hint.Sequences ?? Array.Empty<string[]>()).Select(c => string.Join(" -> ", c));

    public static string Text(string name)
    {
        var d = Registry.Get(name);
        var b = new StringBuilder();
        b.AppendLine($"{d.Name} [{d.Cost} AP] {(d.IsMinion ? $"minion {d.Attack}/{d.Life} mp{d.Mp}" : "spell")}, {d.Rarity}, {(string.IsNullOrEmpty(d.God) ? "neutral" : d.God)}{(d.Token ? ", token" : "")}");
        if (d.Range > 1) b.AppendLine($"  range {d.Range}");
        if (d.Keywords.Count > 0) b.AppendLine("  keywords: " + string.Join(", ", d.Keywords.OrderBy(k => k, StringComparer.Ordinal)));
        if (d.Tags.Count > 0) b.AppendLine("  families: " + string.Join(", ", d.Tags.OrderBy(k => k, StringComparer.Ordinal)));
        if (TextOf(name) is string t) b.AppendLine("  text: " + t);
        if (d.EffectIgnored) b.AppendLine("  NOT SIMULATED: played as a plain card, without its effect");
        foreach (var n in Notes(name)) b.AppendLine("  simulator: " + n);
        foreach (var c in Combos(d)) b.AppendLine("  the bot's combo: " + c);
        return b.ToString().TrimEnd();
    }

    public static JsonObject ToJson(string name)
    {
        var d = Registry.Get(name);
        var o = new JsonObject { ["name"] = d.Name, ["id"] = Registry.IdOf(name), ["type"] = d.IsMinion ? "minion" : "spell", ["cost"] = d.Cost };
        if (d.IsMinion) { o["attack"] = d.Attack; o["life"] = d.Life; o["mp"] = d.Mp; o["range"] = d.Range; }
        o["rarity"] = d.Rarity; o["god"] = string.IsNullOrEmpty(d.God) ? null : d.God; o["token"] = d.Token;
        o["keywords"] = SimDecks.Strings(d.Keywords.OrderBy(k => k, StringComparer.Ordinal));
        o["families"] = SimDecks.Strings(d.Tags.OrderBy(k => k, StringComparer.Ordinal));
        o["text"] = TextOf(name);
        o["simulated"] = !d.EffectIgnored;
        o["notes"] = SimDecks.Strings(Notes(name));
        return o;
    }
}
