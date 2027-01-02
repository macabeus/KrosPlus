#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim.Live
{
    // The difference between what the client was told and the simulator, as events.
    public sealed partial class LiveGame
    {
        /// <summary>final: at the end of a message, also what may wait until then.</summary>
        void Sync(bool final = false)
        {
            if (!Started || events == null) return;
            if (final) veiled = false;
            if (back?.Event is int left)
            {
                // a minion's card is on its way: it arrives before anything else is told
                for (int p = 0; p < 2; p++) SyncPlayer(p);
                if (back != null) return;
                using (Under(left)) SyncRest(final);
            }
            else SyncRest(final);
        }

        void SyncRest(bool final)
        {
            if (turnAp >= 0) SyncGround();                    // the prisms come back before anything else
            for (int p = 0; p < 2; p++) SyncPlayer(p);
            // what lies on the ground acts, then goes
            bool acts = trodden > 0 && causes[causes.Count - 1]?.Trigger == trodden;
            if (!acts) SyncGround();
            // what a newcomer does by being there is told after what it stepped on
            bool mute = arriving != null && !arriving.Silenced;
            if (mute) arriving.Silenced = true;
            try { SyncMinions(final); }
            finally { if (mute) arriving.Silenced = false; }
            for (int p = 0; p < 2; p++) SyncDofus(p);
            if (!final) return;
            EndAbilities(char.IsLower);
            if (ActingCard == "Grave Reaper")
                foreach (var g in seen.Grave[1 - Active].Where(g => !Players[1 - Active].Discard.Contains(g.Name)).ToList())
                {
                    seen.Grave[1 - Active].Remove(g);
                    seen.Grave[Active].Add(g);
                    CardMoved(Active, g.Uid, GRAVE + 3, GRAVE, g.Name);
                }
            for (int p = 0; p < 2; p++) SyncGrave(p);
            SyncCosts();
        }

        /// <summary>A card changes place. The other side's cards are named only where everyone sees them.</summary>
        int CardMoved(int p, int uid, int from, int to, string name, bool? shown = null, int? parent = null, bool under = false)
        {
            bool show = shown ?? (p == Human || from == GRAVE || to == GRAVE || from == BOARD || to == BOARD);
            int e = Emit("CARD_MOVED", under ? parent : Parent, false, ("int1", p), ("int2", uid), ("int3", from), ("int4", to), ("int5", 0),
                 ("uint1", show && name != null ? TradingId(uid, name) : 0));
            if (to == HAND) came[uid] = e;
            int side = to == GRAVE ? p : to == GRAVE + 3 ? 1 - p : -1;
            if (side >= 0 && name != null && passing[side].Remove(name)) { seen.Grave[side].RemoveAll(g => g.Uid == uid); Banished(Banisher, side, uid, name, e); }
            return e;
        }

        /// <summary>Cards on their way through a discard pile while a Necro Drheller banishes.</summary>
        readonly List<string>[] passing = { new List<string>(), new List<string>() };
        protected override void Passes(int p, string name) { if (events != null) passing[p].Add(name); }

        /// <summary>Necro Drheller: to the discard pile first, and out of it at once.</summary>
        void Banished(Minion banisher, int side, int card, string name, int parent)
        {
            if (banisher == null) return;
            using (Because(new Cause { Instance = cardOf.TryGetValue(banisher.Uid, out int necro) ? necro : 0, Trading = Registry.IdOf(banisher.Card) }))
                CardMoved(banisher.Owner, card, banisher.Owner == side ? GRAVE : GRAVE + 3, NOWHERE, name, parent: parent, under: true);
        }

        /// <summary>The simulator's discard pile holds one more `name` than the client's graveyard.</summary>
        bool Surplus(int p, string name) => Players[p].Discard.Count(n => n == name) + passing[p].Count(n => n == name) > seen.Grave[p].Count(g => g.Name == name);

        /// <summary>The last `name` that the client still shows in p's graveyard and the simulator has just
        /// taken out of the discard pile.</summary>
        (int, string)? TakenFromGrave(int p, string name)
        {
            var held = seen.Grave[p].Where(g => g.Name == name).ToList();
            if (held.Count <= Players[p].Discard.Count(n => n == name)) return null;
            return held[held.Count - 1];
        }

        /// <summary>Cards that reach into a deck: what leaves it is not lost to a full hand.</summary>
        static readonly HashSet<string> fromDeck = new HashSet<string> { "Toxine", "Abigail" };
        string ActingCard => Registry.Plain(Registry.NameOf(causes[causes.Count - 1]?.Trading ?? 0));

        void SyncPlayer(int p)
        {
            if (p == paying) return;
            var pl = Players[p];
            if (PaysWithPile(p) != seen.PaysWithPile[p])
            {
                seen.PaysWithPile[p] = !seen.PaysWithPile[p];
                using (seen.PaysWithPile[p] ? null : Under(Emit("EFFECT_STOPPED")))
                    Emit(seen.PaysWithPile[p] ? "PROPERTY_APPLIED" : "PROPERTY_UNAPPLIED", ("int1", p), ("int2", PAYS_WITH_PILE));
            }
            if (pl.Reserve != seen.Reserve[p] && !(TurnId == 1 && p == 1))         // the client gets it on that player's turn
            {
                Emit("A_P_RESERVE_MODIFIED", ("int1", p), ("valueModification1", Change(seen.Reserve[p], pl.Reserve)));
                seen.Reserve[p] = pl.Reserve;
            }
            if (pl.Seeds != seen.Seeds[p])
            {
                Emit("SEED_RESERVE_MODIFIED", ("int1", p), ("valueModification1", Change(seen.Seeds[p], pl.Seeds)));
                seen.Seeds[p] = pl.Seeds;
            }
            if (turnAp == p && !awake) seen.Ap[p] = pl.Ap;
            else if (turnAp == p)
            {
                turnAp = -1;
                Emit("ACTION_POINTS_GAINED_FOR_TURN", Parent, true, ("int1", p), ("valueModification1", Change(apBefore, Math.Max(pl.Ap, apBefore < MAX_AP ? apBefore + 1 : MAX_AP))));
                // recorded with Cactana: what is taken at once is only in the message before
                if (pl.Ap <= apBefore && turnTold != null) turnTold["realActionPoints"] = pl.Ap;
                seen.Ap[p] = pl.Ap;
            }
            else if (pl.Ap != seen.Ap[p])
            {
                Emit(pl.Ap > seen.Ap[p] ? "ACTION_POINTS_GAINED" : "ACTION_POINTS_USED", ("int1", p), ("valueModification1", Change(seen.Ap[p], pl.Ap)));
                seen.Ap[p] = pl.Ap;
            }
            var hand = pl.Hand.Select(c => c.Uid).ToHashSet();
            var deck = pl.Deck.Select(c => c.Uid).ToHashSet();
            foreach (var (uid, name) in Enumerable.Reverse(seen.Hand[p]).Where(c => !hand.Contains(c.Uid)).ToList())
            {
                seen.Hand[p].RemoveAll(c => c.Uid == uid);
                int to = NOWHERE;
                if (deck.Contains(uid)) { seen.Deck[p].Add(uid); to = DECK; }
                else if (Surplus(p, name) && !Def(name).Token) { seen.Grave[p].Add((uid, name)); to = GRAVE; }
                if (to == NOWHERE && ActingCard == "Pocket Watch Maker") CardMoved(1 - p, uid, HAND + 3, to, name, p == Human);        // told by the one who takes it
                else CardMoved(p, uid, HAND, to, name);
            }
            foreach (int uid in seen.Deck[p].Where(u => !deck.Contains(u) && !hand.Contains(u)).ToList())
            {
                seen.Deck[p].Remove(uid);
                deckNames[p].TryGetValue(uid, out string name);
                bool lost = Surplus(p, name), burnt = pl.Hand.Count >= HAND_LIMIT && !milled.Contains(uid) && !fromDeck.Contains(ActingCard);
                if (lost) seen.Grave[p].Add((uid, name));
                void Leaves(int? parent) => CardMoved(p, uid, DECK, lost ? GRAVE : NOWHERE, name, lost ? true : (bool?)null, parent, true);
                int? looked = Parent;
                if (burnt) HandFull(p, e => Leaves(searching ? looked : e)); else Leaves(Parent);
            }
            foreach (var c in pl.Hand.ToList())
            {
                if (seen.Hand[p].Any(h => h.Uid == c.Uid)) continue;
                if (seen.Deck[p].Remove(c.Uid)) CardMoved(p, c.Uid, DECK, HAND, c.Name);
                else if (seen.Grave[p].RemoveAll(g => g.Uid == c.Uid) > 0)
                    if (ActingCard == "Drhellerstein") came[c.Uid] = CardMoved(1 - p, c.Uid, GRAVE + 3, HAND + 3, c.Name);         // told by the one who gives it back
                    else CardMoved(p, c.Uid, GRAVE, HAND, c.Name);
                else if (taken is (int, string, int) t && t.Uid == c.Uid) { taken = null; seen.Grave[1 - p].RemoveAll(g => g.Uid == c.Uid); came[c.Uid] = Taken(p, c.Uid, c.Name, t.From, HAND); }
                else Appears(p, c.Uid, HAND, c.Name);
                seen.Hand[p].Add((c.Uid, c.Name));
            }
            foreach (var c in pl.Hand)
            {
                // the turns left to play a card (a trap, the Gobbowl Ball)
                if (c.Def.Turns == 0) continue;
                int left = c.Def.Turns - c.Held;
                if (seen.Counter.TryGetValue(c.Uid, out int had) && had == left) continue;
                using (Because(new Cause { Instance = c.Uid, Trading = TradingId(c.Uid, c.Name) }))
                    if (seen.Counter.ContainsKey(c.Uid)) Emit("CARD_COUNTER_CHANGED", ("int1", c.Uid), ("int2", p), ("valueModification1", Change(had, left)));
                    else Emit("CARD_COUNTER_CREATED", came.TryGetValue(c.Uid, out int e) ? e : Parent, false, ("int1", c.Uid), ("int2", left), ("int3", 0));
                seen.Counter[c.Uid] = left;
            }
            foreach (var c in pl.Deck)
                if (!seen.Deck[p].Contains(c.Uid))
                {
                    if ((back == null || back.Uid != c.Uid) && seen.Hand[p].All(h => h.Uid != c.Uid) && seen.Grave[p].All(g => g.Uid != c.Uid) && TakenFromGrave(p, c.Name) is (int, string) own) c.Uid = own.Item1;
                    seen.Deck[p].Add(c.Uid);
                    deckNames[p][c.Uid] = c.Name;
                    if (seen.Grave[p].RemoveAll(g => g.Uid == c.Uid) > 0) CardMoved(p, c.Uid, GRAVE, DECK, c.Name);
                    else Appears(p, c.Uid, DECK, c.Name);
                }
        }

        /// <summary>A card new to a hand or a deck: made there, or the card of a minion that just left the board.</summary>
        void Appears(int p, int uid, int where, string name)
        {
            if (back != null && back.Uid == uid)
            {
                int? e = back.Event;
                back = null;
                // recorded with Arachnee Embroiderer: told of the player who had the minion
                if (toOther && where == HAND) came[uid] = CardMoved(1 - p, uid, BOARD, HAND + 3, name, parent: e, under: true);
                else CardMoved(p, uid, BOARD, where, name, parent: e, under: true);
            }
            else CardMoved(p, uid, NOWHERE, where, name);
        }

        void SyncGrave(int p)
        {
            var want = Players[p].Discard.Where(n => !Def(n).Token).ToList();
            foreach (var g in seen.Grave[p].ToList())
                if (!want.Remove(g.Name) && !passing[p].Contains(g.Name))
                {
                    seen.Grave[p].Remove(g);
                    CardMoved(p, g.Uid, GRAVE, NOWHERE, g.Name);
                }
            foreach (var name in Players[p].Discard.Distinct().Where(want.Contains).ToList())
                for (int i = want.Count(n => n == name); i > 0; i--)
                {
                    seen.Grave[p].Add((++uid, name));
                    CardMoved(p, uid, NOWHERE, GRAVE, name);
                }
        }

        /// <summary>Card costs of the human's hand only: a cost change names the card it is about.</summary>
        void SyncCosts()
        {
            foreach (var c in Players[Human].Hand)
            {
                int now = CostOf(Human, c);
                if (now != (seen.Cost.TryGetValue(c.Uid, out int had) ? had : Registry.Trading(TradingId(c.Uid, c.Name)).Cost))
                    Emit("PLAYER_CARD_COST_MODIFIED", ("int1", Human), ("int2", ++modifier), ("sint1", now), ("bool1", true), ("bool2", false),
                         ("string1", $"{{\"$type\": \"com.ankama.omg.data.CardInstanceFilter\", \"instanceId\": {c.Uid}}}"));
                seen.Cost[c.Uid] = now;
            }
        }

        // ---- the ground ----------------------------------------------------------------------

        static int PrismId(int row) => PRISM_ROWS[row] == "AP" ? 190 : PRISM_ROWS[row] == "Curse" ? 589 : 45;

        (int Object, int Instance, int Event) NewObject(int owner, int trading, Cell at)
        {
            int inst = planted > 0 && Registry.Trading(trading).Name is "Seed" or "Pile of Bones" or "Glyph" or "Bomb" ? planted : ++uid, obj = ++uid;
            if (inst == planted) planted = 0;
            int e = Emit("NEW_A_O_E", ("int1", obj), ("int2", owner), ("int3", inst), ("uint1", trading), ("cellCoord1", At(at)));
            laid[obj] = e;
            if (Registry.Trading(trading).Name == "Bush") Emit("PROPERTY_APPLIED", ("int1", obj), ("int2", 19));
            return (obj, inst, e);
        }

        /// <summary>An object of the ground, or a minion that does not die, goes: the server names no triggerer then.</summary>
        int Removed(int? parent, params (string, object)[] fields)
        {
            var cause = causes[causes.Count - 1];
            using (Because(cause == null ? null : new Cause { Instance = cause.Instance, Trading = cause.Trading }))
                return Emit("FIGHT_OBJECT_REMOVED", parent, false, fields);
        }

        /// <summary>killed: the client plays the destruction of the object, otherwise it is taken back.</summary>
        bool seeding;                                    // a Seed came or went: the Kolo Kolkos answer
        void Seeded(int e, string what)
        {
            if (what != "Seed") return;
            seeding = true;
            using (Under(e)) foreach (var m in Minions.ToList()) if (m.Card == "Kolo Kolko" && !Held(m) && !m.Silenced && m.Life > 0 && seen.Minion(m.Uid) is SeenMinion s && !s.Fresh) SyncRange(m, s);
            seeding = false;
        }

        void ObjectGone(int owner, int obj, int inst, int trading, bool killed)
        {
            string name = Registry.Trading(trading).Name;
            var fields = new List<(string, object)> { ("int1", obj), ("bool1", killed) };
            if (killed && (name == "Glyph" || name == "Seed")) fields.Add(("triggerer", obj));       // as recorded
            int e = Removed(Parent, fields.ToArray());
            Emit("CARD_MOVED", e, false, ("int1", owner), ("int2", inst), ("int3", BOARD), ("int4", NOWHERE), ("int5", 0), ("uint1", trading));
            lastGone = e;
            Seeded(e, name);
        }

        /// <summary>One more of the same on the same cell takes the place of the old one (recorded: Melita on a Glyph).</summary>
        public override bool PlaceObject(Cell cell, string name, int owner)
        {
            if (events != null && Objects.Has(cell)) Sync();
            var old = events != null && Objects.Has(cell) ? seen.Object(cell) : null;
            if (!base.PlaceObject(cell, name, owner)) return false;
            if (old != null) { old.Replaced = true; Sync(); }
            return true;
        }

        /// <summary>What went and what came. As recorded: what a card destroys is destroyed, what something else is laid on is
        /// taken away under the new object.</summary>
        void SyncGround()
        {
            var gone = new List<(Cell At, int Owner, int Object, int Instance, int Trading)>();
            for (int p = 0; p < 2; p++)
                for (int r = 0; r < ROWS; r++)
                {
                    bool known = seen.Prisms.TryGetValue((p, r), out var at);
                    if (Prisms[p][r] && !known)
                    {
                        var made = NewObject(p, PrismId(r), new Cell(SummonCol(p), r));
                        seen.Prisms[(p, r)] = (made.Object, made.Instance);
                    }
                    else if (known && !Prisms[p][r])
                    {
                        seen.Prisms.Remove((p, r));
                        gone.Add((new Cell(SummonCol(p), r), p, at.Object, at.Instance, PrismId(r)));
                    }
                }
            foreach (var o in seen.Objects.ToList())
            {
                if (o.Object == trodden) continue;
                var now = Objects[o.At] ?? (lifted.Object != null && lifted.At == o.At ? lifted.Object : null);
                if (now != null && now.Name == o.Name && now.Owner == o.Owner && !o.Replaced) continue;
                seen.Objects.Remove(o);
                gone.Add((o.At, o.Owner, o.Object, o.Instance, Registry.IdOf(o.Name)));
            }
            foreach (var x in gone.Where(x => !Objects.Has(x.At))) ObjectGone(x.Owner, x.Object, x.Instance, x.Trading, !takingBack);
            foreach (var (at, o) in Objects.Items())
            {
                if (seen.Object(at) != null) continue;
                var (obj, inst, e) = NewObject(o.Owner, Registry.IdOf(o.Name), at);
                seen.Objects.Add(new SeenObject { At = at, Object = obj, Instance = inst, Name = o.Name, Owner = o.Owner });
                Seeded(e, o.Name);
                foreach (var x in gone.Where(x => x.At == at)) using (Under(e)) ObjectGone(x.Owner, x.Object, x.Instance, x.Trading, false);
            }
            // the Seeds of a Dogwood Soldier's player hurt more: the client shows it on each of them
            var dulled = new List<SeenObject>();
            foreach (var o in seen.Objects)
            {
                if (o.Name != "Seed" || InPlay("sharp_seeds", o.Owner) == o.Sharp) continue;
                o.Sharp = !o.Sharp;
                if (o.Sharp) Emit("DAMAGE_GAINED", ("triggerer", o.Object), ("int1", o.Object), ("valueModification1", Change(0, 1)));
                else dulled.Add(o);
            }
            if (dulled.Count == 0) return;
            using (Under(Emit("EFFECT_STOPPED")))
                foreach (var o in dulled) Emit("DAMAGE_GAINED", ("int1", o.Object), ("valueModification1", Change(0, 0)));
        }

        bool takingBack;

        /// <summary>The same card goes from the board to the hand.</summary>
        public override void ToHand(Cell cell, int p)
        {
            if (events != null) Sync();
            if (events == null || Players[p].Hand.Count >= HAND_LIMIT || !(seen.Object(cell) is SeenObject o)) { base.ToHand(cell, p); return; }
            seen.Objects.Remove(o);
            Objects.Remove(cell);
            int e = Removed(Parent, ("int1", o.Object), ("bool1", false));
            CardMoved(p, o.Instance, BOARD, HAND, o.Name, parent: e, under: true);
            var c = NewCard(o.Name);
            c.Uid = o.Instance;
            c.Shown = true;
            Players[p].Hand.Add(c);
            seen.Hand[p].Add((c.Uid, c.Name));
            c.Def.OnAddToHand?.Invoke(this, p, c);
            Sync();
        }

        public override void TakeBack(Cell cell)
        {
            if (events == null) { base.TakeBack(cell); return; }
            Sync();
            takingBack = true;
            try { base.TakeBack(cell); Sync(); }
            finally { takingBack = false; }
        }

        public override void Transmute(Cell cell, Action into, int? by = null)
        {
            if (events == null) { base.Transmute(cell, into, by); return; }
            Sync();
            (int Owner, int Object, int Instance, int Trading) x = default;
            for (int p = 0; p < 2; p++)
                if (cell.Col == SummonCol(p) && seen.Prisms.TryGetValue((p, cell.Row), out var prism))
                {
                    seen.Prisms.Remove((p, cell.Row));
                    x = (p, prism.Object, prism.Instance, PrismId(cell.Row));
                }
            if (seen.Object(cell) is SeenObject o)
            {
                seen.Objects.Remove(o);
                x = (o.Owner, o.Object, o.Instance, Registry.IdOf(o.Name));
            }
            if (x.Object == 0) { base.Transmute(cell, into, by); return; }
            using (Under(Emit("FIGHT_OBJECT_TRANSFORMED", ("int1", x.Object))))
            {
                ObjectGone(x.Owner, x.Object, x.Instance, x.Trading, false);
                base.Transmute(cell, into, by);
                Sync();
            }
        }

        protected override IDisposable Holding(Card c) => events == null ? null : Because(new Cause { Instance = c.Uid, Trading = TradingId(c.Uid, c.Name) });
        protected override void CounterMoved(int p) => Sync();
        protected override IDisposable Haunting(int owner, int row)
        {
            int card = events == null ? 0 : seen.Dofus[owner][Dofus[owner][row].Home].NecroCard;
            return card == 0 ? null : Because(new Cause { Instance = card, Trading = TradingId(card, NECRO) });
        }

        // ---- minions -------------------------------------------------------------------------

        static CardDef MinionCard(SeenMinion s) => Registry.Known(s.Card) ? Registry.Get(s.Card) : null;

        /// <summary>The client's minion leaves the board.</summary>
        int Gone(int uid, bool killed, bool banished = false)
        {
            var s = seen.Minion(uid);
            if (s.Abilities == null && killed && MinionCard(s) is CardDef d)
            {
                // it dies of what it stepped on
                s.Abilities = new List<(int, char)>();
                foreach (char k in Abilities.Of(TradingId(s.CardUid, s.Card), d)) ShowAbility(s, k, born.TryGetValue(uid, out int entry) ? entry : Parent);
            }
            seen.Minions.Remove(s);
            int? parent = killed && hurt.TryGetValue(uid, out int h) ? h : Parent;
            int e = this.gone[uid] = killed ? Emit("FIGHT_OBJECT_REMOVED", parent, false, ("int1", uid), ("bool1", true)) : Removed(parent, ("int1", uid), ("bool1", false));
            if (back != null && back.Uid == s.CardUid)
            {
                using (Under(e)) if (s.Guards != 0) Unguard(s);
                Unshield(s, e);
                back.Event = e;
                return e;
            }
            bool grave = killed && !banished && !Def(s.Card).Token;
            var banisher = killed && banished && !Def(s.Card).Token && !Def(s.Card).Keywords.Contains("necro") ? Banisher : null;
            rested[uid] = CardMoved(s.Owner, s.CardUid, BOARD, grave || banisher != null ? GRAVE : NOWHERE, s.Card, parent: e, under: true);
            if (banisher != null)
            {
                int card = s.CardUid, at = rested[uid];
                void Out() => Banished(banisher, s.Owner, card, s.Card, at);
                if (answersOwnDeath) outOfPile = Out; else Out();                // recorded (Stubbyob Chopper): its own DEATH first
            }
            if (grave) seen.Grave[s.Owner].Add((s.CardUid, s.Card));
            restedCard = (s.CardUid, rested[uid]);
            Unshield(s, e);
            if (s.Buried) using (Under(Emit("EFFECT_STOPPED", e, false))) Emit("PERSISTENT_FX", ("int1", uid), ("int2", 4), ("int3", 0), ("bool1", false), ("bool2", false));
            using (Under(e)) foreach (var g in seen.Minions.Append(s).Where(g => g.Guards != 0 && (g == s || g.Guards == uid)).ToList()) Unguard(g);
            foreach (int n in s.Props.Where(n => ofPlayers.Contains(n) && !seen.Minions.Any(o => o.Props.Contains(n)))) Property("PROPERTY_UNAPPLIED", e, uid, n);
            for (int r = 0; r < ROWS; r++)
                if (Dofus[s.Owner][r] is Dofus tied && !tied.Destroyed && seen.Dofus[s.Owner][tied.Home].Tied == uid)
                {
                    seen.Dofus[s.Owner][tied.Home].Tied = 0;
                    using (Under(Emit("EFFECT_STOPPED", e, false))) Emit("DAMAGE_REFLECTION_REGISTRATION", ("triggerer", uid), ("int1", DofusId(s.Owner, r)), ("int2", uid));
                }
            if (s.Card == "Zorine" && s.Abilities?.Count > 0 && !s.Props.Contains(FIRST_STRIKE) && Minions.Count(o => o.Owner == s.Owner && o.Uid != uid && o.Life > 0) < Minions.Count(o => o.Owner != s.Owner && o.Life > 0))
                Emit("PROPERTY_APPLIED", e, false, ("int1", uid), ("int2", FIRST_STRIKE));           // as recorded: it counts once more without itself
            if (!grave && banisher == null && killed && !Def(s.Card).Token) Emit("BANISHED_CARD_EVENT", parent, false, ("int1", s.Owner), ("int2", s.CardUid));
            if (s.Card == "Ambushing Impaler" && killed && s.Abilities?.Count > 0)
            {
                // as recorded: it counts once more without itself
                int with = Minions.Count(o => o.Owner == s.Owner && o.Uid != uid && o.Life > 0), against = Minions.Count(o => o.Owner != s.Owner && o.Life > 0);
                if (against > with && against <= with + 1)
                    using (Under(e))
                    {
                        var struck = Minions.Where(o => o.Owner != s.Owner && o.Life > 0 && seen.Minion(o.Uid) != null).Select(o => seen.Minion(o.Uid)).ToList();
                        foreach (var o in struck) Lasting("HIT_BOOSTED", o.Uid, o.Boost, o.Boost + 1);
                        using (Under(Emit("EFFECT_STOPPED"))) foreach (var o in struck) Emit("HIT_BOOSTED", ("int1", o.Uid), ("valueModification1", Change(o.Boost, o.Boost)));
                    }
            }
            return e;
        }

        void NewMinion(Minion m)
        {
            Card from = played != null && (played.Name == m.Card || played.Name == m.Asked) ? played : null;
            if (from != null) played = null;
            bool two = from == null && mergedCard != 0 && transformed.ContainsKey(m.Cell);
            int uid = from != null ? from.Uid : two ? mergedCard : ++this.uid;
            cardOf[m.Uid] = uid;
            int trading = TradingId(uid, m.Card);
            var printed = Registry.Trading(trading);
            int? parent = Parent;
            (int, int, int) asked_ = default;
            if (transformed.TryGetValue(m.Cell, out int t)) { parent = t; transformed.Remove(m.Cell); }
            if (m.Asked != null)
            {
                // it comes, and becomes what replaces it
                int wanted = Registry.IdOf(m.Asked), first = ++this.uid;
                int came = Emit("NEW_SUMMON", parent, from != null, ("int1", first), ("int2", m.Owner), ("int3", uid), ("uint1", wanted), ("cellCoord1", At(m.Cell)), ("bool1", m.EnteredTurn >= TurnId), ("bool2", false));
                last[m.Uid] = born[m.Uid] = asked[m.Uid] = came;
                asked_ = (first, came, uid);
                cardOf[m.Uid] = uid = ++this.uid;
            }
            int e = m.Asked != null ? born[m.Uid] : last[m.Uid] = born[m.Uid] = Emit("NEW_SUMMON", parent, from != null, ("int1", m.Uid), ("int2", m.Owner), ("int3", uid), ("uint1", trading),
                                       ("cellCoord1", At(m.Cell)), ("bool1", m.EnteredTurn >= TurnId), ("bool2", false));
            seen.Minions.Add(new SeenMinion
            {
                Uid = m.Uid, Card = m.Card, CardUid = uid, Owner = m.Owner, At = m.Cell, Range = 1, Fresh = true, First = asked_, Entered = m.EnteredTurn,
                Attack = two ? m.Attack : printed.Attack, Life = two ? m.Life : Math.Max(1, printed.Life), Mp = two ? m.Mp : printed.Mp,
            });
            if (massing && firstBorn == 0) firstBorn = e;
            if (from == null) return;
            if (m.Def.ActsFirst || lifted.Object != null) actsFirst = m.Uid;
            if (m.Def.Keywords.Contains("rallying")) running = m.Uid;
            parents.Add(e);                                  // until the card is resolved
            causes[causes.Count - 1] = new Cause { Instance = uid, Trading = trading, Trigger = m.Uid };
        }

        /// <summary>Cards with a property of the game that only they have.</summary>
        static readonly Dictionary<string, int> ownProperty = new Dictionary<string, int> { ["Atcham"] = 11, ["Dark Vlad"] = 26, ["Stubbyob Hammerer"] = 33, ["Full Moon"] = 40 };

        /// <summary>It came as what was asked for, took what lay there, and now becomes what replaces it.</summary>
        void Become(Minion m, SeenMinion s)
        {
            if (s.First.Object == 0) return;
            var (first, came, card) = s.First;
            s.First = default;
            int into = Emit("FIGHT_OBJECT_TRANSFORMED", came, false, ("int1", first));
            int off = Emit("FIGHT_OBJECT_REMOVED", into, false, ("int1", first), ("bool1", false));
            CardMoved(m.Owner, card, BOARD, NOWHERE, m.Asked, parent: off, under: true);
            int e = Emit("NEW_SUMMON", into, false, ("int1", m.Uid), ("int2", m.Owner), ("int3", s.CardUid), ("uint1", TradingId(s.CardUid, m.Card)),
                         ("cellCoord1", At(m.Cell)), ("bool1", m.EnteredTurn >= TurnId), ("bool2", false));
            for (int i = 1; i < parents.Count; i++) if (parents[i] == came) parents[i] = e;
            last[m.Uid] = born[m.Uid] = e;
        }

        HashSet<int> PropertiesOf(Minion m)
        {
            var ids = properties.Where(x => HasKw(m, x.Keyword)).Select(x => x.Id).ToHashSet();
            if (IsWall(m)) ids.Add(WALL);
            if (m.Counters.On("stun") || dozing.Contains(m.Uid)) ids.Add(STUNNED);
            if (!m.Silenced && ownProperty.TryGetValue(Registry.Plain(m.Card), out int own)) ids.Add(own);
            return ids;
        }

        static readonly Dictionary<char, string> icons = new Dictionary<char, string>
            { ['S'] = "ON_SOMETHING", ['D'] = "ON_DEATH", ['H'] = "ON_HIT", ['B'] = "ON_DEATH_BLOW", ['W'] = "WHEN_WOUNDED" };

        void ShowAbilities(Minion m, SeenMinion s)
        {
            s.Abilities = new List<(int, char)>();
            if (m.Silenced) return;
            int? under = born.TryGetValue(m.Uid, out int e) ? e : Parent;
            // recorded: what it does to the Tofu it sacrifices is shown on that one
            if (m.Card == "Mutant Tofu" && onto != 0 && s.CardUid == resolving && seen.Minion(onto) is SeenMinion prey) { for (int i = 0; i < 3; i++) ShowAbility(prey, 'S', under); return; }
            // recorded: what it takes the movement of is shown on that enemy
            bool copies = m.Card == "Eleanor" && s.CardUid == resolving;
            if (!copies) foreach (char k in Abilities.Of(TradingId(s.CardUid, m.Card), m.Def)) ShowAbility(s, k, under);
            if (joining && s.CardUid == resolving && !s.Abilities.Any(a => char.ToUpper(a.Item2) == 'S')) ShowAbility(s, 'S', under);           // recorded: what it merges for
            if (copies && FirstEnemyAhead(m).Minion is Minion ahead && seen.Minion(ahead.Uid) is SeenMinion copied) ShowAbility(copied, 's', under);
            if (m.Card == "Joris#2") Shield(s, under);
        }

        // The spells in the hand of the other player show less damage while Joris is there (recorded).
        const string SPELLS = "{\"$type\":\"com.ankama.omg.data.NegateCardsFilter\",\"filter\":{\"$type\":\"com.ankama.omg.data.SummonCardsFilter\"}}";
        void Shield(SeenMinion s, int? under)
        {
            s.Shields = ++ability;
            Emit("PLAYER_DAMAGES_BOOST", under, false, ("int1", 1 - s.Owner), ("int2", s.Shields), ("sint1", -2), ("string1", SPELLS));
        }
        void Unshield(SeenMinion s, int? under)
        {
            if (s.Shields == 0) return;
            using (Under(Emit("EFFECT_STOPPED", under, false))) Emit("PLAYER_DAMAGES_BOOST", ("int1", 1 - s.Owner), ("int2", s.Shields), ("string1", SPELLS));
            s.Shields = 0;
        }

        void ShowAbility(SeenMinion s, char k, int? under)
        {
            s.Abilities.Add((++ability, k));
            Emit("NEW_TRIGGERABLE_CAPACITY", under, true, ("int1", s.Uid), ("int2", ability), ("triggerableCapacityType1", icons[char.ToUpperInvariant(k)]));
        }

        /// <summary>Icons go: those of what a card does when it comes once that is done, all of them with a silence.</summary>
        void EndAbilities(Func<char, bool> which, int only = 0, int most = 9)
        {
            if (Winner != null) return;           // nothing more is told of them once the match is decided
            foreach (var s in seen.Minions.Where(s => s.Abilities != null && (only == 0 || s.Uid == only)).ToList())
            {
                var over = s.Abilities.Where(a => which(a.Kind)).Take(most).ToList();
                foreach (var (id, _) in over)
                    Emit("TRIGGERABLE_CAPACITY_ENDED", most < 9 ? Parent : which('s') != which('S') && born.TryGetValue(s.Uid, out int e) ? e : Parent, true, ("int1", s.Uid), ("int2", id));
                s.Abilities.RemoveAll(over.Contains);
            }
        }

        const int FIRST_STRIKE = 3, NECRO_MINION = 41, RALLYING = 38;
        /// <summary>What hurts instead of healing, and prisms without effect: of both players, not of the minion that brings it (recorded).</summary>
        static readonly HashSet<int> ofPlayers = new HashSet<int> { 14, 35 };

        /// <summary>Cards that give armor before attack; the others give attack first (recorded).</summary>
        static readonly HashSet<string> armorBefore = new HashSet<string> { "Chafer Bow Meow", "Serval Bow Meow", "Pile of Bones", "Offended Oracle", "Chafer Halberdier" };

        void SyncMinions(bool final)
        {
            foreach (var m in Minions.ToList())
            {
                var s = seen.Minion(m.Uid);
                if (s == null || s.At != m.Cell)
                    foreach (var o in seen.Minions.ToList())              // its cell is free in the simulator
                        if (o.At == m.Cell && MinionByUid(o.Uid) == null) Gone(o.Uid, true);
                if (s == null) NewMinion(m);
                else if (s.At != m.Cell)
                {
                    // one charge that several deaths add to is one move; a hit told after the move brings another (recorded: Chestnut Bow Meow)
                    int why = causes[causes.Count - 1]?.Trading ?? 0;
                    if (move == "RUN" && (ActingCard is "Chorizo the Chump" or "Chestnut Bow Meow") && run.Uid == m.Uid && run.Why == why && run.Moves == moves && s.At.Row == m.Row
                        && (ActingCard != "Chestnut Bow Meow" || Parent < (int)run.Event["id"]))
                    {
                        run.Event["cellCoord2"] = At(m.Cell);
                        s.At = m.Cell;
                        continue;
                    }
                    last[m.Uid] = Emit("FIGHT_OBJECT_MOVED", ("int1", m.Uid), ("cellCoord1", At(s.At)), ("cellCoord2", At(m.Cell)), ("movementType1", move == "SLIDE" && causes[causes.Count - 1] is Cause by && teleports.Contains(Registry.Plain(Registry.NameOf(by.Trading)) ?? "") ? "TELEPORT" : move));
                    run = (m.Uid, why, moves, (Dictionary<string, object>)events[events.Count - 1]);
                    s.At = m.Cell;
                }
            }
            if (final) foreach (var s in seen.Minions.Where(s => MinionByUid(s.Uid) == null).ToList()) Gone(s.Uid, false);
            turned = 0;
            foreach (var m in Minions.ToList()) SyncLife(m, seen.Minion(m.Uid));
            if (turned != 0 && !massing) using (Under(turned)) SyncValues();
            if (arriving == null) foreach (var m in Minions.ToList()) if (!Held(m) && seen.Minion(m.Uid) is SeenMinion fresh && fresh.Abilities == null) ShowAbilities(m, fresh);
            if (arriving != null && seen.Minion(arriving.Uid) is SeenMinion newcomer) { if (newcomer.First.Object != 0) FirstLent(arriving, newcomer); else SyncLent(arriving, newcomer); }
            // what the oldest counts first
            int full = limit;
            if (massing) return;                             // told once all have come
            foreach (int next in Waiting())
            {
                limit = Math.Min(full, next + 1);
                SyncValues();
            }
            limit = full;
            SyncValues();
            foreach (var m in Minions.ToList())
                if (m.Life > 0 && !Held(m) && seen.Minion(m.Uid) is SeenMinion s)
                {
                    using (Under(s.Fresh ? Entry(m.Uid) : Parent)) SyncState(m, s);
                    if (s.Fresh && s.CardUid != resolving) EndAbilities(char.IsLower, m.Uid);
                    s.Fresh = false;
                }
        }

        /// <summary>The event of its entry, if it came in this message.</summary>
        int? Entry(int minion) => born.TryGetValue(minion, out int e) ? e : Parent;

        /// <summary>Not told more about for now than that it is there.</summary>
        bool Held(Minion m) => m == arriving || seen.Minion(m.Uid) is SeenMinion f && f.First.Object != 0 || massing && seen.Minion(m.Uid)?.Fresh == true;

        /// <summary>The ages of the minions that count anew, if there are several.</summary>
        List<int> Waiting()
        {
            var ages = new HashSet<int>();
            foreach (var m in Minions)
            {
                if (m.Life <= 0 || !(seen.Minion(m.Uid) is SeenMinion s)) continue;
                if (m.Counters.Int("standing") != s.Standing) ages.Add(Age(m.Uid));
                foreach (var key in shared)
                {
                    var now = AuraShares(m, key, false);
                    foreach (int by in now.Keys.Concat(s.Shares.Keys.Where(k => k.Item2 == key).Select(k => k.Item1)).Distinct())
                        if (by != 0 && (now.TryGetValue(by, out int v) ? v : 0) != (s.Shares.TryGetValue((by, key), out int had) ? had : 0)) ages.Add(Age(by));
                }
            }
            return ages.Count < 2 ? new List<int>() : ages.Where(a => a < limit).OrderBy(a => a).ToList();
        }

        /// <summary>The keywords that others give a newcomer.</summary>
        void FirstLent(Minion m, SeenMinion f)
        {
            if (f.First.Object == 0 || !firstTold.Add(m.Uid)) return;
            var card = Registry.Trading(Registry.IdOf(m.Asked));
            int Lent(Stat key) => AuraShares(m, key, true).Where(x => x.Key != 0 && x.Key != m.Uid).Sum(x => x.Value);
            int attack = Lent(Stat.Attack), mp = Lent(Stat.Mp);
            if (attack != 0) Emit("ATTACK_GAINED", f.First.Event, false, ("int1", f.First.Object), ("valueModification1", Change(card.Attack, Math.Max(0, card.Attack + attack))));
            if (mp != 0) Emit("MOVEMENT_POINT_BOOST", f.First.Event, false, ("int1", f.First.Object), ("valueModification1", Change(card.Mp, Math.Max(0, card.Mp + mp))));
        }

        void Property(string type, int? parent, int uid, int id)
        {
            if (!ofPlayers.Contains(id)) { Emit(type, parent, false, ("int1", uid), ("int2", id)); return; }
            for (int p = 0; p < 2; p++) Emit(type, parent, false, ("int1", p), ("int2", id));
        }

        void SyncLent(Minion m, SeenMinion s)
        {
            if (stepping || massing || m.Asked != null) return;
            foreach (var (word, id) in properties)
                if (!s.Props.Contains(id) && Lenders(m, word).Any(o => Age(o.Uid) < limit))
                {
                    s.Props.Add(id);
                    Property("PROPERTY_APPLIED", Entry(m.Uid), m.Uid, id);
                }
        }

        readonly Dictionary<int, int> hardBlow = new Dictionary<int, int>();
        readonly HashSet<int> heroines = new HashSet<int>();
        void SyncValues()
        {
            if (Phase == "over") return;                      // recorded: what changes with the last blow is not told
            foreach (var m in Minions) if (Registry.Plain(m.Def.Name) == "Stridulous Heroine") heroines.Add(m.Uid);
            // One kind of change after the other, over all minions: the client plays neighbours of one kind
            // together (Sylvan Power).
            void Armors() => Each(1, m => ShownArmor(m, seen.Minion(m.Uid)), (s, v) => { int had = s.Armor; s.Armor = v; return had; }, "ARMOR_GAINED");
            bool armorFirst = causes[causes.Count - 1] is Cause c && armorBefore.Contains(Registry.NameOf(c.Trading) ?? "");
            if (armorFirst || hushing) Armors();
            if (arriving == null || recounting)
                foreach (var m in Minions.ToList())               // before what it gives the others (Goultard the Barbarian)
                    if (m.Life > 0 && !Held(m) && seen.Minion(m.Uid) is SeenMinion fast && (recounting ? m != arriving && m.Card == "Zorine" : fast.Fresh || m.Def.SelfAura != null || m.Silenced) && !woundOf.ContainsKey(m.Uid) && !alone.Contains(m.Uid) && (fast.Fresh || m.Silenced || m.Card != "Kolo Kolko") && fast.Props.Contains(FIRST_STRIKE) != PropertiesOf(m).Contains(FIRST_STRIKE))
                    {
                        bool gets = !fast.Props.Contains(FIRST_STRIKE);
                        Emit(gets ? "PROPERTY_APPLIED" : "PROPERTY_UNAPPLIED", fast.Fresh ? Entry(m.Uid) : Parent, false, ("int1", m.Uid), ("int2", FIRST_STRIKE));
                        if (gets) fast.Props.Add(FIRST_STRIKE); else fast.Props.Remove(FIRST_STRIKE);
                    }
            foreach (var m in Minions.ToList())
                if (m.Life > 0 && !Held(m) && m.Range > 1 && seen.Minion(m.Uid) is SeenMinion far && far.Fresh && far.Range == 1)
                {
                    if (m.Uid != running && !far.Props.Contains(NECRO_MINION) && PropertiesOf(m).Contains(NECRO_MINION))
                    {
                        Emit("PROPERTY_APPLIED", Entry(m.Uid), false, ("int1", m.Uid), ("int2", NECRO_MINION));
                        far.Props.Add(NECRO_MINION);
                    }
                    Emit("SHOOTER_RANGE", Entry(m.Uid), false, ("int1", m.Uid), ("bool1", true), ("valueModification1", Change(1, 1)), ("valueModification2", Change(m.Range, m.Range)));
                    far.Range = m.Range;
                }
            // what was asked for gets its share before it becomes something else
            foreach (var m in Minions.ToList()) if (seen.Minion(m.Uid) is SeenMinion f) FirstLent(m, f);
            // a Stridulous Heroine gives range before attack
            foreach (var m in Minions.ToList())
                if (m.Life > 0 && !Held(m) && seen.Minion(m.Uid) is SeenMinion shoots && !shoots.Fresh)
                {
                    giver = 0;
                    int range = Math.Max(1, m.Range + Share(m, shoots, Stat.Range));
                    if (range != shoots.Range && giver != 0 && heroines.Contains(giver))
                    {
                        Emit("SHOOTER_RANGE", born.TryGetValue(giver, out int came) ? came : Parent, false, ("int1", m.Uid), ("bool1", range > 1), ("valueModification1", Change(1, 1)),
                             ("valueModification2", Change(shoots.Range > 1 && range > 1 ? shoots.Range : range, range)));
                        shoots.Range = range;
                    }
                }
            foreach (var m in Minions)
                if (m.Joined != null && m.Life > 0 && !Held(m) && seen.Minion(m.Uid) is SeenMinion turned && !turned.Joined)
                {
                    // the families it gets, then those it loses; what others give it as one of them comes under that
                    turned.Joined = true;
                    int? came = turned.Fresh ? Entry(m.Uid) : Parent;
                    foreach (string tag in m.Joined.Where(Families.ContainsKey).OrderBy(t => Families[t]))
                        if (!m.Def.Tags.Contains(tag)) joinedAt[m.Uid] = Emit("SUMMON_FAMILIES_MODIFIED", came, false, ("int1", m.Uid), ("int2", Families[tag]), ("bool1", true));
                    foreach (string tag in m.Def.Tags.Where(Families.ContainsKey).OrderBy(t => Families[t]))
                        if (!m.Joined.Contains(tag)) joinedAt[m.Uid] = Emit("SUMMON_FAMILIES_MODIFIED", came, false, ("int1", m.Uid), ("int2", Families[tag]), ("bool1", false));
                }
            void Mps() => Each(2, m => ShownMp(m, seen.Minion(m.Uid)), (s, v) => { int had = s.Mp; s.Mp = v; return had; }, "MOVEMENT_POINT_BOOST");
            if (causes[causes.Count - 1] is Cause tofu && Registry.NameOf(tofu.Trading) is "Tofukaz" or "Gobball War Chief") Mps();
            Each(0, m => Math.Max(0, m.Attack + Share(m, seen.Minion(m.Uid), Stat.Attack)), (s, v) => { int had = s.Attack; s.Attack = v; return had; }, "ATTACK_GAINED");
            Armors();
            Mps();
            foreach (var m in Minions.ToList())
                if (m.Life > 0 && !Held(m) && seen.Minion(m.Uid) is SeenMinion hard)
                {
                    // as recorded: what goes with the one who gave it is not told
                    int had = hard.Shares.Where(x => x.Key.Item2 == Stat.Resistance).Sum(x => x.Value), now = Share(m, hard, Stat.Resistance);
                    if (now < had) hard.Resistance -= had - now;
                    if (hushing && m.Resistance + now < hard.Resistance)
                    {
                        hard.Resistance = m.Resistance + now;
                        if (m.Uid == hushed) Emit("RESISTANCE", ("int1", m.Uid), ("valueModification1", Change(hard.Resistance, hard.Resistance)));      // recorded: what is left, with no change
                    }
                    if (now > had && released && giver == m.Uid && woundOf.TryGetValue(m.Uid, out int blow) && blow != 0) hardBlow[m.Uid] = blow;
                }
            Each(3, m => m.Resistance + Share(m, seen.Minion(m.Uid), Stat.Resistance), (s, v) => { int had = s.Resistance; s.Resistance = v; return had; }, "RESISTANCE");
            foreach (var m in hushing ? Minions.OrderBy(o => o.Uid == hushed ? 0 : 1).ToList() : Minions.ToList())
                if (m.Life > 0 && !Held(m) && seen.Minion(m.Uid) is SeenMinion s)
                    using (Under(s.Fresh ? Entry(m.Uid) : Parent)) SyncRange(m, s);
        }

        static int Poisons(Minion m) => (m.Counters.Str("attached") ?? "").Split(',').Count(n => n == "Gangreed");
        /// <summary>The minion m is the bodyguard of, 0: none.</summary>
        int Guarded(Minion m) => m.OnBoard && !m.Silenced && MinionByUid(m.Counters.Int("guards")) is Minion o && o.Alive ? o.Uid : 0;

        void SyncState(Minion m, SeenMinion s)
        {
            int boost = m.Counters.Int("vulnerability") + Share(m, s, Stat.Vulnerability), poison = Poisons(m), guards = Guarded(m);
            Lasting("HIT_BOOSTED", m.Uid, s.Boost, boost);
            Lasting("MOVEMENT_POISON", m.Uid, s.Poison, poison);
            if (guards == 0 && s.Guards != 0) Unguard(s);
            else if (guards != s.Guards) Emit("DAMAGE_REFLECTION_REGISTRATION", ("int1", guards), ("int2", m.Uid));
            // it may walk this turn after all, or no longer
            if (m.EnteredTurn >= TurnId && s.Entered < TurnId) { if (resolving != 0 || Registry.Plain(m.Card) != "Loony Strich") Emit("ADD_SUMMONING_SICKNESS", ("int1", m.Uid)); }
            else if (m.EnteredTurn < TurnId && s.Entered >= TurnId) Emit("PROPERTY_APPLIED", ("int1", m.Uid), ("int2", 39));
            (s.Boost, s.Poison, s.Guards, s.Entered) = (boost, poison, guards, m.EnteredTurn);
        }

        /// <summary>What minions give themselves, told as soon as another becomes something else (recorded: Glai, Elite Scout).</summary>
        void SyncOwn()
        {
            foreach (var m in Minions.ToList())
            {
                if (m.Def.SelfAura == null || m.Life <= 0 || !(seen.Minion(m.Uid) is SeenMinion s) || s.First.Object != 0) continue;
                int Changed(Stat key)
                {
                    int now = AuraShares(m, key, true).TryGetValue(m.Uid, out int v) ? v : 0, had = s.Shares.TryGetValue((m.Uid, key), out int w) ? w : 0;
                    s.Shares[(m.Uid, key)] = now;
                    return now - had;
                }
                int attack = Changed(Stat.Attack), mp = Changed(Stat.Mp), range = Changed(Stat.Range);
                if (attack != 0) Emit("ATTACK_GAINED", ("int1", m.Uid), ("valueModification1", Change(s.Attack, s.Attack += attack)));
                if (mp != 0) Emit("MOVEMENT_POINT_BOOST", ("int1", m.Uid), ("valueModification1", Change(s.Mp, s.Mp += mp)));
                if (range != 0) Emit("SHOOTER_RANGE", ("int1", m.Uid), ("bool1", s.Range + range > 1), ("valueModification1", Change(1, 1)), ("valueModification2", Change(s.Range > 1 && s.Range + range > 1 ? s.Range : s.Range + range, s.Range += range)));
            }
        }

        /// <summary>An effect that lasts begins, or stops.</summary>
        void Lasting(string type, int obj, int had, int now)
        {
            if (now > had) Emit(type, ("int1", obj), ("valueModification1", Change(had, now)));
            else if (now < had) using (Under(Emit("EFFECT_STOPPED"))) Emit(type, ("int1", obj), ("valueModification1", Change(now, now)));
        }

        /// <summary>A bodyguard no longer protects, or nobody is left to protect.</summary>
        void Unguard(SeenMinion guard)
        {
            using (Under(Emit("EFFECT_STOPPED"))) Emit("DAMAGE_REFLECTION_REGISTRATION", ("triggerer", guard.Uid), ("int1", guard.Guards), ("int2", guard.Uid));
            guard.Guards = 0;        }

        /// <summary>What others lend a wall counts only if they were there when it came (recorded).</summary>
        int ShownMp(Minion m, SeenMinion s)
        {
            int lent = Share(m, s, Stat.Mp);
            if (IsWall(m)) s.LentMp = lent = s.Fresh ? lent : Math.Min(s.LentMp, lent);
            return Math.Max(0, m.Mp + lent + s.LessMp);
        }

        /// <summary>Armor that ends with one that falls in a fight goes before the fallen do, under the first blow (recorded 3 times).</summary>
        void ArmorFalls()
        {
            if (pair == null || !(pair.Attacks.Values.Where(a => a != null).Min() is int blow)) return;
            foreach (var m in Minions.ToList())
            {
                if (m.Def.StandingArmor == null || !m.Alive || m.Silenced || !(seen.Minion(m.Uid) is SeenMinion s)) continue;
                int less = s.Standing - m.Def.StandingArmor(this, m);
                if (less <= 0) continue;
                Sync();
                s.Standing -= less;
                int v = Math.Max(0, s.Armor - less);
                if (v == s.Armor) continue;
                Emit("ARMOR_GAINED", blow, false, ("int1", m.Uid), ("valueModification1", Change(s.Armor, v)));
                s.Armor = v;
            }
        }

        int ShownArmor(Minion m, SeenMinion s)
        {
            int standing = m.Counters.Int("standing");
            if (Age(m.Uid) < limit || m.Silenced) s.Standing = standing;
            return m.Armor - standing + s.Standing;
        }

        /// <summary>set: puts the new value in the client's picture and gives the one it had.</summary>
        void Each(int what, Func<Minion, int> now, Func<SeenMinion, int, int> set, string type)
        {
            foreach (var m in Minions.ToList())
            {
                if (m.Life <= 0 || allLeaving.Contains(m.Uid) || seen.Minion(m.Uid)?.First.Object > 0 || (m == arriving ? owed == null : Held(m))) continue;                   // it is leaving: nothing else is worth telling
                giver = 0;
                int v = now(m) - (m == arriving ? owed[what] : 0), had = set(seen.Minion(m.Uid), v);
                if (v == had || type == "RESISTANCE" && joining && seen.Minion(m.Uid).CardUid == resolving) continue;          // recorded: not told of one that merges
                // what its own wound changes stands under the blow
                int? under = seen.Minion(m.Uid).Fresh && !(stepping && m == arriving) ? firstBorn != 0 && m != arriving ? firstBorn : Entry(m.Uid) : hit != null && hit.Minion == m && hurt.TryGetValue(m.Uid, out int blow)
                    ? pair != null && pair.Attacks.TryGetValue((hit.Source, m.Uid), out int? strike) && strike != null ? strike : blow : Parent;
                if (type == "RESISTANCE" && hardBlow.TryGetValue(m.Uid, out int hard)) { under = hard; hardBlow.Remove(m.Uid); }
                else if (released && giver == m.Uid && woundOf.TryGetValue(giver, out int wound)) under = wound != 0 ? wound : lastBlow != 0 ? lastBlow : hurt[m.Uid];
                else if (giver == m.Uid && m == advancing && m.Card == "Grieving Executor" && last.TryGetValue(giver, out int step)) under = step;
                else if (giver != 0 && giver != m.Uid && under == Parent && MinionByUid(giver) != null && born.TryGetValue(giver, out int entry)) under = entry;
                if (joinedAt.TryGetValue(m.Uid, out int joinedNow)) under = joinedNow;
                Emit(type, under, false, ("int1", m.Uid), ("valueModification1", Change(had, v)));
            }
        }

        readonly HashSet<int> firstTold = new HashSet<int>();
        int turned;                                      // a minion changed sides: the event
        void SyncLife(Minion m, SeenMinion s)
        {
            if (m.Owner != s.Owner)
            {
                int side = Emit("SUMMONING_CHANGED_TEAM", ("int1", m.Uid), ("int2", m.Owner));
                bool shields = s.Shields != 0;
                Unshield(s, Parent);
                s.Owner = m.Owner;
                if (shields) Shield(s, Parent);
                if (turned == 0) turned = side;
            }
            int life = Math.Max(0, m.Life);
            bool struck = hit != null && hit.Minion == m;
            if (life < s.Life || struck && m.Armor < s.Armor)
            {
                if (life > 0 || hit != null)
                {
                    int src = struck ? hit.Source : Active;
                    bool inFight = pair != null && hit != null && pair.Attacks.ContainsKey((src, m.Uid));
                    hurt[m.Uid] = Emit("DAMAGE", inFight ? Attack(src, m.Uid) : Parent, inFight, ("triggerer", src), ("int1", m.Uid), ("int2", src), ("bool1", false),
                                       ("valueModification1", Change(s.Life, life)), ("valueModification2", Change(s.Armor, m.Armor)));
                    if (!unanswered.TryGetValue(m.Uid, out var open)) unanswered[m.Uid] = open = new Stack<int>();
                    open.Push(hurt[m.Uid]);
                    if (lastBlow == 0) { lastBlow = hurt[m.Uid]; firstHit = m.Uid; }
                    s.Life = life;
                    s.Armor = m.Armor;
                    if (m.Def.SelfAura != null)
                    {
                        wounded.Add(m.Uid);
                        killOf[m.Uid] = inFight ? Attack(src, m.Uid) : 0;
                        woundOf[m.Uid] = inFight && pair.Attacks.Values.First() is int first ? first : inFight ? Attack(src, m.Uid) : 0;
                    }
                }
            }
            else if (life > s.Life)
            {
                woundOf.Remove(m.Uid);
                healed[m.Uid] = Emit("LIFE_HEALED", ("int1", m.Uid), ("valueModification1", Change(s.Life, life)));
                s.Life = life;
                // what it had while hurt goes with the healing
                if (m.Def.SelfAura != null && !s.Fresh && !Held(m) && !massing)
                {
                    giver = 0;
                    int had = s.Attack, attack = Math.Max(0, m.Attack + Share(m, s, Stat.Attack));
                    if (attack < had && giver == m.Uid)
                    {
                        s.Attack = attack;
                        Emit("ATTACK_GAINED", healed[m.Uid], false, ("int1", m.Uid), ("valueModification1", Change(had, attack)));
                        if (s.Props.Contains(FIRST_STRIKE) && !PropertiesOf(m).Contains(FIRST_STRIKE))
                        {
                            s.Props.Remove(FIRST_STRIKE);
                            Emit("PROPERTY_UNAPPLIED", healed[m.Uid], false, ("int1", m.Uid), ("int2", FIRST_STRIKE));
                        }
                    }
                }
            }
        }

        /// <summary>The client's numbers for the family tags.</summary>
        internal static readonly Dictionary<string, int> Families = (
            "iop 1 cra 2 eniripsa 3 enutrof 4 sram 5 sacrier 6 feca 7 ecaflip 8 xelor 9 osamoda 10 arakne 12 tofu 13 gobbal 14 mulou 15 larva 16 abraknyde 17 " +
            "wabbit 18 rat 19 phorreur 20 crackler 22 scara 23 piwi 24 gligli 25 truche 26 moine 27 chafer 28 cawotte 29 jelly 30 chuchoteur 31 sadida 32 " +
            "tofu_brotherhood 33 unknown 34 huppermage 35 bow_meow 36 kokoko 38 moogrr 39 pichon 40 slek 41 corbac 42 doll 43 ouginak 44 zobal 45 roublard 46 " +
            "bandit 47 bellaphone 48 boo 49 bwork 50 pig 51 cacterre 52 crapaud 53 nowelcreature 54 dragon 55 eliatrope 56 epouvantail 57 flaqueux 58 " +
            "grouilleux 59 vigilante 60 kralamour 61 moskito 62 princesse 63 prespic 64 plante 65 polter 66 puce 67 requin 68 salbatroce 69 shushu 70 " +
            "steamer 71 taure 72 trool 73 dwarf 74 chest 76 paladir 77 necrome 78 snoofle 80 phorzerker 81 ghoul 82 forgotten 83 pandawa 84 eliotrope 85 fan 86 salamurai 87")
            .Split(' ').Select((w, i) => (w, i)).GroupBy(x => x.i / 2, x => x.w).ToDictionary(x => x.First(), x => int.Parse(x.Last()));

        void SyncRange(Minion m, SeenMinion s)
        {
            if (m.Uid != running && !s.Props.Contains(NECRO_MINION) && PropertiesOf(m).Contains(NECRO_MINION))
            {
                Emit("PROPERTY_APPLIED", ("int1", m.Uid), ("int2", NECRO_MINION));
                s.Props.Add(NECRO_MINION);
            }
            if (!s.Limited && Registry.Plain(m.Card) == "Rouflee" && !m.Silenced)
            {
                s.Limited = true;
                Emit("SET_HIT_LIMIT", ("int1", m.Uid), ("valueModification1", Change(0, 1)));
            }
            if (m.Card != "Joris#2") Unshield(s, Parent);          // transformed
            if (!s.Buried && HasKw(m, "buried"))
            {
                s.Buried = true;
                if (s.Abilities != null) ShowAbility(s, 'S', Parent);
                Emit("PERSISTENT_FX", ("int1", m.Uid), ("int2", 4), ("int3", Registry.IdOf("Burying")), ("bool1", true), ("bool2", true));
            }
            int range = Math.Max(1, m.Range + Share(m, s, Stat.Range));
            if (range != s.Range)
            {
                // what a card counts stops, and is counted again (Elite Scout)
                if ((s.Range > 1 || s.Fresh) && s.Range != m.Range && range != m.Range && m.Range > 1)
                    Emit("SHOOTER_RANGE", ("int1", m.Uid), ("bool1", true), ("valueModification1", Change(1, 1)), ("valueModification2", Change(m.Range, m.Range)));
                // an archer brought down to 1 cell (Elite Archer) is still one
                bool archer = range > 1 || s.Range > 1 && m.Def.Range > 1 && !m.Silenced && m.Counters.Int("no_range") == 0;
                Emit("SHOOTER_RANGE", ("int1", m.Uid), ("bool1", archer), ("valueModification1", Change(1, 1)),
                     ("valueModification2", Change(s.Range > 1 && archer ? s.Range : range, range)));
                s.Range = range;
            }
            var props = PropertiesOf(m);
            if (m.Card == "Kolo Kolko" && !m.Silenced && !s.Fresh && !seeding && Objects.Items().Any(x => x.Item2.Name == "Seed" && x.Item2.Owner == m.Owner) != seen.Objects.Any(x => x.Name == "Seed" && x.Owner == m.Owner))
                foreach (int n in new[] { 0, FIRST_STRIKE }) if (props.Contains(n) != s.Props.Contains(n) && !props.Remove(n)) props.Add(n);
            foreach (var (word, id) in properties)
                if (props.Contains(id) != s.Props.Contains(id) && !m.Carries(word) && Lenders(m, word) is var by && (props.Contains(id) ? by.All(o => Age(o.Uid) >= limit || o.Uid == actsFirst) : m.Def.SelfAura != null && !m.Silenced && Age(m.Uid) >= limit))
                    if (!props.Remove(id)) props.Add(id);
            if (mourned.Any(x => x.Def.Aura != null)) props.UnionWith(s.Props);
            if (wounded.Contains(m.Uid) || alone.Contains(m.Uid)) props = s.Props;
            if (m.Uid == running) props = props.Where(n => n == RALLYING || s.Props.Contains(n)).ToHashSet();
            int? under = released && woundOf.TryGetValue(m.Uid, out int blow) ? blow != 0 ? blow : lastBlow != 0 ? lastBlow : hurt[m.Uid] : Parent;
            foreach (int n in props.Except(s.Props).OrderBy(x => x)) Property("PROPERTY_APPLIED", n == FIRST_STRIKE ? under : Parent, m.Uid, n);
            foreach (int n in s.Props.Except(props).OrderBy(x => x)) Property("PROPERTY_UNAPPLIED", n == FIRST_STRIKE ? under : n == STUNNED && m.Counters.On("woken") && hurt.TryGetValue(m.Uid, out int woke) ? woke : Parent, m.Uid, n);
            s.Props = props;
            if (!s.Returns && !m.Silenced && m.Carries("returns_on_death"))
            {
                s.Returns = true;
                Emit("PERSISTENT_FX", ("int1", m.Uid), ("int2", 3), ("int3", Registry.IdOf("Eniraser")), ("bool1", true), ("bool2", true));
            }
        }

        // ---- Dofus ---------------------------------------------------------------------------

        const string NECRO = "Necronomigore";

        /// <summary>The Dofus has a Sinistro: for the client a hit destroys it at once.</summary>
        static bool Armed(Dofus d) => !d.Destroyed && d.Attached.Any(a => a.Name == "Sinistro") && d.Life >= d.Counters.Int("sinistro_life", d.Life);

        /// <summary>The Sinistro on a Dofus and its shield, as recorded.</summary>
        void SyncCarried(int obj, Dofus d, SeenDofus s, int? top)
        {
            const int CARRIES = 22, SHIELD = 4;
            if (Armed(d) && !s.Armed)
            {
                Emit("PROPERTY_APPLIED", ("int1", obj), ("int2", CARRIES));
                Emit("PERSISTENT_FX", ("int1", obj), ("int3", Registry.IdOf("Sinistro")), ("bool1", true), ("bool2", true));
            }
            else if (!Armed(d) && s.Armed)
                using (Under(Emit("EFFECT_STOPPED", top, false)))
                {
                    Emit("PROPERTY_UNAPPLIED", ("int1", obj), ("int2", CARRIES));
                    Emit("PERSISTENT_FX", ("int1", obj), ("bool1", false));
                }
            s.Armed = Armed(d);
            bool shield = d.Counters.On("shield");
            if (shield != s.Shield) Emit(shield ? "PROPERTY_APPLIED" : "PROPERTY_UNAPPLIED", ("int1", obj), ("int2", SHIELD));
            s.Shield = shield;
        }

        /// <summary>The Necronomigore on a Dofus and its counter, as recorded.</summary>
        void SyncNecro(int obj, int count, SeenDofus s)
        {
            bool fresh = s.NecroCard == 0;
            if (fresh) s.NecroCard = causes[causes.Count - 1]?.Instance ?? ++uid;
            else if (count == s.NecroCount) return;
            using (Because(new Cause { Instance = s.NecroCard, Trading = TradingId(s.NecroCard, NECRO) }))
                if (fresh)
                {
                    Emit("PROPERTY_APPLIED", ("int1", obj), ("int2", 22));
                    Emit("PERSISTENT_FX", ("int1", obj), ("int2", 1), ("int3", Registry.IdOf(NECRO)), ("bool1", true), ("bool2", true));
                    Emit("CARD_COUNTER_CREATED", ("int1", s.NecroCard), ("int2", count), ("int3", 0));
                }
                else Emit("CARD_COUNTER_CHANGED", ("int1", s.NecroCard), ("int2", obj), ("valueModification1", Change(s.NecroCount, count)));
            s.NecroCount = count;
        }

        /// <summary>The cards that destroy a Dofus without damage (recorded: Clinging to Life, Punishment).</summary>
        static readonly HashSet<string> atOnce = new HashSet<string> { "Clinging to Life", "Punishment", "Con", "Backlash", "Timekeeper" };

        void SyncDofus(int p)
        {
            for (int r = 0; r < ROWS; r++)
            {
                var s = seen.Dofus[p][Dofus[p][r].Home];
                if (s.Row != r)
                    Emit("FIGHT_OBJECT_MOVED", ("int1", DofusId(p, r)), ("cellCoord1", At(new Cell(DofusCol(p), s.Row))), ("cellCoord2", At(new Cell(DofusCol(p), r))), ("movementType1", "TELEPORT"));
                s.Row = r;
            }
            // several destroyed at once: in the order they were hit
            int When(int r) => Dofus[p][r].Destroyed && !seen.Dofus[p][Dofus[p][r].Home].Destroyed && hurt.TryGetValue(DofusId(p, r), out int hitAt) ? hitAt : 0;
            var rows = Enumerable.Range(0, ROWS);
            foreach (int r in Dofus[p].Any(x => x.Destroyed) ? rows.OrderBy(When).ToArray() : rows.ToArray())
            {
                var d = Dofus[p][r];
                var s = seen.Dofus[p][d.Home];
                int obj = DofusId(p, r);
                if (d.Destroyed && atOnce.Contains(d.DestroyedBy)) s.Life = d.Life;          // no damage: destroyed at once
                if (d.Life < s.Life)
                {
                    int src = hit != null && hit.DofusOwner == p && hit.DofusRow == r ? hit.Source : Active;
                    bool inFight = pair != null && pair.Attacks.ContainsKey((src, obj));
                    hurt[obj] = Emit("DAMAGE", inFight ? Attack(src, obj) : Parent, inFight, ("triggerer", src), ("int1", obj), ("int2", src), ("bool1", false),
                               ("valueModification1", Change(s.Life, d.Life)), ("valueModification2", Change(0, 0)));
                }
                else if (d.Life > s.Life) Emit("LIFE_HEALED", ("int1", obj), ("valueModification1", Change(s.Life, d.Life)));
                s.Life = d.Life;
                int? top = d.Destroyed && hurt.TryGetValue(obj, out int blow) ? blow : Parent;
                if ((Undecided || veiled) && d.Destroyed) continue;        // recorded: shown once all have charged
                if (d.Destroyed && !s.Destroyed && Dofus[p].Count(x => x.Real && seen.Dofus[p][x.Home].Destroyed) >= 2) continue;     // it is over
                if (d.Revealed && (!s.Revealed || d.Destroyed && !s.Destroyed))
                {
                    s.Revealed = true;
                    shown[obj] = Emit("DOFUS_REVEALED", top, false, ("int1", obj), ("int2", dofusType[p][d.Home].Type));
                }
                bool guarded = DofusGuarded(p, r);
                if (arriving != null) guarded = s.Guarded;              // after the prism
                if (guarded != s.Guarded && !d.Destroyed) Emit(guarded ? "PROPERTY_APPLIED" : "PROPERTY_UNAPPLIED", ("int1", obj), ("int2", 37));
                s.Guarded = guarded;
                int blood = d.Destroyed ? 0 : d.Counters.Int("blood_tie");
                if (blood != s.Tied && MinionByUid(blood) != null)
                {
                    Emit("DAMAGE_REFLECTION_REGISTRATION", ("triggerer", blood), ("int1", obj), ("int2", blood));
                    s.Tied = blood;
                }
                if (!d.Destroyed) SyncCarried(obj, d, s, hurt.TryGetValue(obj, out int wound) ? wound : Parent);
                if (!d.Destroyed && d.Attached.Any(a => a.Name == NECRO)) SyncNecro(obj, d.Counters.Int("necronomigore", s.NecroCard == 0 ? 6 : s.NecroCount), s);
                if (!d.Destroyed || s.Destroyed) continue;
                s.Destroyed = true;
                int gone = fell[obj] = Emit("FIGHT_OBJECT_REMOVED", top, false, ("int1", obj), ("bool1", true));
                void Fx() { using (Under(gone)) using (Under(Emit("EFFECT_STOPPED"))) Emit("PERSISTENT_FX", ("int1", obj), ("int2", s.NecroCard != 0 ? 1 : 0), ("bool1", false)); }
                if (s.NecroCard == 0 && s.Armed) Fx();
                int width = Math.Min(ZoneWidth(1 - p), seen.Zone[1 - p] + (d.Real ? 0 : 1));
                if (width != seen.Zone[1 - p])
                {
                    Emit("SPAWN_AREA_EXPANDED", gone, false, ("int1", 1 - p), ("valueModification1", Change(seen.Zone[1 - p], width)));
                    seen.Zone[1 - p] = width;
                }
                if (s.NecroCard != 0) Fx();
                s.NecroCard = 0; s.Armed = false;
                if (d.Real && Phase == "over" && Dofus[p].Count(x => seen.Dofus[p][x.Home].Destroyed && x.Real) >= 2)
                    Emit("LAST_DOFUS_DESTROYED", gone, true);
            }
        }

        // ---- checks --------------------------------------------------------------------------

        /// <summary>Where the client's picture differs from the simulator: empty when all is well.</summary>
        public List<string> ClientProblems()
        {
            var bad = new List<string>();
            foreach (var m in Minions)
            {
                var s = seen.Minion(m.Uid);
                if (s == null) { bad.Add("unknown to the client: " + m); continue; }
                void Same(string what, object client, object now) { if (!Equals(client, now)) bad.Add($"{m}: the client has {what} {client}, not {now}"); }
                Same("owner", s.Owner, m.Owner);
                Same("cell", s.At, m.Cell);
                Same("life", s.Life, m.Life);
                if (Phase == "over") continue;                 // what changes with the last blow is not told
                Same("attack", s.Attack, AttackOf(m));
                Same("armor", s.Armor, m.Armor);
                if (!IsWall(m)) Same("mp", s.Mp, MpOf(m));
                Same("range", s.Range, RangeOf(m));
                if (!s.Props.SetEquals(PropertiesOf(m))) bad.Add($"{m}: the client has other properties");
            }
            bad.AddRange(seen.Minions.Where(s => MinionByUid(s.Uid) == null).Select(s => "the client still shows " + s.Card));
            for (int p = 0; p < 2; p++)
            {
                var pl = Players[p];
                if (!seen.Hand[p].Select(c => c.Uid).ToHashSet().SetEquals(pl.Hand.Select(c => c.Uid))) bad.Add("hand of " + p);
                if (!seen.Deck[p].SetEquals(pl.Deck.Select(c => c.Uid))) bad.Add("deck of " + p);
                if (Phase == "play" && seen.Ap[p] != pl.Ap) bad.Add($"AP of {p}: {pl.Ap}, the client has {seen.Ap[p]}");
                if (seen.Reserve[p] != pl.Reserve && TurnId > 1) bad.Add("reserve of " + p);
                if (seen.Seeds[p] != pl.Seeds) bad.Add($"seeds of {p}: {pl.Seeds}, the client has {seen.Seeds[p]}");
                if (!seen.Grave[p].Select(g => g.Name).OrderBy(n => n, StringComparer.Ordinal)
                        .SequenceEqual(pl.Discard.Where(n => !Def(n).Token).OrderBy(n => n, StringComparer.Ordinal))) bad.Add("graveyard of " + p);
                for (int r = 0; r < ROWS; r++)
                {
                    if (seen.Prisms.ContainsKey((p, r)) != Prisms[p][r]) bad.Add($"prism {p},{r}");
                    var (d, s) = (Dofus[p][r], seen.Dofus[p][Dofus[p][r].Home]);
                    // once the match is decided, no more Dofus fall for the client
                    if (Phase != "over" && (s.Row != r || d.Life != s.Life || d.Revealed != s.Revealed || d.Destroyed != s.Destroyed)) bad.Add($"Dofus {p},{r}");
                }
            }
            if (!seen.Objects.Select(o => o.At).ToHashSet().SetEquals(Objects.Cells)) bad.Add("ground objects");
            return bad;
        }
    }
}
