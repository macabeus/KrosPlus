using System.Text.Json;
using System.Text.Json.Nodes;

namespace KrosPlus.Cli.Simulator;

using KrosPlus.Sim;

// Decks by reference: a built-in key, a JSON file, or a deck of the player's own match history.
public static class SimDecks
{
    static readonly string[] Gods = { "", "Iop", "Cra", "Eniripsa", "Ecaflip", "Enutrof", "Sram", "Xelor", "Sacrieur", "Feca", "Sadida" };

    public static Deck Resolve(string reference)
    {
        if (Deck.Find(reference) is Deck known) { var d = new Deck(known.Key, known.God, known.Name, known.Cards); return With(d, known.Policy); }
        if (reference.StartsWith("match:")) return OfMatch(reference["match:".Length..]);
        if (reference.StartsWith("saved:")) return Saved(reference["saved:".Length..]);
        if (File.Exists(reference)) return Parse(File.ReadAllText(reference), reference);
        throw new CliError($"no deck \"{reference}\": give a built-in key (krosplus sim decks), a JSON file, match:<id>, match:latest or saved:<deck name>");
    }

    /// <summary>"all", or references separated by commas.</summary>
    public static List<Deck> ResolveMany(string references) =>
        (references == "all" ? Deck.BuiltIn.Select(d => d.Key) : references.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Select(Resolve).ToList();

    static Deck With(Deck deck, Policy policy)
    {
        foreach (var (knob, value) in Knobs(policy)) deck.Policy.Set(knob, value);
        return deck;
    }

    public static IEnumerable<(string Knob, string Value)> Knobs(Policy policy) =>
        policy.ToString().Split(' ').Select(kv => (kv[..kv.IndexOf('=')], kv[(kv.IndexOf('=') + 1)..]));

    /// <summary>"curse_policy=asap", one or several separated by commas or spaces.</summary>
    public static void Apply(Policy policy, IEnumerable<string> settings)
    {
        foreach (var s in settings.SelectMany(s => s.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)))
        {
            int eq = s.IndexOf('=');
            if (eq < 1) throw new CliError($"a policy setting looks like curse_policy=asap, not \"{s}\"");
            try { policy.Set(s[..eq], s[(eq + 1)..]); } catch (ArgumentException e) { throw new CliError(e.Message); }
        }
    }

    /// <summary>One copy of the card before "=" becomes the card after it, for each entry.</summary>
    public static Deck Swap(Deck deck, IReadOnlyList<string> swaps)
    {
        if (swaps.Count == 0) return deck;
        var cards = deck.Cards.ToList();
        foreach (var s in swaps)
        {
            var parts = s.Split('=');
            if (parts.Length != 2) throw new CliError($"a swap looks like \"Card out=Card in\", not \"{s}\"");
            string gone = parts[0].Trim(), into = CardName(parts[1].Trim());
            var named = cards.Where(c => string.Equals(Registry.Plain(c), gone, StringComparison.OrdinalIgnoreCase)).Distinct().ToList();   // no need to tell the stars of a card that is there
            gone = named.Count == 1 ? named[0] : CardName(gone);
            int i = cards.IndexOf(gone);
            if (i < 0) throw new CliError($"{gone} is not in {deck.Name}");
            cards[i] = into;
        }
        return With(new Deck(null, deck.God, (deck.Key ?? deck.Name) + " with " + string.Join(", ", swaps.Select(s => s.Replace("=", " -> "))), cards), deck.Policy);
    }

    /// <summary>The simulator's name of a card typed in any case; an error with the closest names otherwise.</summary>
    public static string CardName(string typed)
    {
        if (Registry.Known(typed)) return Registry.Get(typed).Name;
        var names = AllNames();
        var same = names.FirstOrDefault(n => string.Equals(n, typed, StringComparison.OrdinalIgnoreCase));
        if (same != null) return same;
        if (Registry.StarsOf(typed) is string which) throw new CliError(which);
        var close = names.Where(n => n.Contains(typed, StringComparison.OrdinalIgnoreCase)).Take(8).ToList();
        throw new CliError($"no card is called \"{typed}\"" + (close.Count > 0 ? ". Close: " + string.Join(", ", close) : ""));
    }

    public static List<string> AllNames() => Registry.TradingCards.Select(c => Registry.NameOf(c.Id)).Concat(Registry.Defined.Select(d => d.Name)).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();

    // {"name", "god", "cards": {"Name": count} or ["Name", ...] or [{"name" or "id", "count"}], "policy": {...}}; what `sim deck --json` prints.
    static Deck Parse(string text, string source)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            var o = doc.RootElement;
            var cards = new List<string>();
            var list = o.ValueKind == JsonValueKind.Array ? o : o.GetProperty("cards");
            if (list.ValueKind == JsonValueKind.Object)
                foreach (var c in list.EnumerateObject()) cards.AddRange(Enumerable.Repeat(CardName(c.Name), c.Value.GetInt32()));
            else foreach (var c in list.EnumerateArray()) cards.AddRange(Card(c));
            string? Text(string k) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            string? god = Text("god") ?? GodOf(cards);
            var deck = With(new Deck(null, god, Text("name") ?? Path.GetFileNameWithoutExtension(source), cards), Deck.PolicyFor(god));
            if (o.ValueKind == JsonValueKind.Object && o.TryGetProperty("policy", out var policy) && policy.ValueKind == JsonValueKind.Object)
                Apply(deck.Policy, policy.EnumerateObject().Select(p => p.Name + "=" + p.Value));
            return deck;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new CliError($"{source} is not a deck file ({e.Message}). Expected {{\"name\", \"god\", \"cards\": {{\"Card name\": copies}}, \"policy\": {{...}}}}");
        }
    }

    static IEnumerable<string> Card(JsonElement c)
    {
        if (c.ValueKind == JsonValueKind.String) return new[] { CardName(c.GetString()!) };
        int copies = c.TryGetProperty("count", out var n) ? n.GetInt32() : 1;
        string name = c.TryGetProperty("id", out var id) && Registry.NameOf(id.GetInt32()) is string known ? known : CardName(c.GetProperty("name").GetString()!);
        return Enumerable.Repeat(name, copies);
    }

    static string? GodOf(IEnumerable<string> cards) => cards.Where(Registry.Known).Select(n => Registry.Get(n).God).FirstOrDefault(g => !string.IsNullOrEmpty(g));

    static Deck OfMatch(string id)
    {
        var (_, rows) = new HistoryFile().Query(id is "latest" or "last"
            ? "SELECT id, my_god, deck_name, deck_cards FROM matches WHERE deck_cards IS NOT NULL ORDER BY started_at DESC, id DESC LIMIT 1"
            : long.TryParse(id, out long n) ? $"SELECT id, my_god, deck_name, deck_cards FROM matches WHERE id = {n}" : throw new CliError($"match:{id}: give a match id (krosplus history) or match:latest"));
        if (rows.Count == 0 || rows[0][3] is not string cards) throw new CliError($"match {id}: no such match, or its deck was not saved");
        using var doc = JsonDocument.Parse(cards);
        string? god = rows[0][1] as string;
        return With(new Deck(null, god, (rows[0][2] as string ?? "deck") + " (match " + rows[0][0] + ")", doc.RootElement.EnumerateArray().SelectMany(Card).ToList()), Deck.PolicyFor(god));
    }

    // The decks the game listed at the last login.
    static List<Deck> SavedDecks()
    {
        var (_, rows) = new HistoryFile().Query("SELECT json FROM account WHERE type = 'PlayerAccountLoadedEvent'");
        var all = new List<Deck>();
        if (rows.Count == 0 || JsonNode.Parse((string)rows[0][0]) is not JsonObject o || o["decks"] is not JsonArray decks) return all;
        foreach (var d in decks)
        {
            string god = Gods[(int)d!["godId"]!];
            var cards = new List<string>();
            for (int copies = 1; copies <= 3; copies++)
                foreach (var c in d["cardsWithQty" + copies] as JsonArray ?? new JsonArray())
                    cards.AddRange(Enumerable.Repeat(Registry.NameOf((int)c!) ?? "@" + (int)c!, copies));
            all.Add(With(new Deck(null, god, (string)d["name"]!, cards), Deck.PolicyFor(god)));
        }
        return all;
    }

    static Deck Saved(string name)
    {
        var decks = SavedDecks();
        return decks.FirstOrDefault(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase))
               ?? throw new CliError($"no saved deck \"{name}\". At the last login the game had: {string.Join(", ", decks.Select(d => $"{d.Name} ({d.God})"))}");
    }

    public static List<Deck> SavedOrNone() { try { return SavedDecks(); } catch (CliError) { return new List<Deck>(); } }

    public static JsonObject ToJson(Deck d)
    {
        var cards = new JsonObject();
        foreach (var g in d.Cards.GroupBy(n => n).OrderBy(g => Registry.Known(g.Key) ? Registry.Get(g.Key).Cost : 0).ThenBy(g => g.Key, StringComparer.Ordinal)) cards[g.Key] = g.Count();
        var policy = new JsonObject();
        foreach (var (k, v) in Knobs(d.Policy)) policy[k] = double.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, out double n) ? n : v;
        return new JsonObject { ["key"] = d.Key, ["name"] = d.Name, ["god"] = d.God, ["cards"] = cards, ["policy"] = policy };
    }

    /// <summary>A node belongs to one parent only; this one can go to another.</summary>
    public static JsonNode DeepCopy(this JsonNode node) => JsonNode.Parse(node.ToJsonString())!;

    public static JsonArray Strings(IEnumerable<string> all) => new(all.Select(s => (JsonNode)s!).ToArray());
}
