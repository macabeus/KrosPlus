#nullable disable
using System;
using System.Collections.Generic;

namespace KrosPlus.Sim
{
    /// <summary>
    /// What a position looks like to player p, as numbers: the inputs of the bot's judgement (Bot.Evaluate),
    /// whose weights were fitted to who won the matches such positions came from. Reads only what p may
    /// know. `known` is as in Bot.Evaluate.
    /// </summary>
    public static class Judge
    {
        public static readonly string[] Names;
        /// <summary>The inputs about hurting the other side's Dofus, which Policy.Aggression scales.</summary>
        public static readonly bool[] Attacking;
        public static int Count => Names.Length;

        // Where the groups start.
        static readonly int enemyReal, enemyHidden, myReal, myFake, dofus, mine, theirs, myLane, theirLane, rest;

        static Judge()
        {
            var names = new List<string>();
            int Group(params string[] of) { int start = names.Count; names.AddRange(of); return start; }
            string[] Four(string s) => new[] { s + " -1", s + " -2", s + " -3", s + " -4" };
            enemyReal = Group(Four("enemy real Dofus"));
            enemyHidden = Group(Four("enemy hidden Dofus"));
            myReal = Group(Four("my real Dofus"));
            myFake = Group(Four("my fake Dofus"));
            dofus = Group("enemy real destroyed", "enemy fake destroyed", "my real destroyed", "my fake destroyed", "enemy real shown", "enemy fake shown", "my real shown", "my fake shown");
            string[] Side(string s) => new[] { s + " minions", s + " attack", s + " toughness", s + " walls", s + " range", s + " wins its fight", s + " loses its fight", s + " trades", s + " on a dead row", s + " movement" };
            mine = Group(Side("my"));
            theirs = Group(Side("their"));
            string[] Lane(string s) => new[] { s + " next walk", s + " in 2 walks", s + " later", s + " kills next walk", s + " kills in 2", s + " kills later" };
            var lanes = new List<string>();
            foreach (var what in new[] { "real", "hidden", "fake" }) lanes.AddRange(Lane("my lane to a " + what));
            lanes.AddRange(Lane("my lane, one real down"));
            myLane = Group(lanes.ToArray());
            lanes.Clear();
            foreach (var what in new[] { "real", "fake" }) lanes.AddRange(Lane("their lane to my " + what));
            lanes.AddRange(Lane("their lane, one real down"));
            theirLane = Group(lanes.ToArray());
            rest = Group("my hand", "my hand's worth", "my hand over 7", "their hand", "my reserve", "their reserve", "my seeds", "their seeds", "my prisms", "their prisms", "my curses", "one");
            Names = names.ToArray();
            Attacking = new bool[Count];
            for (int i = 0; i < Count; i++) Attacking[i] = i < myReal || i == dofus || i == dofus + 1 || i >= myLane && i < theirLane;
        }

        public static void Read(Game g, int p, (bool Destroyed, bool Revealed)[] known, double[] f)
        {
            Array.Clear(f, 0, f.Length);
            int o = 1 - p;
            Dofus[] en = g.Dofus[o], my = g.Dofus[p];
            int knownReal = 0, hidden = 0;
            bool oneDown = false, lostOne = false;
            for (int r = 0; r < Game.ROWS; r++)
            {
                if (known[r].Revealed || known[r].Destroyed) { if (en[r].Real) knownReal++; } else hidden++;
                if (en[r].Destroyed && en[r].Real && (known[r].Revealed || known[r].Destroyed)) oneDown = true;
                if (my[r].Destroyed && my[r].Real) lostOne = true;
            }
            double pHidden = hidden > 0 ? Math.Min(1.0, Math.Max(0.0, (3 - knownReal) / (double)hidden)) : 0.0;
            for (int r = 0; r < Game.ROWS; r++)
            {
                bool open = known[r].Revealed || known[r].Destroyed;
                double real = open ? (en[r].Real ? 1 : 0) : pHidden;
                if (en[r].Destroyed) { f[dofus] += real; f[dofus + 1] += 1 - real; }
                else
                {
                    if (open) f[dofus + (en[r].Real ? 4 : 5)]++;
                    int d = 5 - en[r].Life;
                    if (d > 0 && !(open && !en[r].Real)) f[(open ? enemyReal : enemyHidden) + d - 1] += 1;
                }
                if (my[r].Destroyed) f[dofus + (my[r].Real ? 2 : 3)]++;
                else
                {
                    if (my[r].Revealed) f[dofus + (my[r].Real ? 6 : 7)]++;
                    int d = 5 - my[r].Life;
                    if (d > 0) f[(my[r].Real ? myReal : myFake) + d - 1]++;
                }
            }
            foreach (var m in g.Minions)
            {
                bool isMine = m.Owner == p;
                int s = isMine ? mine : theirs, a = g.AttackOf(m), mp = g.MpOf(m), ahead = g.LastsFor(m), tough = Math.Max(1, ahead);
                f[s]++;
                f[s + 1] += Math.Min(a, 9);
                f[s + 2] += Math.Min(tough, 10);
                if (mp == 0) { f[s + 3]++; continue; }
                f[s + 9] += Math.Min(mp, 6);
                int range = g.RangeOf(m);
                if (range > 1) f[s + 4]++;
                if (a == 0) continue;
                var blocker = g.FirstEnemyAhead(m).Minion;
                if (blocker != null)
                {
                    bool kill = a >= blocker.Life + blocker.Armor, die = g.AttackOf(blocker) >= tough;
                    if (kill || die) f[s + (kill && die ? 7 : kill ? 5 : 6)]++;
                    continue;
                }
                var dof = g.Dofus[1 - m.Owner][m.Row];
                if (dof.Destroyed) { f[s + 8]++; continue; }
                if (ahead == 0) continue;
                int steps = Math.Abs((m.Owner == 0 ? 8 : 1) - m.Col) - (range - 1);
                int walks = steps <= mp ? 0 : steps <= 2 * mp ? 1 : 2;
                double hit = Math.Min(a, dof.Life);
                void Lane(int start, double weight)
                {
                    f[start + walks] += weight * hit;
                    if (a >= dof.Life) f[start + 3 + walks] += weight;
                }
                if (isMine)
                {
                    bool open = known[m.Row].Revealed;
                    double real = open ? (dof.Real ? 1 : 0) : pHidden;
                    Lane(myLane + (!open ? 6 : dof.Real ? 0 : 12), 1);
                    if (oneDown) Lane(myLane + 18, real);
                }
                else
                {
                    Lane(theirLane + (dof.Real ? 0 : 6), 1);
                    if (lostOne && dof.Real) Lane(theirLane + 12, 1);
                }
            }
            PlayerState pl = g.Players[p], po = g.Players[o];
            f[rest] = pl.Hand.Count;
            foreach (var c in pl.Hand)
            {
                if (c.Def.Hint.Junk) continue;
                if (c.Def.Tags.Contains("curse")) f[rest + 10]++;
                f[rest + 1] += Math.Min(c.Def.Cost, 8);
            }
            f[rest + 2] = Math.Max(0, pl.Hand.Count - 7);
            f[rest + 3] = po.Hand.Count;
            f[rest + 4] = pl.Reserve;
            f[rest + 5] = po.Reserve;
            f[rest + 6] = pl.Seeds;
            f[rest + 7] = po.Seeds;
            for (int r = 0; r < Game.ROWS; r++) { if (g.Prisms[p][r]) f[rest + 8]++; if (g.Prisms[o][r]) f[rest + 9]++; }
            f[rest + 11] = 1;
        }
    }
}
