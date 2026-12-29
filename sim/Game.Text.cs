#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim
{
    // The match as text, for logs and for whoever plays from a terminal.
    public partial class Game
    {
        /// <summary>The player markers of a log line: ME and OPP for a viewer, P0 and P1 otherwise.</summary>
        public static string Names(string text, int? viewer = null) => viewer == null
            ? text.Replace("<0>", "P0").Replace("<1>", "P1")
            : text.Replace($"<{viewer}>", "ME").Replace($"<{1 - viewer}>", "OPP");

        public string DescribeTarget(Target t)
        {
            switch (t.Kind)
            {
                case 'm': var m = MinionByUid(t.A); return m == null ? "?" : $"<{m.Owner}> {m.Card}@{m.Cell}";
                case 'd': return $"<{t.A}> Dofus row {t.B}";
                case 'r': return "row " + t.A;
                case 'c': return $"cell {t.A},{t.B}";
                default: return "";
            }
        }

        /// <summary>For example "play Shesearch 8,2" or "play Orb > OPP Nox@4,3".</summary>
        public string DescribeAction(GameAction a, int? viewer = null)
        {
            if (a.Kind == ActionKind.End) return "end turn";
            if (a.Kind == ActionKind.Reserve) return $"use reserve (+{Players[Active].Reserve} AP)";
            return Names("play " + CardOf(Active, a).Name + (a.Cell.IsNone ? "" : " " + a.Cell)
                         + (a.Target.IsNone ? "" : " > " + DescribeTarget(a.Target)), viewer);
        }

        static string ArmorText(Minion m) => m.Armor > 0 ? $"+{m.Armor}AR" : "";

        public string MinionText(Minion m)
        {
            var flags = new List<string>();
            if (m.EnteredTurn >= TurnId && m.Owner == Active) flags.Add("new");
            if (m.Silenced) flags.Add("silenced");
            else flags.AddRange(m.Keywords.OrderBy(k => k, StringComparer.Ordinal));
            if (RangeOf(m) > 1) flags.Add("range " + RangeOf(m));
            if (m.Resistance > 0) flags.Add("resistance " + m.Resistance);
            if (m.Counters.On("stun")) flags.Add("stunned");
            if (m.Counters.On("doomed")) flags.Add("doomed");
            return $"<{m.Owner}> {m.Card} {AttackOf(m)}/{m.Life}{ArmorText(m)} mp{MpOf(m)} @{m.Cell}{(flags.Count > 0 ? " (" + string.Join(", ", flags) + ")" : "")}";
        }

        static string SeedText(PlayerState p) => p.Seeds > 0 ? ", seeds " + p.Seeds : "";

        public string BoardLine() => string.Join(" | ", new[] { 0, 1 }.Select(p => $"<{p}> board: " + (Allies(p).Count == 0 ? "-" :
            string.Join(", ", Allies(p).OrderBy(m => m.Row).ThenBy(m => m.Col).Select(m => $"{m.Card}@{m.Cell}({AttackOf(m)}/{m.Life}{ArmorText(m)})")))));

        /// <summary>Life per row: X destroyed; * real, shown only to the owner or once revealed; f known fake.</summary>
        public string DofusText(int owner, int? viewer = null) => "[" + string.Join(" ", Dofus[owner].Select(d =>
            (d.Destroyed ? "X" : d.Life.ToString()) + (d.Real && (viewer == null || viewer == owner || d.Revealed) ? "*" : d.Revealed && !d.Real && !d.Destroyed ? "f" : ""))) + "]";

        public string DofusLine(int? viewer = null) => $"<0> Dofus {DofusText(0, viewer)}  <1> Dofus {DofusText(1, viewer)}";

        /// <summary>The state as player `me` sees it: no enemy hand, no deck order, no hidden Dofus.</summary>
        public string Render(int me)
        {
            int op = 1 - me;
            PlayerState pm = Players[me], po = Players[op];
            var L = new List<string>();
            if (Over) L.Add($"MATCH OVER: {(Winner == DRAW ? "draw" : Winner == me ? "ME won" : "OPP won")} ({WinReason})");
            else if (Phase == "mulligan") L.Add("MULLIGAN PHASE: you may replace any of your 3 cards once");
            L.Add($"Turn {Round}, {(Active == me ? "ME" : "OPP")} to play. I am player {me}: I summon on column {string.Join("/", ZoneCols(me))} and walk {(me == 0 ? "right (to column 9)" : "left (to column 0)")}.");
            L.Add($"ME : AP {pm.Ap}, reserve {pm.Reserve}{SeedText(pm)}, hand {pm.Hand.Count}, deck {pm.Deck.Count}, discard {pm.Discard.Count}");
            L.Add($"OPP: AP {po.Ap}, reserve {po.Reserve}{SeedText(po)}, hand {po.Hand.Count}, deck {po.Deck.Count}, discard {po.Discard.Count}; summons on column {string.Join("/", ZoneCols(op))}");
            L.Add($"Dofus rows 0-4 (X destroyed, * real, f known fake):  ME {DofusText(me, me)} on column {DofusCol(me)}   OPP {DofusText(op, me)} on column {DofusCol(op)}");
            string PrismText(int side)
            {
                var there = Enumerable.Range(0, ROWS).Where(r => Prisms[side][r]).Select(r => r + ":" + PRISM_ROWS[r]).ToList();
                return $"{(side == me ? "ME" : "OPP")} column {SummonCol(side)}: {(there.Count > 0 ? string.Join(" ", there) : "none")}";
            }
            L.Add("Prisms (row:kind)  " + PrismText(me) + " | " + PrismText(op));
            if (Objects.Count > 0)
                L.Add("On the ground: " + string.Join(", ", Objects.Items().OrderBy(x => x.Cell.Col).ThenBy(x => x.Cell.Row).Select(x => $"{x.Value.Name} ({(x.Value.Owner == me ? "ME" : "OPP")}) @{x.Cell}")));
            L.Add("Board (name attack/life mpN @column,row):");
            for (int r = 0; r < ROWS; r++)
                if (RowMinions(r).Count > 0) L.Add($"  row {r}: {string.Join("  |  ", RowMinions(r).Select(m => Names(MinionText(m), me)))}");
            if (Minions.Count == 0) L.Add("  (empty)");
            L.Add("My hand:");
            for (int i = 0; i < pm.Hand.Count; i++)
            {
                var d = pm.Hand[i].Def;
                L.Add($"  {i}. {d.Name} [{CostOf(me, pm.Hand[i])} AP] {(d.IsMinion ? $"{d.Attack}/{d.Life} mp{d.Mp}" : "spell")}{(d.EffectIgnored ? " (its effect is not simulated)" : "")}");
            }
            if (pm.Hand.Count == 0) L.Add("  (empty)");
            if (pm.Seeds > 0) L.Add($"  Seed reserve: {pm.Seeds}, to plant for {CostOf(me, seedCard)} AP each");
            return string.Join("\n", L);
        }

        /// <summary>The log from line `from`, as `viewer` may read it; null: everything.</summary>
        public string LogText(int? viewer = null, int from = 0)
        {
            var lines = new List<string>();
            foreach (var l in (Log ?? new List<LogLine>()).Skip(from))
            {
                string text = l.Text;
                if (viewer != null && l.Views != null) text = l.Views[viewer.Value];
                else if (viewer != null && l.PrivateTo >= 0 && l.PrivateTo != viewer) text = l.Alt;
                if (text != null) lines.Add(Names(text, viewer));
            }
            return string.Join("\n", lines);
        }
    }
}
