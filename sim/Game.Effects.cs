#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim
{
    // What cards call: entering and leaving the board, damage and death, buffs, cards, dice.
    public partial class Game
    {
        // ---- entering and moving -------------------------------------------------------------

        /// <summary>Put m on a free cell and resolve what lies there.</summary>
        void Place(Minion m, int col, int row)
        {
            Cell old = m.Cell, now = new Cell(col, row);
            bool moved = Grid[old] == m;
            if (moved) Grid.Remove(old);
            m.Col = col; m.Row = row;
            Grid.Put(now, m);
            Arrive(m);
            if (!moved || old == now || !m.Counters.On("attached")) return;
            foreach (var name in m.Counters.Str("attached").Split(','))
                if (name != "" && m.Alive && !m.Silenced) Def(name).OnCarrierMoved?.Invoke(this, m, old, now);
        }

        protected virtual void Arrive(Minion m)
        {
            Cell at = m.Cell;
            for (int side = 0; side < 2; side++)
                if (at.Col == SummonCol(side) && Prisms[side][at.Row])
                    TakePrism(m, side, at.Row);
            var obj = Objects[at];
            if (obj != null && !(Registry.Object(obj.Name)?.Invoke(this, obj, m) ?? false) && Objects[at] == obj) Objects.Remove(at);
        }

        /// <summary>m collects the prism of `side`'s column on `row`, from where it stands. False when there is none.</summary>
        public virtual bool TakePrism(Minion m, int side, int row)
        {
            if (!Prisms[side][row]) return false;
            Prisms[side][row] = false;
            PrismEffect(m, PRISM_ROWS[row]);
            PrismGone(side, m.Owner);
            return true;
        }

        /// <summary>A White Larva: prisms are used up for nothing, but not the one it is played on (recorded).</summary>
        protected bool PrismsOff(Minion m)
        {
            for (int i = 0; i < Minions.Count; i++) if (Minions[i] is var o && o.Carries("prisms_off") && !o.Silenced && o.Alive && (o != m || m.EnteredTurn < TurnId)) return true;
            return false;
        }

        /// <summary>What a prism gives to the player of the minion that collects it.</summary>
        public void PrismEffect(Minion m, string kind)
        {
            if (Logging) Ev($"    <{m.Owner}> {m.Card} takes the {kind} Prism (row {m.Row})");
            if (Stats != null) Stats[m.Owner].Prisms++;
            if (PrismsOff(m)) return;
            for (int n = InPlay("prisms_twice", m.Owner) ? 2 : 1; n > 0; n--)
                if (kind == "AP") GainReserve(m.Owner, 1);
                else if (kind == "Curse") AddToHand(m.Owner, "Curse");
                else DrawOne(m.Owner);
        }

        internal void PrismGone(int side, int by)
        {
            foreach (var o in Each())
                if (o.Alive && Of(o, o.Def.OnPrismGone) is Action<Game, Minion, int, int> h) using (Acting(o)) h(this, o, side, by);
        }

        HashSet<Minion> leaving;             // about to be transformed; null when none is

        Minion Enter(int owner, string name, Cell cell, string how, int? enteredTurn = null, bool fire = true, bool arrives = true)
        {
            if (!cell.Playable || Grid.Has(cell)) return null;
            string asked = name;
            int by = 0;
            // lasting replacements ("your X are Y while this is in play") act before anything sees X
            if (Minions.May(CardDef.Has.Replaces)) foreach (var o in Each())
                if (o.Alive && leaving?.Contains(o) != true && Of(o, o.Def.ReplaceEntering) is Func<Game, Minion, int, string, string, string> h)
                {
                    string other;
                    using (Acting(o)) other = h(this, o, owner, name, how);
                    if (other != null && other != name)
                    {
                        if (Logging) Ev($"      <{o.Owner}> {o.Card}: the arriving {name} is replaced by {other}");
                        name = other;
                        by = o.Uid;
                        break;
                    }
                }
            var m = NewMinion(name, owner, cell, enteredTurn ?? TurnId);
            (m.Replaced, m.Asked, m.AskedBy) = (asked != name, asked != name ? asked : null, by);
            if (how == "transform" && merged is (int attack, int life, int mp)) { merged = null; m.Attack = attack; m.Life = m.MaxLife = life; m.Mp = mp; }
            Minions.Add(m);
            Grid.Put(cell, m);
            if (how != "play" && Logging) Ev($"      + <{owner}> gets {name} at {cell}");
            // What lies on the cell of a card just played, a Glyph aside, acts after its APPEARANCE.
            var under = how == "play" ? Objects[cell] : null;
            if (under?.Name == "Glyph") under = null;
            if (under != null) { Objects.Remove(cell); lifted = (cell, under); }
            manner = how;
            if (arrives) Arrive(m);
            if (under != null) { Objects.Put(cell, under); lifted = default; }
            if (how == "play") waiting = (m, under);
            if (fire) FireEnter(m, how);
            return m;
        }

        Minion NewMinion(string name, int owner, Cell cell, int entered)
        {
            if (copies == null) return new Minion(++uid, name, owner, cell.Col, cell.Row, entered);
            if (usedCopies == copies.Count) copies.Add(new Minion(0, name, owner, cell.Col, cell.Row, entered));
            return copies[usedCopies++].Renew(++uid, name, owner, cell.Col, cell.Row, entered);
        }

        (Minion M, GroundObject Under) waiting;
        /// <summary>The object under a minion just played, off the board for a moment: it did not go.</summary>
        protected (Cell At, GroundObject Object) lifted;

        /// <summary>The object under a minion just played acts now, if both are still there.</summary>
        protected void StepOnWaiting()
        {
            var (m, under) = waiting;
            waiting = default;
            if (under == null || !m.Alive || Objects[m.Cell] != under) return;
            Arrive(m);
            Settle();
        }

        /// <summary>What answers a played minion after its APPEARANCE.</summary>
        void LateAnswers(Minion m)
        {
            if (Minions.May(CardDef.Has.Enters)) foreach (var o in Each())
                if (o != m && o.Alive && m.OnBoard && o.Def.AnswersLast && o.Owner == m.Owner && Of(o, o.Def.OnAllyEnter) is Action<Game, Minion, Minion, string> h) using (Acting(o)) h(this, o, m, "play");
        }

        void FireEnter(Minion m, string how)
        {
            Standing();
            using var answers = Answering(m, Happened.Came);
            if (Minions.May(CardDef.Has.Enters)) foreach (var o in Each())
            {
                if (o == m || !o.Alive || !m.OnBoard || o.Def.Counts && counted != null && counted.TryGetValue((o.Uid, m.Uid), out int n) && n == 0) continue;
                if (o.Def.Counts && counted != null && counted.ContainsKey((o.Uid, m.Uid))) { if (!o.Silenced) Count(o, m, true); continue; }
                if (o.Def.Counts && m.Replaced && how != "transform" && o.Owner == m.Owner && !o.Silenced)
                {
                    // what it became, then what it came as
                    Count(o, m, true);
                    using (AsAsked(m)) Count(o, m, true);
                    continue;
                }
                if (o.Owner == m.Owner && !(how == "play" && o.Def.AnswersLast) && Of(o, o.Def.OnAllyEnter) is Action<Game, Minion, Minion, string> h) using (Acting(o)) h(this, o, m, how);
                if (Of(o, o.Def.OnAnyEnter) is Action<Game, Minion, Minion, string> g) using (Acting(o)) g(this, o, m, how);
            }
            counted?.Clear();
        }

        string manner;                       // how the latest minion came
        Dictionary<(int, int), int> counted;         // who counted whom already -> how many times are left

        /// <summary>The minions that count m, the oldest first.</summary>
        protected List<Minion> Counting(Minion m) => Minions.Where(o => o != m && o.Alive && !o.Silenced && o.Def.Counts && o.Owner == m.Owner).ToList();

        /// <summary>o counts m now, before the others answer; once: only the minion it came as, or the one it became.</summary>
        protected void Count(Minion o, Minion m, bool once)
        {
            if (!o.Alive || !m.OnBoard) return;
            counted ??= new Dictionary<(int, int), int>();
            bool replaced = m.Replaced;
            int left = counted.TryGetValue((o.Uid, m.Uid), out int n) ? n : replaced && manner != "transform" ? 2 : 1;
            if (left == 0) return;
            if (once || left == 1) m.Replaced = false;
            counted[(o.Uid, m.Uid)] = m.Replaced ? 0 : left - 1;
            using (Acting(o)) o.Def.OnAllyEnter(this, o, m, manner);
            m.Replaced = replaced;
        }

        protected virtual void Remove(Minion m)
        {
            if (Grid[m.Cell] == m) Grid.Remove(m.Cell);
            Minions.Remove(m);
            m.OnBoard = false;
            if (!m.Silenced) m.Def.OnLeave?.Invoke(this, m);
            Standing();
        }

        /// <summary>AR held "as long as" something is true comes and goes with it.</summary>
        protected void Standing(Minion but = null)
        {
            if (Minions.May(CardDef.Has.Standing)) foreach (var m in Minions)
            {
                if (m.Def.StandingArmor == null || m == but) continue;
                int had = m.Counters.Int("standing"), now = m.Silenced ? 0 : m.Def.StandingArmor(this, m);
                if (now == had) continue;
                m.Counters["standing"] = now;
                if (m.Silenced) continue;
                AddArmor(m, now - had);
                Stood(m);
            }
        }

        /// <summary>A new minion on a free cell, not from hand; null when the cell is taken or off the
        /// board. Its APPEARANCE fires with no target.</summary>
        public Minion Summon(int owner, string name, Cell cell, bool appearance = true)
        {
            var m = Enter(owner, name, cell, "summon");
            if (m != null && m.Alive && appearance)
            {
                var d = Def(name);
                d.OnPlay?.Invoke(this, new PlayCtx(this, owner, null, d, cell, default, m, "summon"));
            }
            Settle();
            return m;
        }

        /// <summary>Several at once, without their APPEARANCE: all are there before the first acts on what lies under it.</summary>
        /// <summary>For the client: all newcomers stand, none has stepped on a prism yet.</summary>
        protected virtual void AllStand() { }
        public List<Minion> SummonAll(int owner, string name, IEnumerable<Cell> cells)
        {
            List<Minion> born;
            using (Massing())
            {
                born = cells.Select(c => Enter(owner, name, c, "summon", null, false, false)).Where(m => m != null).ToList();
                AllStand();
                foreach (var m in born) if (m.OnBoard) Arrive(m);
            }
            foreach (var m in born) if (m.OnBoard) FireEnter(m, "summon");
            Settle();
            return born;
        }

        /// <summary>Replace m by a fresh minion of another card on its cell. Not a death; IRREMOVABLE does
        /// not stop it. Returns the new minion.</summary>
        public virtual Minion Transform(Minion m, string name, int? owner = null, Source source = default)
        {
            if (!m.OnBoard) return null;
            if (Logging) Ev($"      <{m.Owner}> {m.Card} is transformed into {name}{By(source)}");
            Remove(m);
            var now = Enter(owner ?? m.Owner, name, m.Cell, "transform", m.EnteredTurn);
            if (m == walker) walker = now;
            Settle();
            return now;
        }

        /// <summary>m becomes `name`, even when the hit it answers killed it: its card is in the discard pile by then (recorded: Moumoune).</summary>
        public virtual Minion TransformEvenDead(Minion m, string name)
        {
            if (m.OnBoard) return Transform(m, name);
            if (!m.Dead || Grid.Has(m.Cell)) return null;
            if (Logging) Ev($"      <{m.Owner}> {m.Card} comes back as {name}");
            var now = Enter(m.Owner, name, m.Cell, "transform", m.EnteredTurn);
            if (m == walker) walker = now;
            return now;
        }

        /// <summary>m takes what lies on a cell without going there; `then` comes of it too, but from m.</summary>
        public virtual void TakeFromAfar(Minion m, Cell at, Action take, Action then) { take(); then(); }

        /// <summary>Replace several minions, each new one right after the old one, then the others react.
        /// Those still to be replaced have no say in what arrives.</summary>
        public virtual List<Minion> TransformMany(IEnumerable<Minion> minions, string name, int? owner = null, Source source = default)
        {
            var todo = Front(minions.Where(m => m.OnBoard));
            var now = new List<Minion>();
            var saved = leaving;
            leaving = todo.ToHashSet();
            using (Massing()) foreach (var m in todo)
            {
                if (Logging) Ev($"      <{m.Owner}> {m.Card} is transformed into {name}{By(source)}");
                Remove(m);
                var n = Enter(owner ?? m.Owner, name, m.Cell, "transform", m.EnteredTurn, false);
                if (n != null) now.Add(n);
            }
            leaving = saved;
            foreach (var n in now) if (n.OnBoard) FireEnter(n, "transform");
            Settle();
            return now;
        }

        /// <summary>m leaves play with no death and goes nowhere.</summary>
        public bool RemoveFromBoard(Minion m, Source source = default)
        {
            if (!m.OnBoard || Irremovable(m, source)) return false;
            Remove(m);
            if (Logging) Ev($"      x <{m.Owner}> {m.Card} leaves the board{By(source)}");
            return true;
        }

        /// <summary>m becomes an object of `owner` that lies where it stood.</summary>
        public virtual void TurnInto(Minion m, string name, int owner, Source source = default)
        {
            var at = m.Cell;
            if (RemoveFromBoard(m, source)) PlaceObject(at, name, owner);
        }

        /// <summary>m leaves play without dying (it destroyed a Dofus, or arrived at a destroyed one).
        /// With toDeck its card goes under the deck, a token's too (326 recorded: 4 were drawn again).</summary>
        public virtual void LeaveBoard(Minion m, bool toDeck = false)
        {
            if (!m.OnBoard) return;
            Remove(m);
            if (Logging) Ev($"      x <{m.Owner}> {m.Card} leaves the board");
            if (toDeck) Players[m.Owner].Deck.Insert(0, CardBack(m));
        }

        /// <summary>The card of a minion that goes back to a deck: what changed its cost stays.</summary>
        Card CardBack(Minion m)
        {
            var c = NewCard(m.Card, m.CostSet);
            c.CostDelta = m.CostDelta;
            c.Shown = true;
            return c;
        }

        /// <summary>m goes back to a hand, its owner's by default; what changed its cost stays. Not a death.</summary>
        public virtual Card ReturnToHand(Minion m, int? toPlayer = null, Source source = default)
        {
            if (!m.OnBoard || Irremovable(m, source)) return null;
            Remove(m);
            if (Logging) Ev($"      x <{m.Owner}> {m.Card} leaves the board{By(source)}");
            var c = m.Def.Token ? AddToHand(toPlayer ?? m.Owner, m.Card, m.CostSet) : Give(toPlayer ?? m.Owner, m.Card, m.CostSet);
            if (c == null) return null;
            c.CostDelta += m.CostDelta;
            foreach (var o in Each())
                if (o.Alive && Of(o, o.Def.OnAnyReturn) is Action<Game, Minion, Minion, int> h) using (Acting(o)) h(this, o, m, toPlayer ?? m.Owner);
            return c;
        }

        /// <summary>m goes back on top of its owner's deck, or at a random place. Not a death.</summary>
        public virtual bool PutOnDeck(Minion m, Source source = default, bool top = true)
        {
            if (!m.OnBoard || Irremovable(m, source)) return false;
            Remove(m);
            if (Logging) Ev($"      x <{m.Owner}> {m.Card} leaves the board{By(source)}");
            var deck = Players[m.Owner].Deck;
            var c = CardBack(m);
            deck.Insert(top ? deck.Count : Rng.Randrange(deck.Count + 1), c);
            return true;
        }

        /// <summary>m dies at once; DEATH effects fire.</summary>
        public bool Destroy(Minion m, Source source = default)
        {
            if (!m.OnBoard || Irremovable(m, source)) return false;
            m.Life = 0;
            m.Killer = source;
            m.KillNo = ++killNo;
            Settle();
            return true;
        }

        protected bool Irremovable(Minion m, Source source) =>
            !source.IsNone && HasKw(m, "irremovable") && SourceOwner(source) != m.Owner;

        static string By(Source source) => source.IsNone ? "" : " (by " + source.Name + ")";

        /// <summary>IRREMOVABLE: it walks, and no card moves it, its owner's neither (recorded: Edass the Killjoy, Joris).</summary>
        public bool Rooted(Minion m) => HasKw(m, "irremovable");

        /// <summary>m runs `n` cells forward now, fights and Dofus hits included. A wall never does.</summary>
        public virtual void Charge(Minion m, int n, string label = null)
        {
            if (!m.Alive || m.Def.Keywords.Contains("wall") || m.Counters.On("stun") || Rooted(m)) return;
            charging = true;
            Advance(m, n, label);
            charged = m;
            Settle();
        }

        /// <summary>m jumps n cells forward over anything, to the last cell before the enemy Dofus at most;
        /// onto the nearest free cell before the landing cell when that one is taken.</summary>
        public virtual void Teleport(Minion m, int n)
        {
            if (!m.Alive || Rooted(m)) return;
            int d = Direction(m.Owner), to = m.Col + d * n;
            to = d > 0 ? Math.Min(to, 8) : Math.Max(to, 1);
            while (to != m.Col && Grid.Has(to, m.Row)) to -= d;
            if (to == m.Col) return;
            Place(m, to, m.Row);
            Settle();
        }

        /// <summary>m is repelled n cells towards its own Dofus, up to the first obstacle. A wall never is.</summary>
        public virtual void Push(Minion m, int n)
        {
            if (!m.Alive || m.Def.Keywords.Contains("wall") || Rooted(m)) return;
            bool moved = false;
            for (int i = 0; i < n && m.Alive; i++)          // a Seed on the way may kill it
            {
                int to = m.Col - Direction(m.Owner);
                if (to < 1 || to > 8 || Grid.Has(to, m.Row)) break;
                Place(m, to, m.Row);
                moved = true;
            }
            if (moved) Settle();
        }

        /// <summary>Put m on a free cell. True when it moved.</summary>
        public virtual bool MoveTo(Minion m, Cell cell)
        {
            if (!m.Alive || !cell.Playable || Grid.Has(cell) || Rooted(m)) return false;
            Place(m, cell.Col, cell.Row);
            Settle();
            return true;
        }

        /// <summary>Move m on its column: to `row`, or to a random free adjacent row.</summary>
        public bool ChangeRow(Minion m, int? row = null, Source source = default)
        {
            if (!m.Alive || Rooted(m)) return false;
            if (row == null)
            {
                var free = new[] { m.Row - 1, m.Row + 1 }.Where(r => r >= 0 && r < ROWS && !Grid.Has(m.Col, r)).ToList();
                if (free.Count == 0) return false;
                row = Rng.Choice(free);
            }
            return MoveTo(m, new Cell(m.Col, row.Value));
        }

        /// <summary>Two minions trade places.</summary>
        public virtual void Swap(Minion a, Minion b)
        {
            if (!a.Alive || !b.Alive || Rooted(a) || Rooted(b)) return;
            Cell ca = a.Cell, cb = b.Cell;
            a.Col = cb.Col; a.Row = cb.Row;
            b.Col = ca.Col; b.Row = ca.Row;
            Grid.Put(cb, a);
            Grid.Put(ca, b);
            Arrive(a);
            Arrive(b);
            Settle();
        }

        /// <summary>
        /// RALLYING, from the APPEARANCE of a minion played from hand: m runs forward, without fighting,
        /// to the column of the nearest allied RALLYING minion ahead on an adjacent row. OnRally of m and
        /// OnRallied of each such minion on that column fire, moved or not. Returns the one it ran to.
        /// </summary>
        public virtual Minion Rally(Minion m)
        {
            if (!m.Alive) return null;
            int d = Direction(m.Owner);
            List<Minion> mates = null;
            Minion to = null;                                // the nearest, the oldest of these
            foreach (var o in Minions)
            {
                if (o == m || !o.Alive || o.Owner != m.Owner || Math.Abs(o.Row - m.Row) != 1 || (o.Col - m.Col) * d < 0 || !HasKw(o, "rallying")) continue;
                (mates ??= new List<Minion>()).Add(o);
                if (to == null || (o.Col - to.Col) * d < 0 || o.Col == to.Col && o.Uid < to.Uid) to = o;
            }
            if (to == null) return null;
            while (m.Alive && m.Col != to.Col && !Grid.Has(m.Col + d, m.Row) && m.Col + d >= 1 && m.Col + d <= 8) Place(m, m.Col + d, m.Row);
            mates.RemoveAll(o => o == to || !o.Alive || o.Col != m.Col);
            mates.Insert(0, to);
            foreach (var o in mates)
            {
                if (m.Alive && Of(m, m.Def.OnRally) is Action<Game, Minion, Minion> h) using (Acting(m)) h(this, m, o);
                if (o.Alive && m.Col == o.Col && Of(o, o.Def.OnRallied) is Action<Game, Minion, Minion> g) using (Acting(o)) g(this, o, m);
            }
            Settle();
            return to;
        }

        /// <summary>m changes side; it does not walk for its new owner on this turn.</summary>
        public void TakeControl(Minion m, int player)
        {
            if (!m.OnBoard || m.Owner == player) return;
            m.Owner = player;
            m.EnteredTurn = TurnId;
            if (Logging) Ev($"      {m.Card} changes side: now <{player}>");
            Standing();
        }

        /// <summary>A spell takes m for good. Recorded (Seduction): it walks this turn if it was there before, and goes
        /// back to the other side when it is silenced.</summary>
        public void Seduce(Minion m, int player)
        {
            if (!m.OnBoard || m.Owner == player) return;
            int entered = m.EnteredTurn;
            TakeControl(m, player);
            m.EnteredTurn = entered;
            if (m.Counters.On("seduced")) m.Counters.Remove("seduced");
            else m.Counters["seduced"] = 1;
        }

        // ---- damage and death ----------------------------------------------------------------

        sealed class BatchEnd : IDisposable
        {
            internal Game Of;
            public BatchEnd(Game g) { Of = g; }
            public void Dispose() { if (--Of.batch == 0) Of.Settle(); }
        }

        /// <summary>`using (game.Batch())`: the damage dealt inside is simultaneous. COUNTERATTACK and
        /// deaths resolve when the block ends.</summary>
        public IDisposable Batch() { batch++; return batchEnd ??= new BatchEnd(this); }
        BatchEnd batchEnd;

        /// <summary>Whose effect a source is: the minion's owner, else the active player.</summary>
        public int SourceOwner(Source source) => source.Minion != null ? source.Minion.Owner : Active;

        /// <summary>Damage to a minion. Returns the damage really dealt, on armor included.</summary>
        public virtual int DealDamage(Minion m, int amount, Source source = default, string label = null, bool piercing = false)
        {
            if (!m.OnBoard || m.Life <= 0 || amount <= 0) return 0;
            piercing = piercing || source.Minion != null && HasKw(source.Minion, "piercing");
            if (!dropping && Shields())
            {
                foreach (var o in Each())
                    if (o.Alive && Of(o, o.Def.ModifyDamage) is Func<Game, Minion, Minion, int, Source, int> h)
                        using (Acting(o)) amount = h(this, o, m, amount, source);
                if (amount <= 0) return 0;
            }
            if (!piercing)
            {
                if (HasKw(m, "shield"))
                {
                    m.DropKeyword("shield");
                    m.Counters["spent_shield"] = 1;
                    if (Logging) Ev($"      <{m.Owner}> {m.Card} loses its shield");
                    return 0;
                }
            }
            if (!dropping) amount -= ResistanceOf(m);        // ARMOR-PIERCING does not pass it (recorded)
            if (!dropping) amount += HitBoost(m);
            if (amount <= 0) return 0;
            // Armor takes the hit first; ARMOR-PIERCING damage goes to life and leaves the armor.
            int absorbed = piercing ? 0 : Math.Min(m.Armor, amount);
            m.Armor -= absorbed;
            m.Life -= amount - absorbed;
            if (Logging)
            {
                string from = label ?? source.Name;
                if (Logging) Ev($"      <{m.Owner}> {m.Card} takes {amount - absorbed}{(absorbed > 0 ? $" (+{absorbed} on armor)" : "")}{(from != null ? " from " + from : "")} -> {Math.Max(0, m.Life)} life");
            }
            if (m.Life <= 0) { m.Killer = source; m.KillNo = ++killNo; }
            else Wake(m);
            pendingHits.Add((m, dropping ? 0 : amount, source));                     // 0: nobody answers
            if (batch == 0) Settle();
            return amount;
        }

        bool Shields() { if (Minions.May(CardDef.Has.Shields)) foreach (var o in Minions) if (o.Def.ModifyDamage != null) return true; return false; }

        /// <summary>A stunned minion that is hurt wakes up at once (every recorded one that survived: Uppercut, fights).</summary>
        void Wake(Minion m)
        {
            if (!m.Counters.On("stun")) return;
            m.Counters.Remove("stun");
            m.Counters["woken"] = 1;                         // until its next walk, for the client
        }

        bool dropping;

        /// <summary>The life of m drops to `life`. It is told like damage, but nobody "suffers damage" (recorded: a Mummy hit by
        /// Sellor Noob gives nothing to the reserve, and gives it for every other hit).</summary>
        public void DropLife(Minion m, int life, Source source = default)
        {
            if (m.Life <= life) return;
            using (Batch())
            {
                dropping = true;
                try { DealDamage(m, m.Life - life, source, null, piercing: true); }
                finally { dropping = false; }
            }
        }

        /// <summary>The same damage to several minions at once.</summary>
        public void DealDamageMany(IEnumerable<Minion> targets, int amount, Source source = default, bool piercing = false) =>
            DealDamageMany(targets, _ => amount, source, piercing);

        public void DealDamageMany(IEnumerable<Minion> targets, Func<Minion, int> amount, Source source = default, bool piercing = false)
        {
            using (Batch()) foreach (var t in Front(targets, SourceOwner(source))) DealDamage(t, amount(t), source, null, piercing);
        }

        /// <summary>Damage to a Dofus. True when this destroys it.</summary>
        public virtual bool DamageDofus(int owner, int row, int amount, Source source = default, string label = null)
        {
            var dof = Dofus[owner][row];
            if (dof.Destroyed || amount <= 0 || Winner != null || DofusInvulnerable[owner] >= TurnId) return false;
            if (dof.Counters.On("guard"))
            {
                // Invulnerable while the minion that guards it is in play.
                if (MinionByUid(dof.Counters.Int("guard")) is Minion guard && !guard.Silenced) return false;
                dof.Counters.Remove("guard");
            }
            if (dof.Counters.On("blood_tie"))
            {
                // The minion that protects it takes the damage.
                if (MinionByUid(dof.Counters.Int("blood_tie")) is Minion blood && blood.Alive) { DealDamage(blood, amount, source, label); return false; }
                dof.Counters.Remove("blood_tie");
            }
            if (dof.Counters.On("shield"))
            {
                dof.Counters.Remove("shield");
                if (Logging) Ev($"      ** <{owner}> Dofus row {row}: the shield takes the hit");
                return false;
            }
            dof.Life -= amount;
            string from = label ?? source.Name;
            if (Logging) Ev($"      ** <{owner}> Dofus row {row} takes {amount}{(from != null ? " from " + from : "")} -> {Math.Max(0, dof.Life)} life");
            if (Stats != null)
            {
                var dd = Stats[1 - owner].DofusDamage;
                string key = source.Name ?? "?";
                dd[key] = (dd.TryGetValue(key, out var had) ? had : 0) + amount;
            }
            int dealt = dof.Life >= 0 ? amount : amount + dof.Life;
            bool destroyed = dof.Life <= 0;
            if (destroyed) DestroyDofus(owner, row, source);
            // Effects that react come after the destruction, and not at all once the match is decided.
            if (Winner == null)
                foreach (var o in Each())
                    if (o.Alive && Of(o, o.Def.OnDofusDamage) is Action<Game, Minion, int, int, int, Source> h)
                        using (AnsweringDofus(owner, row, o))
                        using (Acting(o)) h(this, o, owner, row, dealt, source);
            return destroyed;
        }

        /// <summary>The Dofus falls, whatever its life. OnDofusDamage does not fire.</summary>
        public void DestroyDofus(int owner, int row, Source source = default)
        {
            var dof = Dofus[owner][row];
            dof.Life = 0;
            dof.Destroyed = dof.Revealed = true;
            dof.Detach();
            dof.DestroyedBy = source.Name ?? "?";
            if (Logging) Ev($"      ## <{owner}> Dofus row {row} is DESTROYED ({(dof.Real ? "real" : "fake")})");
            Stats?[1 - owner].DofusKills.Add((row, dof.Real, dof.DestroyedBy, Round));
            DecideOnDofus();
        }

        public void HealDofus(int owner, int row, int amount)
        {
            var dof = Dofus[owner][row];
            if (InPlay("heals_hurt")) DamageDofus(owner, row, amount);
            else if (!dof.Destroyed) dof.Life = Math.Min(DOFUS_LIFE, dof.Life + amount);
        }

        /// <summary>Put the card `name` on a Dofus; it works for player `by`, the Dofus's owner by default.</summary>
        public void AttachToDofus(int owner, int row, string name, int? by = null)
        {
            if (Dofus[owner][row].Destroyed) return;
            Dofus[owner][row].Attach(name, by ?? owner);
            if (Logging) Ev($"      <{owner}> Dofus row {row} carries {name}");
        }

        /// <summary>Remove the attached card `name` (all of them when null). Returns how many went.</summary>
        public int DetachFromDofus(int owner, int row, string name = null) => Dofus[owner][row].Detach(name);

        /// <summary>Two Dofus of a player trade places, with all that is on them.</summary>
        public void SwapDofus(int owner, int a, int b)
        {
            var d = Dofus[owner];
            (d[a], d[b]) = (d[b], d[a]);
            if (Logging) Ev($"      <{owner}> the Dofus of rows {a} and {b} trade places");
        }

        public virtual void RevealDofus(int owner, int row)
        {
            if (Dofus[owner][row].Revealed || Dofus[owner][row].Destroyed) return;
            Dofus[owner][row].Revealed = true;
            if (Logging) Ev($"      <{owner}> Dofus row {row} is revealed ({(Dofus[owner][row].Real ? "real" : "fake")})");
        }

        /// <summary>Player p's Dofus take no damage until p's next turn starts.</summary>
        public void SetDofusInvulnerable(int p, int turns = 1) => DofusInvulnerable[p] = TurnId + 2 * turns - 1;

        /// <summary>
        /// Resolve pending hits, then deaths, until nothing is left. Victim by victim, in the order they
        /// were hit: a minion that dies leaves and answers before the next victim leaves.
        /// </summary>
        protected virtual void Settle()
        {
            if (settling || batch > 0) return;
            if (pendingHits.Count == 0 && !AnyDown()) return;
            settling = true;
            try
            {
                for (int guard = 0; guard < 200; guard++)
                {
                    if (pendingHits.Count > 0)
                    {
                        var hits = pendingHits;
                        (pendingHits, spareHits) = (spareHits ?? new List<(Minion, int, Source)>(), null);
                        var outer = fallen;
                        fallen = none;
                        foreach (var (m, _, _) in hits)
                            if (m.Life <= 0 && m.OnBoard && !fallen.Contains(m)) { if (fallen == none) fallen = SpareList(); fallen.Add(m); }
                        using (Mourning(fallen))
                        for (int i = 0; i < hits.Count; i++)
                        {
                            var (m, amount, source) = hits[i];
                            bool there = m.OnBoard || m.Dead && fallen.Contains(m);      // dead: it fell with what an earlier answer hit
                            bool again = false;
                            for (int k = i + 1; k < hits.Count && !again; k++) again = hits[k].M == m;
                            if (m.OnBoard && m.Life <= 0 && !again)
                            {
                                Remove(m);
                                m.Dead = true;
                                Die(m);
                            }
                            using var answers = Answering(m, Happened.Hit);
                            if (amount == 0) continue;
                            if (there && Of(m, m.Def.OnDamage) is Action<Game, Minion, int, Source> h) using (Acting(m)) h(this, m, amount, source);
                            if (Minions.May(CardDef.Has.SeesDamage)) foreach (var o in Each())
                                if (o != m && o.Alive && Of(o, o.Def.OnAnyDamage) is Action<Game, Minion, Minion, int, Source> g)
                                    using (Acting(o)) g(this, o, m, amount, source);
                            // What an answer hits is settled, deaths too, before the next one answers (recorded: Burning Blood and Sacrier's Foot
                            // with Enklarver and Barry, Meowxchange).
                            if (pendingHits.Count > 0 && i + 1 < hits.Count) { settling = false; Settle(); settling = true; }
                        }
                        Spare(fallen);
                        fallen = outer;
                        hits.Clear();
                        spareHits = hits;
                        continue;
                    }
                    if (!AnyDown()) break;
                    var dead = SpareList();               // in the order they were killed
                    foreach (var m in Minions)
                        if (m.Life <= 0) { int at = dead.Count; while (at > 0 && dead[at - 1].KillNo > m.KillNo) at--; dead.Insert(at, m); }
                    foreach (var m in dead) { Remove(m); m.Dead = true; }
                    var before = fallen;
                    fallen = dead;
                    using (Mourning(dead)) foreach (var m in dead) Die(m);
                    Spare(dead);
                    fallen = before;
                }
            }
            finally { settling = false; }
        }

        bool AnyDown()
        {
            for (int i = 0; i < Minions.Count; i++) if (Minions[i].Life <= 0) return true;
            return false;
        }

        // A look-ahead uses the lists of the dead again; the client's match may keep them.
        List<Minion> spareList;
        List<Minion> SpareList() { var l = spareList ?? new List<Minion>(); spareList = null; return l; }
        void Spare(List<Minion> l) { if (copies == null || l == none) return; l.Clear(); spareList = l; }

        static readonly List<Minion> none = new List<Minion>();
        List<Minion> fallen = none;
        Minion charged;                      // the last one that charged

        /// <summary>A fight that is itself part of a DEATH effect: its deaths come now, not after the effect.</summary>
        protected internal void SettleInside()
        {
            if (!settling) return;
            settling = false;
            Settle();
            settling = true;
        }

        /// <summary>Does m's card go to the discard pile when it dies? Not a token's, nor a NECRO minion's,
        /// which is banished unless silenced.</summary>
        public bool Discarded(Minion m) => Rests(m) && !Banishing;
        protected static bool Rests(Minion m) => !m.Def.Token && (m.Silenced || !m.Def.Keywords.Contains("necro"));

        /// <summary>Necro Drheller: what would go to a discard pile is banished.</summary>
        protected bool Banishing => Banisher != null;

        /// <summary>The Necro Drheller that banishes: those that die together with it, and itself, are banished too (recorded).</summary>
        protected Minion Banisher
        {
            get
            {
                foreach (var m in Minions) if (m.Carries("banishes") && !m.Silenced && (m.Alive || fallen.Contains(m))) return m;
                foreach (var m in fallen) if (m.Carries("banishes") && !m.Silenced) return m;
                return null;
            }
        }

        /// <summary>A card goes to the discard pile of p.</summary>
        public void ToPile(int p, string name) { if (Banishing) Passes(p, name); else Players[p].Discard.Add(name); }
        /// <summary>For the client: a card goes through the discard pile of p and out of the game.</summary>
        protected virtual void Passes(int p, string name) { }

        /// <summary>The card of a dead minion goes to the discard pile, or where a spell cast on it says.</summary>
        void GoToRest(Minion m)
        {
            bool hand = HasKw(m, "returns_on_death"), deck = !hand && HasKw(m, "buried"), piled = Discarded(m);
            if (piled) Players[m.Owner].Discard.Add(m.Card);
            if (!hand && !deck) return;
            if (hand && piled && Players[m.Owner].Hand.Count >= HAND_LIMIT) return;
            if (deck) CardToDeck(m.Owner, m.Card, piled);
            else
            {
                if (piled) Players[m.Owner].Discard.RemoveAt(Players[m.Owner].Discard.Count - 1);
                AddToHand(m.Owner, m.Card);
            }
        }

        /// <summary>A card on top of a deck; fromPile: the last of the discard pile.</summary>
        protected virtual void CardToDeck(int p, string name, bool fromPile)
        {
            if (fromPile) Players[p].Discard.RemoveAt(Players[p].Discard.Count - 1);
            var c = NewCard(name);
            c.Shown = true;
            Players[p].Deck.Add(c);
        }

        /// <summary>Every Pruned Rat of the discard pile goes back to the hand when a Rat dies, itself too (recorded).</summary>
        void RatsReturn(int p)
        {
            var pile = Players[p].Discard;
            for (int i; (i = pile.LastIndexOf("Pruned Rat")) >= 0 && Players[p].Hand.Count < HAND_LIMIT;) { pile.RemoveAt(i); AddToHand(p, "Pruned Rat"); }
        }

        /// <summary>What happened so far is told before what comes next.</summary>
        public virtual void Told() { }
        /// <summary>For the client: what comes inside comes of the object that now lies on `at`.</summary>
        public virtual IDisposable Laid(Cell at) => null;
        /// <summary>For the client: what an attack of m does besides.</summary>
        protected virtual IDisposable Besides(Minion m, Aim t) => null;
        /// <summary>For the client: the player drew a card, and this answers it.</summary>
        protected virtual IDisposable Drew(Card c) => null;
        Action<Minion> bequest;
        /// <summary>act kills some minions; `then` comes of each death.</summary>
        public void WithDeaths(Action<Minion> then, Action act)
        {
            var outer = bequest;
            bequest = then;
            try { act(); } finally { bequest = outer; }
        }
        public void WithDeath(Minion m, Action then, Action act)
        {
            bool done = false;
            WithDeaths(x => { if (x == m && !done) { done = true; then(); } }, act);
            if (!done && !m.Alive) using (DeathOf(m)) then();
        }

        /// <summary>What comes inside comes of what was just told.</summary>
        /// <param name="own">the abilities end under that one, not under the last thing inside</param>
        public virtual IDisposable Following(bool own = false) => null;
        /// <summary>What answers m inside answers the minion it was asked as.</summary>
        protected virtual IDisposable AsAsked(Minion m) => null;

        protected virtual void Die(Minion m)
        {
            var killer = m.Killer;
            if (Logging) Ev($"      x <{m.Owner}> {m.Card} leaves the board{By(killer)}");
            GoToRest(m);
            if (HasTag(m, "rat")) RatsReturn(m.Owner);
            DeathsThisTurn.Add((m.Card, m.Owner));
            if (Stats != null) { Stats[m.Owner].MinionsLost++; Stats[1 - m.Owner].MinionsKilled++; }
            bool bones = HasKw(m, "pile_of_bones");
            if (Winner != null) return;
            // all answer in the order they came, itself among them
            bool told = false;
            void Own()
            {
                if (told) return;
                told = true;
                if (bones) PlaceObject(m.Cell, "Pile of Bones", m.Owner);
                if (Of(m, m.Def.OnDeath) is Action<Game, Minion, Source> h) using (Acting(m)) h(this, m, killer);
            }
            List<Minion> all = Minions;
            foreach (var x in fallen) if (x.Def.SeesFallen && !all.Contains(x)) { if (all == Minions) all = new List<Minion>(Minions); all.Add(x); }
            if (Minions.May(CardDef.Has.Deaths)) foreach (var o in new Snapshot(all))
            {
                if (o == m) continue;
                if (o.Uid > m.Uid && !m.Def.Rests) Own();
                if (o == killer.Minion && o.Alive && Of(o, o.Def.OnKill) is Action<Game, Minion, Minion> k)
                    using (Answering(m, Happened.Hit)) using (Acting(o)) k(this, o, m);
                if ((o.Alive || o.Def.SeesFallen && fallen.Contains(o)) && Of(o, o.Def.OnAnyDeath) is Action<Game, Minion, Minion, Source> g) using (Acting(o)) g(this, o, m, killer);
            }
            if (!m.Def.Rests) Own();
            if (bequest != null) { Told(); bequest(m); }
            Own();
            for (int q = 0; q < 2; q++) if (Mourners(q)) foreach (var card in Players[q].Hand.ToList()) card.Def.OnHandDeath?.Invoke(this, q, card, m);
            if (HasTag(m, "horde")) Cheaper(m.Owner, d => d.Tags.Contains("horde"));
        }

        bool Mourners(int p) { foreach (var c in Players[p].Hand) if (c.Def.OnHandDeath != null) return true; return false; }

        /// <summary>The cards of p cost 1 AP less wherever they are, in the deck, the hand or on the board, until
        /// they are discarded.</summary>
        public void Cheaper(int p, Func<CardDef, bool> which)
        {
            foreach (var c in Players[p].Deck) if (which(c.Def)) c.CostDelta--;
            foreach (var c in Players[p].Hand) if (which(c.Def)) c.CostDelta--;
            foreach (var o in Minions) if (o.Owner == p && which(o.Def)) o.CostDelta--;
        }

        // ---- buffs ---------------------------------------------------------------------------

        /// <summary>Give life back, up to the maximum. Returns how much.</summary>
        public virtual int Heal(Minion m, int amount)
        {
            if (!m.Alive || amount <= 0) return 0;
            if (InPlay("heals_hurt")) { DealDamage(m, amount); return 0; }
            int before = m.Life;
            m.Life = Math.Min(m.MaxLife, m.Life + amount);
            int healed = m.Life - before;
            if (healed <= 0) return healed;
            AnswerHeal(m, healed);
            return healed;
        }

        /// <summary>All are healed, then each heal is answered (recorded: Protective Word, Matthew Osh).</summary>
        public void HealMany(IEnumerable<Minion> minions, int amount)
        {
            if (InPlay("heals_hurt")) { foreach (var m in minions.ToList()) if (m.Life < m.MaxLife) Heal(m, amount); return; }
            var done = new List<(Minion, int)>();
            foreach (var m in minions.ToList())
            {
                if (!m.Alive || m.Life >= m.MaxLife) continue;
                int healed = Math.Min(m.MaxLife - m.Life, amount);
                m.Life += healed;
                done.Add((m, healed));
                Healed();
                if (Logging) Ev($"      <{m.Owner}> {m.Card} is healed by {healed} -> {m.Life} life");
            }
            foreach (var (m, healed) in done) AnswerHeal(m, healed);
        }
        protected virtual void Healed() { }

        void AnswerHeal(Minion m, int healed)
        {
            void Answer(Minion o)
            {
                if (Of(o, o.Def.OnAnyHeal) is Action<Game, Minion, Minion, int> h) using (Acting(o)) h(this, o, m, healed);
            }
            using (Answering(m, Happened.Healed))
            {
                foreach (var o in Each()) if (o.Alive) Answer(o);
                foreach (var o in fallen.Where(x => x.Def.SeesFallen && !x.Alive).ToList()) Answer(o);
            }
            Settle();
        }

        /// <summary>
        /// Lasting bonuses; negative armor takes armor away, then life. With temporary, attack, mp and
        /// range only, until the end of the current player-turn (turns: 2 = of the next one...).
        /// </summary>
        public void Buff(Minion m, int attack = 0, int armor = 0, int mp = 0, int range = 0, bool temporary = false, int turns = 1)
        {
            if (!m.OnBoard) return;
            if (temporary)
            {
                int until = TurnId + Math.Max(1, turns) - 1;
                void Add(Stat s, int n) { if (n != 0) (m.Temps ??= new List<Minion.Temp>()).Add(new Minion.Temp { Stat = s, Delta = n, Until = until }); }
                Add(Stat.Attack, attack);
                Add(Stat.Mp, mp);
                Add(Stat.Range, range);
                return;
            }
            m.Attack = Math.Max(0, m.Attack + attack);
            m.Mp = Math.Max(0, m.Mp + mp);
            m.Range = Math.Max(1, m.Range + range);
            if (armor >= 0) { m.Armor += armor; return; }
            int gone = Math.Min(m.Armor, -armor);
            m.Armor -= gone;
            m.Life -= -armor - gone;
            if (m.Life <= 0) Settle();
        }

        /// <summary>+n AR; armor never goes below 0 and life is not touched.</summary>
        public void AddArmor(Minion m, int n) { if (m.OnBoard) m.Armor = Math.Max(0, m.Armor + n); }
        public void SetAttack(Minion m, int value) { if (m.OnBoard) m.Attack = Math.Max(0, value); }
        public void SetMp(Minion m, int value) { if (m.OnBoard) m.Mp = Math.Max(0, value); }

        public void SetLife(Minion m, int value)
        {
            if (!m.OnBoard) return;
            m.Life = value;
            m.MaxLife = Math.Max(m.MaxLife, m.Life);
            if (m.Life <= 0) Settle();
        }

        public virtual void GiveKeyword(Minion m, string kw) { if (m.OnBoard) m.AddKeyword(kw); }

        /// <summary>m dies at the end of its owner's next walk.</summary>
        public void Doom(Minion m, string source = "doom") { if (m.OnBoard) m.Counters["doomed"] = source; }

        /// <summary>m skips its owner's next walks; it still strikes back when attacked.</summary>
        public virtual void Stun(Minion m, int walks = 1)
        {
            if (!m.OnBoard) return;
            m.Counters["stun"] = Math.Max(m.Counters.Int("stun"), walks);
            if (Logging) Ev($"      <{m.Owner}> {m.Card} is stunned");
        }

        /// <summary>m loses its keywords, effects and auras, its range, the buffs it had and its armor. The damage
        /// already taken stays; later buffs count.</summary>
        /// <summary>All at once.</summary>
        public virtual void SilenceAll(IEnumerable<Minion> minions, bool farFirst = false)
        {
            foreach (var m in farFirst ? minions.OrderBy(m => -m.Col * Direction(Active)).ThenBy(m => m.Row * -Direction(Active)).ToList() : Front(minions).ToList()) if (m.OnBoard) Silence(m);
        }

        public virtual void Silence(Minion m)
        {
            if (!m.OnBoard || m.Silenced) return;
            m.Silenced = true;
            m.Attack = m.Def.Attack; m.Mp = m.Def.Mp; m.Range = 1;
            m.Temps = null;
            m.Resistance = m.Armor = 0;
            m.Counters.Remove("vulnerability");
            if (Logging) Ev($"      <{m.Owner}> {m.Card} is silenced");
            if (m.Counters.On("seduced")) { Told(); Seduce(m, 1 - m.Owner); }
        }

        // ---- cards ---------------------------------------------------------------------------

        /// <summary>Create a card in a hand. Null when the hand is full.</summary>
        /// <summary>A card that exists goes to a hand; to that player's discard pile when the hand is full.</summary>
        public virtual Card Give(int p, string name, int? costSet = null)
        {
            if (Players[p].Hand.Count >= HAND_LIMIT) ToPile(p, name);
            return AddToHand(p, name, costSet);
        }

        /// <summary>A card is made for a hand. When the hand is full a token is lost, any other card goes to the discard pile
        /// (recorded: Baddoboss, Tsu Tsu Mikaze).</summary>
        public Card Make(int p, string name, int? costSet = null)
        {
            if (Players[p].Hand.Count >= HAND_LIMIT && !Def(name).Token) ToPile(p, name);
            return AddToHand(p, name, costSet);
        }

        public virtual Card AddToHand(int p, string name, int? costSet = null)
        {
            var pl = Players[p];
            if (pl.Hand.Count >= HAND_LIMIT)
            {
                if (Logging) Ev($"      !! <{p}> hand is full: {name} is lost");
                if (Stats != null) Stats[p].Overflow++;
                CardLost(p);
                return null;
            }
            var c = NewCard(name, costSet);
            c.Shown = true;
            pl.Hand.Add(c);
            if (Logging) Ev($"    <{p}> gets {name} in hand");
            c.Def.OnAddToHand?.Invoke(this, p, c);
            return c;
        }

        /// <summary>`count` cards `name` of a hand, the newest first, become one `into`.</summary>
        public virtual void Fuse(int p, string name, int count, string into)
        {
            var hand = Players[p].Hand;
            foreach (var c in Enumerable.Reverse(hand).Where(c => c.Name == name).Take(count).ToList()) hand.Remove(c);
            if (Logging) Ev($"    <{p}> {count} {name}s merge");
            AddToHand(p, into);
        }

        protected virtual Card DrawOne(int p, bool quiet = false)
        {
            if (Winner != null) return null;
            var pl = Players[p];
            if (pl.Deck.Count == 0) { NoCardLeft(p); return null; }
            var c = pl.Deck[pl.Deck.Count - 1];
            pl.Deck.RemoveAt(pl.Deck.Count - 1);
            if (pl.Hand.Count >= HAND_LIMIT)
            {
                ToPile(p, c.Name);
                if (Stats != null) Stats[p].Overflow++;
                if (Logging) Ev($"      !! <{p}> hand is full: a card is lost");
                EvTo(p, $"    <{p}> mills {c.Name} (deck to discard)");
                CardLost(p);
                return null;
            }
            Drawn(p, c, quiet);
            return c;
        }

        void Drawn(int p, Card c, bool quiet = false)
        {
            c.Held = 0;
            Players[p].Hand.Add(c);
            Stats?[p].Drawn.Add((Round, c.Name));
            if (!quiet && Logging) EvTo(p, $"    <{p}> draws {c.Name}", $"    <{p}> draws a card");
            c.Def.OnAddToHand?.Invoke(this, p, c);
            if (Minions.May(CardDef.Has.Draws)) foreach (var o in Each())
                if (o.Alive && Of(o, o.Def.OnDraw) is Action<Game, Minion, int> h) using (Drew(c)) using (Acting(o)) h(this, o, p);
        }

        /// <summary>A draw from an empty deck: 1 damage to each of p's Dofus still standing, every time.</summary>
        protected virtual void NoCardLeft(int p)
        {
            if (Winner != null) return;
            if (Logging) Ev($"      !! <{p}> has no card left to draw");
            Together(() => { for (int r = 0; r < ROWS; r++) if (!Dofus[p][r].Destroyed) DamageDofus(p, r, 1); });
        }

        /// <summary>Player p draws n cards. Returns those that reached the hand.</summary>
        public List<Card> Draw(int p, int n = 1)
        {
            var got = new List<Card>();
            bool outer = lostPending == null;
            if (outer) lostPending = new int[2];
            try { for (int i = 0; i < n; i++) if (DrawOne(p) is Card c) got.Add(c); }
            finally
            {
                if (outer)
                {
                    var lost = lostPending;
                    lostPending = null;
                    for (int q = 0; q < 2; q++) if (lost[q] > 0) CardLost(q, lost[q]);
                }
            }
            return got;
        }

        // The cards lost during one Draw count as one event.
        void CardLost(int p, int n = 1)
        {
            if (lostPending != null) { lostPending[p] += n; return; }
            using var answers = Losing(p);
            foreach (var o in Each())
                if (o.Alive && Winner == null && Of(o, o.Def.OnCardLost) is Action<Game, Minion, int, int> h) using (Acting(o)) h(this, o, p, n);
        }

        /// <summary>Discard a card of the hand, a random one when null.</summary>
        public Card Discard(int p, Card card = null)
        {
            var pl = Players[p];
            if (pl.Hand.Count == 0) return null;
            card ??= Rng.Choice(pl.Hand);
            if (!pl.Hand.Remove(card)) return null;
            ToPile(p, card.Name);
            if (Logging) Ev($"    <{p}> discards {card.Name}");
            return card;
        }

        /// <summary>The first n cards of p's deck go to the discard pile. Each one that is not there hurts, as for a draw
        /// (recorded: Second Wind with 3 cards left).</summary>
        public virtual void Mill(int p, int n)
        {
            var deck = Players[p].Deck;
            for (; n > 0 && Winner == null; n--)
            {
                if (deck.Count == 0) { Told(); NoCardLeft(p); continue; }
                var c = deck.TakeAt(deck.Count - 1);
                ToPile(p, c.Name);
                if (Logging) EvTo(p, $"    <{p}> mills {c.Name} (deck to discard)");
            }
        }

        /// <summary>The first match from the top of p's deck, or null.</summary>
        public Card FindInDeck(int p, Func<CardDef, bool> pred) => Enumerable.Reverse(Players[p].Deck).FirstOrDefault(c => pred(c.Def));

        /// <summary>Move the first match from p's deck to p's hand. Null when none, or lost to a full hand. An empty deck hurts as for any draw.</summary>
        public virtual Card TakeFromDeck(int p, Func<CardDef, bool> pred)
        {
            if (Winner != null) return null;
            if (Players[p].Deck.Count == 0) { NoCardLeft(p); return null; }       // recorded: Lynn Dakartta
            var c = FindInDeck(p, pred);
            if (c == null) return null;
            var pl = Players[p];
            pl.Deck.Remove(c);
            if (pl.Hand.Count >= HAND_LIMIT)
            {
                ToPile(p, c.Name);
                if (Stats != null) Stats[p].Overflow++;
                if (Logging) Ev($"      !! <{p}> hand is full: a card is lost");
                CardLost(p);
                return null;
            }
            Drawn(p, c);
            return c;
        }


        /// <summary>BROTHERHOOD, when p plays such a minion on an enemy one: the other player discards from the deck
        /// every copy of that minion.</summary>
        void Brotherhood(int p, Minion target)
        {
            if (target == null) return;
            var pl = Players[1 - p];
            string name = target.Card;
            foreach (var c in pl.Deck.Where(c => c.Name == name).ToList())
            {
                pl.Deck.Remove(c);
                ToPile(1 - p, c.Name);
                if (Logging) Ev($"      <{1 - p}> {c.Name}: from the deck to the discard pile");
            }
        }

        /// <summary>An Enutrof played on an allied Drheller: the two become one Drhellzerker with the AT and life
        /// of both (recorded nine times; the AR is lost). It comes before the APPEARANCE of the Enutrof, which can no longer give itself anything.</summary>
        void Merge(Minion me, Minion other)
        {
            if (me == null || !me.Alive || !other.Alive) return;
            int attack = AttackOf(me) + other.Attack, life = me.Life + other.Life, mp = Math.Max(me.Mp, other.Mp);
            using (Merging(me, other, attack, life, mp))
            {
                RemoveFromBoard(other);
                merged = (attack, life, mp);                 // MP: 3, not the 2 of the card (recorded with a Golgor)
                Transform(me, "Drhellzerker");
                merged = null;
            }
        }

        (int Attack, int Life, int Mp)? merged;              // what the minion made of two arrives with
        protected virtual IDisposable Merging(Minion me, Minion other, int attack, int life, int mp) => null;

        /// <summary>n Seeds go to the seed reserve of p; those over its limit are lost.</summary>
        public virtual void AddSeeds(int p, int n = 1)
        {
            var pl = Players[p];
            int got = Math.Min(n, SEED_LIMIT - pl.Seeds);
            pl.Seeds += got;
            if (!Logging || n <= 0) return;
            if (Logging) Ev($"      <{p}> seed reserve +{got} -> {pl.Seeds}{(got < n ? $" ({n - got} lost, it is full)" : "")}");
        }

        public void GainReserve(int p, int n = 1) => Players[p].Reserve = Math.Max(0, Players[p].Reserve + n);
        public void GainAp(int p, int n = 1) => Players[p].Ap = Math.Max(0, Players[p].Ap + n);

        // ---- dice and choices ----------------------------------------------------------------

        /// <summary>Until the end of this player-turn, a six-sided die of `player` shows at least `value`.</summary>
        public void SetDieFloor(int player, int value) => DieFloor[player] = (value, TurnId);
        /// <summary>Until the end of this player-turn, coins fall the good way for `player`.</summary>
        public void ForceCoins(int player) => CoinForced[player] = TurnId;

        /// <summary>True: the side that is good for `player`.</summary>
        public bool FlipCoin(int player, Source source = default)
        {
            bool good = Rng.Random() < 0.5;
            if (CoinForced[player] == TurnId) good = true;
            if (LoadedDice?.Count > 0) good = LoadedDice.Dequeue() == 1;
            if (Logging) Ev($"      coin{(source.IsNone ? "" : $" ({source.Name})")}: {(good ? "good" : "bad")}");
            Thrown(good ? 1 : 2, 2, source);
            DiceThrown(player);
            return good;
        }

        /// <summary>`player`: who throws; the active player by default.</summary>
        /// <param name="then">What the result does, before others answer the throw.</param>
        public int RollDie(int sides = 6, Source source = default, int? player = null, Action<int> then = null)
        {
            int n = Rng.Randint(1, sides);
            var (floor, turn) = DieFloor[player ?? Active];
            if (sides == 6 && turn == TurnId && n < floor)
            {
                if (Logging) Ev($"      dice: {n} raised to {floor}");
                n = floor;
            }
            if (LoadedDice?.Count > 0) n = LoadedDice.Dequeue();
            if (Logging) Ev($"      dice: {n}{(source.IsNone ? "" : $" ({source.Name})")}");
            Thrown(n, sides, source);
            then?.Invoke(n);
            DiceThrown(player ?? SourceOwner(source));
            return n;
        }

        /// <summary>A die or a coin shows its result.</summary>
        protected virtual void Thrown(int value, int sides, Source source) { }
        /// <summary>The played card has done what it does; what follows are the answers to it.</summary>
        protected virtual void Resolved() { }

        void DiceThrown(int player)
        {
            foreach (var o in Each())
                if (o.Alive && Of(o, o.Def.OnThrow) is Action<Game, Minion, int> h) using (Acting(o)) h(this, o, player);
            for (int q = 0; q < 2; q++) foreach (var card in Players[q].Hand.ToList()) card.Def.OnHandThrow?.Invoke(this, q, card, player);
        }

        /// <summary>Ask `player` to pick one of `options`: answered by the choices given with the action, then
        /// by the player's chooser, else `otherwise`. Returns the index; -1 without options.</summary>
        public int Choose(int player, IReadOnlyList<string> options, string prompt = "", int otherwise = 0)
        {
            if (options.Count == 0) return -1;
            if (options.Count == 1) return 0;
            int? pick = choiceQueue?.Count > 0 ? choiceQueue.Dequeue() : Choosers?[player]?.Invoke(this, player, options, prompt);
            int i = pick is int n && n >= 0 && n < options.Count ? n : otherwise;
            if (Logging) Ev($"      choice ({prompt}): {options[i]}");
            return i;
        }

        /// <summary>The second minion of a spell that takes two: the one the player pointed at, else a choice from `pool`.</summary>
        public Minion SecondMinion(PlayCtx ctx, List<Minion> pool, string prompt, int otherwise = 0)
        {
            var m = Pointed.IsNone ? null : MinionAt(Pointed);
            if (m == null || m == ctx.Target)
            {
                if (TargetOptional && Pointed.IsNone) return null;            // a recorded play without one (the Training opponent)
                int i = Choose(ctx.Player, pool.Select(x => $"{x.Card} {x.Col},{x.Row}").ToList(), prompt, otherwise);
                if (i < 0) return null;
                m = pool[i];
            }
            SecondPlace(Second = m.Cell);
            return m;
        }

        /// <summary>Where the spell being played points second. To be called before anything moves; the client shows it.</summary>
        public virtual void SecondPlace(Cell cell) { }

        /// <summary>From OnPlay: the turn ends as soon as the card has resolved.</summary>
        public void RequestEndTurn() => endRequested = true;

        // ---- the ground ----------------------------------------------------------------------

        /// <summary>Put an object on a cell. It replaces what lies there, a prism too.</summary>
        public virtual bool PlaceObject(Cell cell, string name, int owner)
        {
            if (!cell.Playable || MinionAt(cell.Col, cell.Row) is Minion m && m.Life > 0) return false;     // the dying make room (recorded: Remington Smisse's Bombs)
            for (int p = 0; p < 2; p++) if (cell.Col == SummonCol(p)) RemovePrism(p, cell.Row, owner);
            Objects.Put(cell, new GroundObject(name, owner));
            return true;
        }

        /// <summary>The prism or the object on a cell goes, and `into` puts something else there.</summary>
        public virtual void Transmute(Cell cell, Action into, int? by = null)
        {
            for (int p = 0; p < 2; p++) if (cell.Col == SummonCol(p)) RemovePrism(p, cell.Row, by);
            Objects.Remove(cell);
            into();
        }

        /// <summary>The minion m becomes what `into` puts on its cell. False when it stays.</summary>
        public virtual bool Transmute(Minion m, Action into, Source source = default)
        {
            if (!RemoveFromBoard(m, source)) return false;
            into();
            return true;
        }

        /// <summary>While the Sinistro on a Dofus shoots.</summary>
        public virtual IDisposable Shooting(int owner, int row) => null;

        /// <summary>Wraps what a spell does because m died of it.</summary>
        public virtual IDisposable DeathOf(Minion m) => null;

        /// <summary>An object goes back to a player's hand: it is not destroyed.</summary>
        public virtual void TakeBack(Cell cell) => Objects.Remove(cell);

        /// <summary>An object goes back to p's hand as a card.</summary>
        public virtual void ToHand(Cell cell, int p)
        {
            string name = Objects[cell].Name;
            TakeBack(cell);
            AddToHand(p, name);
        }

        /// <summary>While a card in hand acts.</summary>
        protected virtual IDisposable Holding(Card c) => null;
        protected virtual void CounterMoved(int p) { }
        /// <summary>While a card that lies on a Dofus acts.</summary>
        protected virtual IDisposable Haunting(int owner, int row) => null;

        /// <summary>The prisms of the other player slide to p's side of the board: into p's column where that is free, else to the
        /// last free cell before what is in the way.</summary>
        public void AttractPrisms(int p)
        {
            for (int r = 0; r < ROWS; r++)
            {
                int d = -Direction(p);
                for (int col = SummonCol(p) - d; col >= 1 && col <= 8; col -= d)                 // the nearest first
                {
                    var from = new Cell(col, r);
                    bool home = col == SummonCol(1 - p) && Prisms[1 - p][r];
                    if (!home && !(Objects[from] is GroundObject o && o.Owner != p && o.Name.EndsWith(" Prism"))) continue;
                    bool Free(int c) => !Grid.Has(c, r) && !Objects.Has(c, r) && !(c == SummonCol(p) && Prisms[p][r]);
                    int to = col;
                    while (to != SummonCol(p) && Free(to + d)) to += d;
                    if (to != col) SlidePrism(from, new Cell(to, r), 1 - p);
                }
            }
        }

        /// <summary>A prism of `owner` leaves its place for another cell of its row.</summary>
        protected virtual void SlidePrism(Cell from, Cell to, int owner)
        {
            if (from.Col == SummonCol(owner)) Prisms[owner][from.Row] = false;
            else Objects.Remove(from);
            if (to.Col == SummonCol(1 - owner)) Prisms[1 - owner][to.Row] = true;
            else Objects.Put(to, new GroundObject(PRISM_ROWS[to.Row] + " Prism", owner));
            if (Logging) Ev($"      the {PRISM_ROWS[to.Row]} Prism of row {to.Row} is attracted to {to}");
        }

        /// <summary>Put prisms back where no minion stands and nothing else lies: of one player or both, on some rows or all.</summary>
        public void RespawnPrisms(int? player = null, IEnumerable<int> rows = null)
        {
            var on = (rows ?? Enumerable.Range(0, ROWS)).ToList();
            for (int p = 0; p < 2; p++)
                if (player == null || player == p)
                    foreach (int r in on) if (!Grid.Has(SummonCol(p), r) && !Objects.Has(SummonCol(p), r)) Prisms[p][r] = true;
        }

        /// <summary>Destroy a prism of `player`'s summoning column. True when there was one. by: who does it, the active player by default.</summary>
        public virtual bool RemovePrism(int player, int row, int? by = null)
        {
            if (!Prisms[player][row]) return false;
            Prisms[player][row] = false;
            PrismGone(player, by ?? Active);
            return true;
        }
    }
}
