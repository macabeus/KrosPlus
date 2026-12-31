namespace KrosPlus.Cli.Simulator;

using KrosPlus.Sim;
using KrosPlus.Sim.Live;
using KrosPlus.Sim.Review;

// `krosplus sim check`: every play and every end of turn of the recorded matches, done again by the simulator from the
// recorded position, and what comes out differently. After each step the simulated match is put back on the recorded
// one, but keeps what the events do not tell (counters, temporary bonuses, changed costs), so that one difference does
// not cause the next.
public sealed partial class SimCheck : Recording
{
    public sealed record Difference(long Match, int Seq, int Turn, string What, string Card, List<string> Lines);
    public readonly List<Difference> Differences = new();
    public readonly List<string> Played = new();            // every step checked, by card
    readonly long id;
    SimCheck(long id, int me) : base(me) { this.id = id; }

    public static SimCheck Match(long id, int me)
    {
        var c = new SimCheck(id, me);
        c.Follow(new HistoryFile().Messages(id));
        return c;
    }

    protected override void Before() => objects = RecordedObjects();
    protected override void Taken(List<Step> part) => TakeCosts(part);
    protected override void Exact(Game before, List<Step> part, string card, Action<Game> act, ulong seed) => CheckMessages(before, part, card, act, objects, seed);
    protected override void Checked(List<Step> part, string card, List<string> bad)
    {
        Played.Add(card);
        if (bad.Count > 0) Differences.Add(new Difference(id, part[0].Seq, part[0].Turn, card == "end of turn" ? "end" : "play", card, bad));
    }

    // ---- the command -------------------------------------------------------------------------------

    public static void Run(SimArgs a)
    {
        var ids = a.From(1).ToList();
        var bad = ids.FirstOrDefault(i => !long.TryParse(i, out _));
        if (bad != null) throw new CliError($"\"{bad}\" is not a match id (krosplus history)");
        var rows = new HistoryFile().Query("SELECT id, my_index FROM matches WHERE replayable = 1 AND rejoined = 0 AND watched = 0 AND game_type <> 'Offline'" + (ids.Count > 0 ? $" AND id IN ({string.Join(",", ids)})" : "") + " ORDER BY id").Rows;
        string? only = a.Get("--card") is string typed ? typed == "end of turn" ? typed : SimDecks.CardName(typed) : null;
        var broken = new System.Collections.Concurrent.ConcurrentBag<string>();
        var done = SimBatch.Many(rows.Count, new BatchSettings { Jobs = a.Int("--jobs", BatchSettings.DefaultJobs, 1) }, i =>
        {
            long id = Convert.ToInt64(rows[i][0]);
            try { return Match(id, Convert.ToInt32(rows[i][1])); }
            catch (Exception e) { broken.Add($"match {id}: {e.GetType().Name} {e.Message} {e.StackTrace?.Split('\n')[0]}"); return null!; }
        });
        int steps = done.Sum(d => d.Played.Count);
        var all = done.SelectMany(d => d.Differences).Where(d => only == null || Registry.Plain(d.Card) == Registry.Plain(only)).ToList();
        var times = done.SelectMany(d => d.Played).GroupBy(n => n).ToDictionary(g => g.Key, g => g.Count());
        Console.WriteLine($"{done.Count} matches, {steps} plays and ends of turn: {steps - done.Sum(d => d.Differences.Count)} come out as recorded ({100.0 * (steps - done.Sum(d => d.Differences.Count)) / Math.Max(1, steps):0.0}%)");
        var told = done.SelectMany(d => d.Messages).Where(d => only == null || Registry.Plain(d.Card) == Registry.Plain(only)).ToList();
        int compared = done.Sum(d => d.MessageSteps), other = done.Sum(d => d.Messages.Select(m => m.Seq).Distinct().Count());
        Console.WriteLine($"{compared} of them told to the game: {compared - other} with the messages of the server ({100.0 * (compared - other) / Math.Max(1, compared):0.0}%)");
        Console.WriteLine($"{done.Sum(d => d.CostsCompared)} costs in the player's hand compared: {told.Count(t => t.Kind == "cost shown")} times one went wrong");
        foreach (var b in broken) Console.WriteLine("  not checked: " + b);
        int limit = a.Int("--limit", a.Has("--verbose") ? 3 : 1, 1);
        foreach (var g in all.GroupBy(d => d.Card).OrderByDescending(g => g.Count()))
        {
            Console.WriteLine($"{g.Key}: {g.Count()} of {times[g.Key]}{(g.Key != "end of turn" && Registry.Known(g.Key) && Registry.Get(g.Key).EffectIgnored ? " (its effect is not simulated)" : "")}");
            foreach (var d in g.Take(limit))
            {
                Console.WriteLine($"    match {d.Match} message {d.Seq} turn {d.Turn}");
                foreach (var l in d.Lines.Take(a.Has("--verbose") ? 30 : 3)) Console.WriteLine("      " + l);
            }
        }
        foreach (var g in told.GroupBy(d => d.Kind).OrderByDescending(g => g.Count()))
        {
            Console.WriteLine($"{g.Key}: {g.Count()} times ({string.Join(", ", g.GroupBy(d => d.Card).OrderByDescending(c => c.Count()).Take(4).Select(c => c.Key + " " + c.Count()))})");
            foreach (var d in g.Take(limit))
            {
                Console.WriteLine($"    match {d.Match} message {d.Seq} turn {d.Turn}: {d.Card}");
                foreach (var l in a.Has("--verbose") && d.Whole.Count > 0 ? d.Whole : d.Lines) Console.WriteLine("      " + l);
            }
        }
    }
}
