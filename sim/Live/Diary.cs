#nullable disable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

namespace KrosPlus.Sim.Live
{
    /// <summary>
    /// Plays as the bot does, and writes down what it held, compared and chose, and how long it thought. It is for the log
    /// after the match: it names the bot's hand.
    /// </summary>
    public sealed class Diary : IPlayer
    {
        const int COMPARED = 5;                                  // lines of play told per decision

        public readonly List<string> Lines = new List<string>();
        /// <summary>How long each turn took to think over, by the match's round.</summary>
        public readonly List<(int Round, long Ms)> Turns = new List<(int, long)>();
        readonly Bot bot;
        List<(string Plays, double Look, double Result, int Playouts)> compared;
        bool first;

        public Diary(Bot bot)
        {
            this.bot = bot;
            var planner = bot as Planner;
            if (planner != null) planner.OnPlan += (_, lines) => compared = lines;
            Lines.Add("policy " + bot.Policy + (planner == null ? "" : $" | {planner.Threads} threads of {Environment.ProcessorCount}, at most {Seconds(planner.TurnMs)} a turn"));
        }

        static string Seconds(long ms) => (ms / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) + " s";
        static string Percent(double x) => (100 * x).ToString("0", CultureInfo.InvariantCulture) + "%";
        static string Names(IEnumerable<Card> cards) => string.Join(", ", cards.Select(c => c.Name));

        public List<int> Mulligan(Game view, int p)
        {
            var hand = view.Players[p].Hand.ToList();
            var toss = bot.Mulligan(view, p);
            Lines.Add($"mulligan: {Names(hand)} | replaces {(toss.Count == 0 ? "nothing" : Names(toss.Select(i => hand[i])))}");
            return toss;
        }

        public void NewTurn() { bot.NewTurn(); first = true; }

        public Pick Decide(Game view, int p)
        {
            var me = view.Players[p];
            if (first)
            {
                first = false;
                Turns.Add((view.Round, 0));
                Lines.Add($"turn {view.Round}: {me.Ap} AP, reserve {me.Reserve}{(me.Seeds > 0 ? $", {me.Seeds} seeds" : "")} | hand {Names(me.Hand)}");
            }
            // Before the bot, which may do with the view what it likes.
            var playable = view.LegalActions(true).Where(a => a.Kind == ActionKind.Play).Select(a => view.CardOf(p, a)).GroupBy(c => c.Uid)
                .Select(c => $"{c.First().Name} ({view.CostOf(p, c.First())})").Distinct().ToList();
            string left = $"{me.Ap} AP and {me.Reserve} in reserve", hand = Names(me.Hand);
            string Told(Pick pick)
            {
                var a = pick.Action;
                return (pick.UseReserve ? "reserve + " : "") + view.CardOf(p, a).Name + (a.Cell.IsNone ? "" : " " + a.Cell) + (a.Target.IsNone ? "" : " on " + view.DescribeTarget(a.Target));
            }
            compared = null;
            var clock = Stopwatch.StartNew();
            var picked = bot.Decide(view, p);
            long ms = clock.ElapsedMilliseconds;
            Turns[Turns.Count - 1] = (view.Round, Turns[Turns.Count - 1].Ms + ms);

            if (compared != null)
                Lines.Add($"  thought {Seconds(ms)}{((bot as Planner)?.CutShort == true ? ", cut short" : "")}, {compared.Sum(l => l.Playouts)} playouts: "
                          + string.Join(" | ", compared.Take(COMPARED).Select(l => $"{Percent(l.Result)} {l.Plays}")));
            else if (ms >= 50) Lines.Add($"  thought {Seconds(ms)}");
            if (picked != null) Lines.Add("  plays " + Told(picked));
            else Lines.Add($"  ends with {left}{(playable.Count > 0 ? ", could still play " + string.Join(", ", playable) : "")} | turn {Seconds(Turns[Turns.Count - 1].Ms)}");
            return picked;
        }

        /// <summary>All of it, with a summary of the thinking.</summary>
        public string Text()
        {
            var ms = Turns.Select(t => t.Ms).OrderBy(t => t).ToList();
            var all = Lines.ToList();
            if (ms.Count > 0) all.Add($"thinking per turn: median {Seconds(ms[ms.Count / 2])}, longest {Seconds(ms.Last())} (turn {Turns.OrderByDescending(t => t.Ms).First().Round}), {ms.Count} turns");
            return string.Join("\n", all);
        }
    }
}
