#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace KrosPlus.Sim.Review
{
    /// <summary>
    /// Why is one play better than another? Counted, not guessed: both are played on in the same
    /// imagined worlds, and what differs clearly between them soon after is told, with its size.
    /// </summary>
    sealed class Facts
    {
        // After the enemy's next turn, but for the first two and the last.
        enum Fact { WinSoon, LoseSoon, EnemyDofus, OwnDofus, OwnMinions, OwnAttack, EnemyMinions, EnemyAttack, Cards, Count }

        readonly int p;
        /// <summary>One of these matches: what was counted in it.</summary>
        public sealed class Seen
        {
            readonly int p;
            internal readonly double[] Of = new double[(int)Fact.Count];
            internal int Turns;
            internal Seen(int p) { this.p = p; }

            /// <summary>Before each turn after the play: 0 the enemy's, 1 the own one, 2 the enemy's again...</summary>
            public void Turn(int turns, Game g)
            {
                Turns = turns;
                if (turns == 1)
                {
                    Of[(int)Fact.OwnDofus] = Hurt(g, p);
                    foreach (var m in g.Minions)
                    {
                        Of[(int)(m.Owner == p ? Fact.OwnMinions : Fact.EnemyMinions)]++;
                        Of[(int)(m.Owner == p ? Fact.OwnAttack : Fact.EnemyAttack)] += Math.Max(0, g.AttackOf(m));
                    }
                    Of[(int)Fact.Cards] = g.Players[p].Hand.Count;
                }
                if (turns == 2) Of[(int)Fact.EnemyDofus] = Hurt(g, 1 - p);
            }

            /// <summary>The result: 1 and 0 when it was decided within these turns, else a chance.</summary>
            public void End(double result) { if (result == 1 || result == 0) Of[(int)(result == 1 ? Fact.WinSoon : Fact.LoseSoon)] = 1; }
        }
        readonly List<Seen> good = new List<Seen>(), bad = new List<Seen>();
        public Facts(int p) { this.p = p; }

        /// <summary>For the next match, after the better or the worse play.</summary>
        public Seen Start(bool better) { var world = new Seen(p); (better ? good : bad).Add(world); return world; }

        static double Hurt(Game g, int who) => g.Dofus[who].Sum(d => Game.DOFUS_LIFE - Math.Max(0, d.Life));

        static string N(double x) => Math.Abs(x).ToString(Math.Abs(x) >= 9.95 ? "0" : "0.0", CultureInfo.InvariantCulture);
        static string Pct(double x) => Math.Round(100 * x).ToString(CultureInfo.InvariantCulture) + "%";

        /// <summary>One or two sentences, or that nothing stands out.</summary>
        public string Why(string subject, string otherOne)
        {
            var clear = new List<(double Weight, string Text)>();
            for (int i = 0; i < (int)Fact.Count; i++)
            {
                // The board counts only where both matches got that far.
                int far = (Fact)i == Fact.WinSoon || (Fact)i == Fact.LoseSoon ? 0 : (Fact)i == Fact.EnemyDofus ? 2 : 1;
                var pairs = good.Zip(bad, (a, b) => (A: a, B: b)).Where(x => x.A.Turns >= far && x.B.Turns >= far).ToList();
                if (pairs.Count < 20) continue;
                var d = pairs.Select(x => x.A.Of[i] - x.B.Of[i]).ToList();
                double mean = d.Average(), error = Math.Sqrt(d.Sum(x => (x - mean) * (x - mean)) / Math.Max(1, d.Count - 1) / d.Count);
                double g = pairs.Average(x => x.A.Of[i]), b = pairs.Average(x => x.B.Of[i]);
                // How much of it matters about as much as the others, and which way is good for the player.
                var (unit, better, text) = (Fact)i switch
                {
                    Fact.WinSoon => (0.10, 1, $"wins by the end of your next turn in {Pct(g)} of the simulated matches, {otherOne} in {Pct(b)}"),
                    Fact.LoseSoon => (0.10, -1, $"loses within the enemy's next two turns in only {Pct(g)} of the simulated matches, {otherOne} in {Pct(b)}"),
                    Fact.EnemyDofus => (1.5, 1, $"has taken {N(mean)} more life from the enemy Dofus by the end of your next turn"),
                    Fact.OwnDofus => (1.5, -1, $"saves {N(mean)} life of your Dofus in the enemy's next turn"),
                    Fact.OwnMinions => (0.8, 1, $"leaves you {N(mean)} more minions after the enemy's next turn"),
                    Fact.OwnAttack => (2.5, 1, $"leaves you minions with {N(mean)} more attack after the enemy's next turn"),
                    Fact.EnemyMinions => (0.8, -1, $"leaves the enemy {N(mean)} fewer minions after their next turn"),
                    Fact.EnemyAttack => (2.5, -1, $"leaves the enemy minions with {N(mean)} less attack after their next turn"),
                    _ => (1.0, 1, $"leaves you {N(mean)} more cards in hand"),
                };
                double size = mean * better / unit;
                if (size >= 0.5 && Math.Abs(mean) > 3 * error) clear.Add((size, text));
            }
            var said = clear.OrderByDescending(c => c.Weight).Take(2).Select(c => c.Text).ToList();
            if (said.Count == 0) return "No single thing stands out in the next two turns: the advantage builds up later.";
            return "On average, " + char.ToLowerInvariant(subject[0]) + subject.Substring(1) + " " + string.Join(", and ", said) + ".";
        }
    }
}
