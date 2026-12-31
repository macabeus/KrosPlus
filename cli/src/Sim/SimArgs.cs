namespace KrosPlus.Cli.Simulator;

// The words and options of one `krosplus sim` command.
public sealed class SimArgs
{
    static readonly HashSet<string> Flags = new() { "--json", "--decisions", "--all", "--end", "--no-check", "--force", "--verbose", "--missing", "--known-decks", "--save" };
    static readonly HashSet<string> Valued = new()
    {
        "--vs", "--games", "--seed", "--policy", "--vs-policy", "--swap", "--first", "--jobs", "--time-limit", "--logs", "--log-games",
        "--out", "--god", "--id", "--as", "--limit", "--card", "--pairs", "--pair", "--decks", "--test",
    };

    readonly List<string> words = new();
    readonly List<(string Name, string Value)> options = new();

    public SimArgs(IEnumerable<string> args)
    {
        var a = args.ToList();
        for (int i = 0; i < a.Count; i++)
        {
            if (Flags.Contains(a[i])) options.Add((a[i], ""));
            else if (Valued.Contains(a[i])) options.Add((a[i], i + 1 < a.Count ? a[++i] : throw new CliError(a[i] + " needs a value")));
            else if (a[i].StartsWith("--")) throw new CliError($"unknown option {a[i]}. Run: krosplus sim help");
            else words.Add(a[i]);
        }
    }

    public int Count => words.Count;
    public IEnumerable<string> From(int i) => words.Skip(i);
    public string? Word(int i) => i < words.Count ? words[i] : null;
    public string Need(int i, string what) => Word(i) ?? throw new CliError($"name {what}. Run: krosplus sim help");
    public bool Has(string option) => options.Any(o => o.Name == option);
    public string? Get(string option) => options.LastOrDefault(o => o.Name == option).Value;
    public List<string> All(string option) => options.Where(o => o.Name == option).Select(o => o.Value).ToList();

    public int Int(string option, int otherwise, int min = 0)
    {
        if (Get(option) is not string s) return otherwise;
        return int.TryParse(s, out int n) && n >= min ? n : throw new CliError($"{option} must be a whole number from {min} up, not \"{s}\"");
    }

    /// <summary>Refuses options that the command would silently ignore.</summary>
    public void Only(string command, params string[] allowed)
    {
        var bad = options.Select(o => o.Name).Where(n => n != "--json" && !allowed.Contains(n)).Distinct().ToList();
        if (bad.Count > 0) throw new CliError($"sim {command} does not take {string.Join(", ", bad)}" + (allowed.Length > 0 ? $" (it takes {string.Join(", ", allowed)})" : ""));
    }
}
