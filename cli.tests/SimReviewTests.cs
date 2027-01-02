using System.Reflection;
using KrosPlus.Sim;
using KrosPlus.Sim.Live;
using KrosPlus.Sim.Review;
using Xunit;
using Json = System.Collections.Generic.Dictionary<string, object>;

// The match review (sim/Review): what a replay shows of a finished match.
public class SimReviewTests
{
    // A recording without the server: an offline match of the bot against itself, its messages kept as the history keeps them.
    static (List<(int, int, string, string)> Messages, List<int> Deck, bool? Won, int Plays) Record(ulong seed, int me = 0, int turns = 60, int swap = 0, string mine = "ecaflip_hunter")
    {
        var (a, b) = (Deck.Find(mine), Deck.Find("iop_forgotten"));
        var ids = a.Cards.Select(Registry.IdOf).ToList();
        var live = new LiveMatch(new LiveOptions { HumanDeck = ids, BotDeck = b.Cards, Bot = new Bot(new Policy { Depth2 = 0 }), Human = me, Seed = seed });
        var g = live.Game;
        var saved = new List<(int, int, string, string)>();
        void Save() { foreach (var m in live.Take()) saved.Add((saved.Count + 1, g.Round, m.Type, JsonItem.Write(m.Body))); }
        void Send(ClientCommand c) { foreach (var _ in live.Run(c)) Save(); Save(); }
        static Place Cell(int x, int y) => new() { Kind = "CELL", X = x, Y = y };
        Place PlaceOf(Target t) => t.Kind switch
        {
            'm' => Cell(g.MinionByUid(t.A).Col, g.MinionByUid(t.A).Row), 'd' => Cell(Game.DofusCol(t.A), t.B), 'r' => Cell(Game.SummonCol(me), t.A), 'c' => Cell(t.A, t.B),
            _ => new Place { Kind = me == 1 ? "SECOND_PLAYER_GOD" : "FIRST_PLAYER_GOD" },
        };
        Save();
        var gone = g.Players[me].Hand.Take(swap).Select(c => c.Uid).ToList();
        saved.Add((saved.Count + 1, 0, "GamesInitPublicProtocol.MulliganChoiceCmd", JsonItem.Write(new Json { ["cardIds"] = gone.Cast<object>().ToList() })));
        Send(new ClientCommand { Type = "MulliganChoiceCmd", CardIds = gone });
        Send(new ClientCommand { Type = "PlayerReadyCmd" });
        var pilot = new Bot(new Policy { Depth2 = 0 });
        int plays = 0;
        for (int i = 0; i < 400 && g.Phase == "play" && g.Round < turns; i++)
        {
            var pick = pilot.Decide(g.SeenBy(me), me);
            if (pick == null) { Send(new ClientCommand { Type = "EndOfTurnCmd" }); pilot.NewTurn(); continue; }
            if (pick.UseReserve) Send(new ClientCommand { Type = "UseAPReserveCmd" });
            var card = g.CardOf(me, pick.Action);
            var c = new ClientCommand { Type = pick.Action.IsSeed ? "PlaySeedCmd" : "PlayCardCmd", CardId = card.Uid };
            if (card.Def.IsMinion)
            {
                c.First = Cell(pick.Action.Cell.Col, pick.Action.Cell.Row);
                if (!pick.Action.Target.IsNone) c.Second = PlaceOf(pick.Action.Target);
            }
            else c.First = PlaceOf(pick.Action.Target);
            Send(c);
            if (saved[^1].Item3.EndsWith("CommandErrorEvent")) { Send(new ClientCommand { Type = "EndOfTurnCmd" }); pilot.NewTurn(); }
            else plays++;
        }
        return (saved, ids, g.Winner is int w ? w == me : null, plays);
    }

    // The cards of a match are numbered from 2, those of the first player first. An offline match once began with 1, and a card changed decks.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_recorded_offline_match_gives_each_card_to_its_player(int me)
    {
        var (messages, _, _, _) = Record(5, me, turns: 2);
        var r = new Recording(me) { Keep = true };
        r.Follow(messages);
        var g = r.Decisions[0].Start;
        for (int p = 0; p < 2; p++)
        {
            var held = g.Players[p].Hand.Concat(g.Players[p].Deck).Select(c => c.Uid).Where(u => u <= 91).ToList();
            Assert.All(held, u => Assert.InRange(u, 2 + 45 * p, 46 + 45 * p));
            Assert.InRange(held.Count, me == 0 ? 45 : 41, 45);          // the second player decides after the first one played
        }
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 1)]
    [InlineData(1, 0)]
    public void The_mulligan_is_the_first_moment(int me, int swap)
    {
        var (messages, deck, _, _) = Record(5, me, turns: 2, swap: swap);
        var r = new Recording(me);
        r.Follow(messages);
        var o = r.Start;
        Assert.Equal((3, swap + me), (o.Hand.Count, o.Drawn.Count));       // the second player gets a card more
        Assert.Equal(Enumerable.Range(0, swap), o.Swapped);
        Assert.EndsWith("MulliganChoiceCmd", messages.Single(m => m.Item1 == o.Seq).Item3);

        var review = new Reviewer(messages, me, deck, null);
        Assert.Equal((0, o.Seq, o.End), review.Plan[0]);
        review.Start(4);
        while (review.Result == null && review.Error == null) Thread.Sleep(10);
        Assert.Null(review.Error);
        var m = review.Result!.Moments[0];
        Assert.True(m.Mulligan);
        Assert.Equal(swap == 0 ? "Keep all" : "Replace " + string.Join(", ", o.Hand.Take(swap).Select(Registry.Plain)), m.YourOption.Text(me));
        Assert.InRange(m.Options.Count, 4, 8);
        Assert.Equal(m.Options.Count, m.Options.Select(x => x.Text(me)).Distinct().Count());
        Assert.Equal(m.Options[0].Win, m.Best);
        Assert.All(review.Result.Moments.Skip(1), x => Assert.False(x.Mulligan));
        Assert.Equal(review.Result.ToJson(), MatchReview.FromJson(review.Result.ToJson()).ToJson());
    }

    [Fact]
    public void A_dealt_match_has_the_cards_of_the_recording()
    {
        var deck = Deck.Find("ecaflip_hunter").Cards.ToList();
        var kinds = deck.Distinct().ToList();
        var o = new Recording.Opening { Gods = new[] { "Iop", "Ecaflip" }, Hand = kinds.Take(3).ToList(), Swapped = new() { 0, 2 }, Deck = deck };
        var dealt = typeof(Planner).GetMethod("Dealt", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var got = new List<string> { kinds[5], kinds[6], kinds[7] };
        for (ulong seed = 1; seed < 30; seed++)
        {
            var g = (Game)dealt.Invoke(new Planner(), new object[] { o, 1, seed, new[] { 0, 2 }, got })!;
            var p = g.Players[1];
            Assert.Equal(new[] { kinds[1], kinds[5], kinds[6], kinds[7] }, p.Hand.Select(c => c.Name));
            Assert.Equal(deck.OrderBy(x => x), p.Hand.Concat(p.Deck).Select(c => c.Name).OrderBy(x => x));
            Assert.Equal((0, "play"), (g.Active, g.Phase));
        }
    }

    [Fact]
    public void A_recording_knows_the_gods()
    {
        var (messages, _, _, _) = Record(5, turns: 4);
        var r = new Recording(0) { Keep = true };
        r.Follow(messages);
        Assert.Equal(new[] { "Ecaflip", "Iop" }, r.Decisions[0].Start.Gods);
    }

    // Insists on a card that the rules refuse.
    sealed class Stubborn : Bot
    {
        protected override Pick Choose(Game g, int p) => new() { Action = GameAction.Play(99, default, default) };
    }

    [Fact]
    public void An_imagined_turn_ends_when_a_play_is_refused()
    {
        var g = new Game(Deck.Find("xelor_discard").Cards, Deck.Find("iop_forgotten").Cards, 1);
        g.Start();
        int p = g.Active;
        typeof(Bot).GetMethod("Imagined", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(new Stubborn(), new object[] { g, p });
        Assert.Equal(1 - p, g.Active);
    }

    static (long, string, int, int) Row(long match, string god, string card, int seen) => (match, god, Registry.IdOf(card), seen);

    [Fact]
    public void Decks_met_join_the_built_in_ones()
    {
        var cards = Deck.Find("iop_forgotten").Cards.Distinct().ToList();
        var rows = cards.Take(20).Select(c => Row(1, "Iop", c, 1)).Concat(cards.Skip(8).Select(c => Row(2, "Iop", c, 2))).Concat(cards.Take(3).Select(c => Row(3, "Iop", c, 1))).ToList();
        var book = MetDecks.Book(rows);
        var met = book.Skip(Deck.BuiltIn.Count).ToList();
        Assert.Equal(2, met.Count);                      // three cards seen are too few for a deck
        Assert.All(met, d => { Assert.Equal("Iop", d.God); Assert.Equal(45, d.Cards.Count); Assert.All(d.Cards.GroupBy(c => c), c => Assert.InRange(c.Count(), 1, 3)); });
        Assert.All(cards.Take(20), c => Assert.Contains(c, met[0].Cards));
        Assert.Equal(met[0].Cards, MetDecks.Book(rows)[Deck.BuiltIn.Count].Cards);
    }

    [Fact]
    public void Json_is_read_and_written()
    {
        var j = JsonItem.Parse("{\"a\": [1, -2.5, 1e3], \"b\": {\"t\": \"x\\\"\\u00e9\\n\"}, \"yes\": true, \"no\": null}");
        Assert.Equal(new[] { 1, -2.5, 1000 }, j.List("a").Select(x => x.GetDouble()));
        Assert.Equal("x\"é\n", j.GetProperty("b").Text("t"));
        Assert.True(j.Is("yes"));
        Assert.Equal("", j.Text("no"));
        Assert.Equal(7, j.Number("missing", 7));
        Assert.Equal("x\"é\n", JsonItem.Parse(JsonItem.Write(new Json { ["s"] = "x\"é\n" })).Text("s"));
        foreach (var bad in new[] { "{", "[1", "\"x", "{} {}", "{\"a\" 1}" }) Assert.ThrowsAny<Exception>(() => JsonItem.Parse(bad));
    }

    [Fact]
    public void A_review_survives_being_saved()
    {
        var r = new MatchReview { Me = 1, EnemyDice = -0.03 };
        r.Moments.Add(new Moment
        {
            Turn = 4, Part = 2, Parts = 3, Seq = 40, End = 44, Mark = "??", Best = 0.8, Yours = 0.65, Error = 0.02, Checked = true, Gap = 0.17, GapError = 0.03, Why = "Because.", Then = "paid", Drawn = "Nun", DrawLuck = -0.01,
            Options = { new Option { Win = 0.8, Plays = new() { new ToldPlay { Card = "Curse", Id = 5, On = "Dofus", AtX = 0, AtY = 3, Reserve = true } } }, new Option { Win = 0.65, Yours = true, Plays = new() } },
        });
        var back = MatchReview.FromJson(r.ToJson());
        Assert.Equal(r.ToJson(), back.ToJson());
        Assert.Equal("Reserve, then Curse on the enemy Dofus, row 4", back.Moments[0].BestOption.Text(1));
        Assert.Equal("End the turn", back.Moments[0].YourOption.Text(1));
    }

    // A turn is judged by playing it again in matches that could have been: the cards it made and the minions it summoned have other numbers
    // there, and a spell with two targets must find both. Once, what came after such a card was left out, and good turns were marked as mistakes.
    [Theory]
    [InlineData("sacrieur_phaerys", "Light Speed")]
    [InlineData("cra_mid", "Frying Pan")]
    [InlineData("sram_combo", "Second Wind")]
    public void A_recorded_turn_can_be_played_again_in_full(string deck, string card)
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
        var (playsOf, again, world) = (typeof(Reviewer).GetMethod("PlaysOf", F)!, typeof(Planner).GetMethod("PlayRecorded", F)!, typeof(Planner).GetMethod("World", F, new[] { typeof(Game), typeof(int), typeof(int) })!);
        var seen = typeof(Recording).GetMethod("Seen", BindingFlags.Static | BindingFlags.NonPublic)!;
        int found = 0, compared = 0;
        for (ulong seed = 1; seed <= 12 && found < 3; seed++)
        {
            var (messages, ids, won, _) = Record(seed, (int)seed % 2, mine: deck);
            int me = (int)seed % 2;
            var bot = new Planner(Planner.Strong(new Policy()));
            var review = new Reviewer(messages, me, ids, won);
            foreach (var d in ((List<Recording.Decision>)typeof(Reviewer).GetField("decisions", F)!.GetValue(review)!).Where(d => d.Did.Any(n => n.Card != null)))
            {
                var did = (List<Planner.Did>)playsOf.Invoke(review, new object[] { d })!;
                if (did.Any(x => x.Told.Card == card)) found++;
                var g = (Game)world.Invoke(bot, new object[] { d.Start, me, 1000 })!;
                int done = (int)again.Invoke(bot, new object[] { g, me, did })!;
                if (g.Phase != "play") continue;
                Assert.True(done == did.Count, $"{card} seed {seed} turn {d.Turn}: {done} of {string.Join(" > ", did.Select(x => x.Told.Text(me)))}");
                var last = d.Did.Last(n => n.Card != null);
                if (last.News) continue;
                compared++;
                string Board(Game x) => ((string)seen.Invoke(null, new object[] { x, me })!).Split('/')[0];
                Assert.Equal(Board(last.After), Board(g));
            }
        }
        Assert.True(found >= 3 && compared > 10, $"{found} turns with {card}, {compared} compared");
    }

    [Fact]
    public void A_play_with_two_targets_names_both()
    {
        var m = new ToldPlay { Card = "Light Speed", On = "Scarafly", OnMine = true, AtX = 1, AtY = 4, With = "Nox", ToX = 5, ToY = 2 };
        Assert.Equal("Light Speed on your Scarafly, row 1 and the enemy Nox, row 3", m.Text(0));
        (m.Card, m.With) = ("Jump", "");
        Assert.Equal("Jump on your Scarafly, row 1, to row 3, 4 cells ahead", m.Text(0));
    }

    [Fact]
    public void Rows_are_counted_from_the_same_end_for_both_players()
    {
        Assert.Equal(new[] { 5, 4, 3, 2, 1 }, Enumerable.Range(0, 5).Select(r => ToldPlay.Lane(r, 0)));
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, Enumerable.Range(0, 5).Select(r => ToldPlay.Lane(r, 1)));
        Assert.Equal("Nun, row 2, 2 cells ahead", new ToldPlay { Card = "Nun", X = Game.SummonCol(1) - 2, Y = 1 }.Text(1));
    }

    [Fact]
    public void What_a_play_told_is_said_in_words()
    {
        int die = Registry.IdOf("Die Alright"), nun = Registry.IdOf("Nun");
        string Message(params Json[] events) => JsonItem.Write(new Json { ["events"] = events.Cast<object>().ToList() });
        var all = Learned.Of(new[]
        {
            (3, "{\"playerIndex\": 1}"),
            (4, Message(new Json { ["eventType"] = "DICE_THROW", ["relatedTradingCardId"] = die, ["int1"] = 1, ["int2"] = 6, ["int3"] = 1 })),
            (5, Message(new Json { ["eventType"] = "CARD_MOVED", ["int1"] = 1, ["int3"] = 2, ["int4"] = 1, ["uint1"] = nun }, new Json { ["eventType"] = "CARD_MOVED", ["int1"] = 0, ["int3"] = 2, ["int4"] = 1 })),
            (6, Message(new Json { ["eventType"] = "FIGHT_OBJECT_MOVED", ["int1"] = 92, ["cellCoord2"] = new Json { ["x"] = 0, ["y"] = 2 } }, new Json { ["eventType"] = "DOFUS_REVEALED", ["int1"] = 92, ["int2"] = 0 })),
        }, 1);
        Assert.Equal(new[] { 4, 5, 6 }, all.Select(l => l.Seq));
        Assert.Equal("Die Alright rolled 6. You drew Nun. The enemy Dofus in row 3 is a fake.", Learned.Text(all, 1));
        Assert.Equal("", Learned.Text(all.Take(0), 1));
    }

    static Json Event(string type, string by, params (string, object)[] more)
    {
        var e = new Json { ["eventType"] = type, ["relatedTradingCardId"] = by == "" ? 0 : Registry.IdOf(by) };
        foreach (var (k, v) in more) e[k] = v;
        return e;
    }
    static string Told(params Json[] events) => Learned.Text(Learned.Of(new[] { (1, JsonItem.Write(new Json { ["events"] = events.Cast<object>().ToList() })) }, 0), 0);
    static Json Coin(string by, int value) => Event("DICE_THROW", by, ("int1", 0), ("int2", value), ("int3", 2));
    static Json Moved(string card, string by, int of, int from, int to) => Event("CARD_MOVED", by, ("int1", of), ("int3", from), ("int4", to), ("uint1", Registry.IdOf(card)));
    static Json Cell(int x, int y) => new Json { ["x"] = x, ["y"] = y };

    [Fact]
    public void A_coin_is_told_as_what_it_did()
    {
        Assert.Equal("All or Nothing: your minions charged 2 cells.", Told(Coin("All or Nothing", 1)));
        Assert.Equal("All or Nothing: your minions moved back 2 cells.", Told(Coin("All or Nothing", 2)));
        Assert.Equal("Roll Again drew 1 card: Nun.", Told(Coin("Roll Again", 2), Moved("Nun", "Roll Again", 0, 2, 1)));
        Assert.Equal("Roll Again drew 2 cards: Nun and Bat.", Told(Coin("Roll Again", 1), Moved("Nun", "Roll Again", 0, 2, 1), Moved("Bat", "Roll Again", 0, 2, 1)));
        Assert.Equal("Comen Goe went to your hand.", Told(Coin("Comen Goe", 1), Moved("Comen Goe", "Comen Goe", 0, 3, 1)));
        Assert.Equal("Comen Goe went to your hand.", Told(Coin("Comen Goe", 2), Moved("Comen Goe", "Comen Goe", 1, 3, 4)));      // the enemy's
        Assert.Equal("Comen Goe went to the enemy's hand.", Told(Coin("Comen Goe", 2), Moved("Comen Goe", "Comen Goe", 0, 3, 4)));
        Assert.Equal("Felinor gave you a Loaded Die.", Told(Coin("Felinor", 2), Moved("Loaded Die", "Felinor", 0, 0, 1)));
    }

    [Fact]
    public void What_luck_did_on_the_board_is_told()
    {
        int nun = Registry.IdOf("Nun");
        Assert.Equal("Green Larva moved Nun to row 1.", Told(Event("NEW_SUMMON", "", ("int1", 120), ("uint1", nun), ("cellCoord1", Cell(3, 3))), Event("FIGHT_OBJECT_MOVED", "Green Larva", ("int1", 120), ("cellCoord2", Cell(3, 4)))));
        Json Came(int id, string card, string by, int row) => Event("NEW_SUMMON", by, ("int1", id), ("uint1", Registry.IdOf(card)), ("cellCoord1", Cell(1, row)));
        var cats = new[] { Came(121, "Maine Goon", "Nomekop Wodly", 0), Came(122, "Milk Bow Meow", "Nomekop Wodly", 2) };
        Assert.Equal("Nomekop Wodly summoned Maine Goon in row 5 and Milk Bow Meow in row 3.", Told(cats));
        Assert.Equal("Nomekop Wodly summoned Maine Goon in row 5 and Milk Bow Meow in row 3. You drew Nun.", Told(cats.Append(Moved("Nun", "", 0, 2, 1)).ToArray()));
        Assert.Equal("You drew Nun.", Told(Came(121, "Crobak", "Black Crow", 0), Moved("Nun", "", 0, 2, 1)));                   // it always brings them
        Assert.Equal("Hunter sent Jump from your deck to the discard pile.", Told(Moved("Jump", "Hunter", 0, 2, 3)));
    }

    [Fact]
    public void Luck_is_found_by_playing_the_card_again()
    {
        bool Luck(string card)
        {
            var deck = Deck.BuiltIn.First().Cards;
            var g = new Game(deck, deck, 1);
            g.Mulligan(0, new int[0]); g.Mulligan(1, new int[0]); g.Start();
            foreach (var side in g.Prisms) Array.Clear(side);                       // they give cards
            g.Players[0].Ap = 20;
            g.Players[0].Hand.Clear();
            g.Summon(1, "Tofu", new Cell(6, 2), false);
            g.AddToHand(0, card);
            var at = g.CellsFor(0, Registry.Get(card)).First(c => c.Row == 2);
            return Recording.ByLuck(g, 0, x => x.Act(GameAction.Play(0, at, Registry.Get(card).Target == null ? Target.None : (Target)x.Minions[0])));
        }
        Assert.Equal(new[] { "Nomekop Wodly", "Green Larva", "Catar" }, new[] { "Nomekop Wodly", "Celestial Moogrr", "Green Larva", "Nun", "Gary Boole", "Catar", "Black Crow" }.Where(Luck));
    }

    [Fact]
    public void Each_step_of_a_turn_but_the_last_ends_with_something_learned()
    {
        var (messages, _, _, _) = Record(11);
        var rec = new Recording(0) { Keep = true };
        rec.Follow(messages);
        var all = Learned.Of(messages.Select(m => (m.Item1, m.Item4)), 0);
        var pairs = rec.Decisions.Zip(rec.Decisions.Skip(1)).Where(p => p.First.Turn == p.Second.Turn).ToList();
        Assert.NotEmpty(pairs);
        foreach (var (a, b) in pairs) Assert.NotEqual("", Learned.Text(all.Where(l => l.Seq >= a.End && l.Seq < Math.Max(b.Seq, a.End + 1)), 0));
    }

    [Fact]
    public void The_first_moments_have_a_good_one()
    {
        var r = new MatchReview();
        void Add(int seq, string mark, double loss) => r.Moments.Add(new Moment { Seq = seq, Mark = mark, Best = 0.5 + loss, Yours = 0.5, Gap = Math.Abs(loss) });
        Add(1, "??", 0.11); Add(2, "??", 0.30); Add(3, "!!", -0.06); Add(4, "", 0.01); Add(5, "?", 0.07); Add(6, "??", 0.20); Add(7, "=", 0.12);
        Assert.Equal(new[] { 2, 3, 6 }, r.First().Select(m => m.Seq));
        r.Moments.RemoveAll(m => m.Good);
        Assert.Equal(new[] { 1, 2, 6 }, r.First().Select(m => m.Seq));
    }

    [Fact]
    public void A_recorded_match_is_cut_into_the_decisions_of_its_player()
    {
        var (messages, _, _, plays) = Record(11);
        var rec = new Recording(0) { Keep = true };
        rec.Follow(messages);
        Assert.NotEmpty(rec.Decisions);
        Assert.Equal(plays, rec.Decisions.Sum(d => d.Did.Count(n => n.Card != null)));
        Assert.All(rec.Decisions, d => Assert.Equal(0, d.Start.Active));
        Assert.Equal(rec.Decisions.Select(d => d.Seq).OrderBy(x => x), rec.Decisions.Select(d => d.Seq));
        foreach (var d in rec.Decisions) foreach (var n in d.Did.Take(d.Did.Count - 1)) Assert.False(n.News, "it goes on after something new was learned");
        // without being asked it keeps nothing
        var plain = new Recording(0);
        plain.Follow(messages);
        Assert.Empty(plain.Decisions);
    }

    [Fact]
    public void The_numbers_at_the_end_of_a_match_are_those_of_the_board()
    {
        foreach (int me in new[] { 0, 1 })
        {
            var (messages, _, won, plays) = Record(11 + (ulong)me, me);
            Assert.NotNull(won);
            var s = MatchStats.Of(messages.Select(m => (m.Item2, m.Item4)));
            Assert.Equal(plays, s.Sides[me].Cards);
            Assert.True(s.Turns > 3);
            Assert.True(s.Sides[won == true ? me : 1 - me].DofusDestroyed >= 2);
            Assert.All(s.Sides, x => { Assert.InRange(x.DofusDestroyed, 0, 5); Assert.True(x.DofusDamage >= x.BestDamage); Assert.True(x.Ap > 0); Assert.Equal(x.BestDamage > 0, x.Best != null); });
        }
    }

    [Fact]
    public void Damage_to_a_Dofus_counts_for_the_minion_or_the_card_that_did_it()
    {
        string Message(params Json[] events) => JsonItem.Write(new Json { ["events"] = events.Cast<object>().ToList() });
        Json Hit(int dofus, int by, int before, int after) => new() { ["eventType"] = "DAMAGE", ["int1"] = dofus, ["int2"] = by, ["valueModification1"] = new Json { ["valueBefore"] = before, ["valueAfter"] = after } };
        int bat = Registry.IdOf("Bat"), curse = Registry.IdOf("Curse");
        var s = MatchStats.Of(new[]
        {
            (1, Message(new Json { ["eventType"] = "CARD_TO_BE_PLAYED", ["int2"] = 0, ["uint1"] = bat }, new Json { ["eventType"] = "NEW_SUMMON", ["int1"] = 120, ["int2"] = 0, ["uint1"] = bat })),
            (2, Message(new Json { ["eventType"] = "TURN_ENDED" }, Hit(97, 120, 5, 1), Hit(97, 120, 1, -3), new Json { ["eventType"] = "FIGHT_OBJECT_REMOVED", ["int1"] = 97, ["bool1"] = true })),
            (3, Message(new Json { ["eventType"] = "CARD_TO_BE_PLAYED", ["int2"] = 0, ["uint1"] = curse }, Hit(98, 0, 5, 4), Hit(92, 0, 5, 3))),
            (3, Message(new Json { ["eventType"] = "FIGHT_OBJECT_REMOVED", ["int1"] = 120, ["bool1"] = true }, new Json { ["eventType"] = "FIGHT_OBJECT_REMOVED", ["int1"] = 120, ["bool1"] = true })),
        });
        Assert.Equal((6, 1, 2, "Bat", 5, 1, 3), (s.Sides[0].DofusDamage, s.Sides[0].DofusDestroyed, s.Sides[0].Cards, s.Sides[0].Best, s.Sides[0].BestDamage, s.Sides[0].Lost, s.Turns));
        Assert.Equal((2, 0, null, 0), (s.Sides[1].DofusDamage, s.Sides[1].DofusDestroyed, s.Sides[1].Best, s.Sides[1].Lost));      // hurt by its own side
    }

    [Fact]
    public void What_an_empty_deck_hurts_is_no_card_s_work_and_the_last_Dofus_counts_without_being_removed()
    {
        Json Hit(int dofus, int before, int after) => new() { ["eventType"] = "DAMAGE", ["parentId"] = 14, ["relatedTradingCardId"] = Registry.IdOf("Bat"), ["int1"] = dofus, ["int2"] = 1, ["valueModification1"] = new Json { ["valueBefore"] = before, ["valueAfter"] = after } };
        var s = MatchStats.Of(new[] { (9, JsonItem.Write(new Json { ["events"] = new List<object> { new Json { ["eventType"] = "NO_MORE_CARD_TO_DRAW", ["id"] = 14, ["int1"] = 1 }, Hit(97, 1, 0), Hit(98, 3, 2) } })) });
        Assert.Equal((2, 1, null, 0), (s.Sides[0].DofusDamage, s.Sides[0].DofusDestroyed, s.Sides[0].Best, s.Sides[0].BestDamage));
    }

    [Fact]
    public void A_Dofus_destroyed_outright_counts_with_the_life_it_had_for_the_card_that_did_it()
    {
        Json Gone(int dofus) => new() { ["eventType"] = "FIGHT_OBJECT_REMOVED", ["relatedTradingCardId"] = Registry.IdOf("Timekeeper"), ["int1"] = dofus, ["bool1"] = true };
        var hit = new Json { ["eventType"] = "DAMAGE", ["relatedTradingCardId"] = Registry.IdOf("Bat"), ["int1"] = 97, ["valueModification1"] = new Json { ["valueBefore"] = 5, ["valueAfter"] = 3 } };
        var s = MatchStats.Of(new[] { (9, JsonItem.Write(new Json { ["events"] = new List<object> { hit, Gone(97), Gone(98), Gone(98) } })) });
        Assert.Equal((10, 2, "Timekeeper", 8), (s.Sides[0].DofusDamage, s.Sides[0].DofusDestroyed, s.Sides[0].Best, s.Sides[0].BestDamage));
    }

    [Fact]
    public void A_short_match_is_reviewed_alike_on_one_thread_and_on_three()
    {
        var (messages, deck, won, _) = Record(11, turns: 5);
        string Review(int threads)
        {
            var r = new Reviewer(messages, 0, deck, won);
            r.Start(threads);
            Assert.True(SpinWait.SpinUntil(() => r.Result != null || r.Error != null, 120000));
            Assert.Null(r.Error);
            return r.Result!.ToJson();
        }
        var (one, three) = ("", "");
        Parallel.Invoke(() => one = Review(1), () => three = Review(3));
        Assert.Equal(one, three);
        var v = MatchReview.FromJson(one);
        Assert.All(v.Moments, m =>
        {
            Assert.InRange(m.Best, 0, 1);
            Assert.InRange(m.Yours, 0, 1);
            Assert.Single(m.Options.Where(o => o.Yours));
            Assert.Contains(m.Mark, new[] { "", "?", "??", "!", "!!", "=" });
            // a mark needs a second look that is clear; what is praised is not worse than the rest
            if (m.Bad || m.Good) { Assert.True(m.Checked); Assert.True(m.Gap > 2 * m.GapError); Assert.NotEqual("", m.Why); }
            if (m.Mark == "??") Assert.True(m.Best - m.Yours >= 0.0999);
            if (m.Mark == "") Assert.True(m.Best - m.Yours < 0.05);
        });
    }

    [Fact]
    public void A_plan_that_begins_with_what_was_done_is_no_better_idea()
    {
        // Green Larva first, its luck, then the rest of the turn: the bot's own plans also begin with it.
        var g = Board((0, "Will Skass", 2, 3), (1, "Tormented Lily", 5, 1));
        g.Players[0].Ap = 8;
        g.Players[0].Hand.Clear();
        int uid = 5;
        foreach (var n in new[] { "Green Larva", "Will Skass", "Bow Meow Post", "Black Bow Meow" }) g.Players[0].Hand.Add(new Card(n, uid++));
        var larva = g.LegalActions().First(a => a.Kind == ActionKind.Play && a.Hand == 0);
        var told = (ToldPlay)typeof(ToldPlay).GetMethod("Of", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { g, 0, larva, false })!;
        static string Key(ToldPlay m) => $"{m.Card} {m.X} {m.Y} {m.AtX} {m.AtY}";
        var did = new List<Planner.Did> { new() { Uid = 5, Action = larva, Told = told } };
        var v = new Planner(Planner.Strong(new Policy())).Review(g, 0, did, last: false);
        Assert.Equal(Key(told), Key(Assert.Single(v.Yours.Plays)));
        Assert.DoesNotContain(v.Options, o => !o.Yours && o.Plays.Count > 0 && Key(o.Plays[0]) == Key(told));
        Assert.InRange(v.Yours.Win, 0, 1);
    }

    [Fact]
    public void What_the_player_could_not_know_does_not_change_the_verdict()
    {
        var (messages, deck, _, _) = Record(23, turns: 7);
        var rec = new Recording(0) { Keep = true };
        rec.Follow(messages);
        var d = rec.Decisions.Last(x => x.Did.Count > 0);
        string Verdict(Action<Game> change)
        {
            var g = d.Start.Clone(9);
            change(g);
            var v = new Planner(new Policy { Think = 16, Beam = 3, Lines = 4, Horizon = 1, JudgedBy = "network", Wide = 8 }).Review(g, 0, new List<Planner.Did>(), true);
            return string.Join("|", v.Options.Select(o => o.Text(0) + o.Win.ToString("R")));
        }
        static void Swap(List<Dofus> hidden) { var real = hidden.Select(x => x.Real).Reverse().ToList(); for (int i = 0; i < real.Count; i++) hidden[i].Real = real[i]; }
        var changes = new Action<Game>[]
        {
            _ => { },
            g => { foreach (var c in g.Players[1].Hand.Concat(g.Players[1].Deck)) if (!c.Shown) c.Name = "Goultard the Barbarian"; },
            g => Swap(g.Dofus[1].Where(x => !x.Revealed && !x.Destroyed).ToList()),
            g => g.Players[0].Deck.Reverse(),                                // the cards the player was going to draw
        };
        var verdicts = changes.AsParallel().AsOrdered().WithDegreeOfParallelism(4).Select(Verdict).ToList();
        Assert.All(verdicts, v => Assert.Equal(verdicts[0], v));
    }

    [Fact]
    public void Threads_that_copy_the_same_match_at_once_get_the_same_copy()
    {
        var match = Board();
        for (int round = 0; round < 3000; round++)
        {
            var shared = match.Clone((ulong)round);                          // its deck is shuffled by the first who looks at it
            string Copied() => string.Join(",", shared.Clone(7).Players[0].Deck.Select(c => c.Uid));
            var copies = new string[4];
            using var together = new System.Threading.Barrier(4);
            var threads = Enumerable.Range(0, 4).Select(i => new System.Threading.Thread(() => { together.SignalAndWait(); try { copies[i] = Copied(); } catch (Exception e) { copies[i] = e.GetType().Name; } })).ToList();
            threads.ForEach(t => t.Start());
            threads.ForEach(t => t.Join());
            Assert.All(copies, c => Assert.Equal(Copied(), c));
        }
    }

    [Fact]
    public void Drawing_what_the_whole_deck_is_made_of_is_no_luck()
    {
        var g = new Game(Enumerable.Repeat("Comen Goe", 45).ToList(), Deck.Find("iop_forgotten").Cards, 5);
        g.Mulligan(0, new List<int>()); g.Mulligan(1, new List<int>()); g.Start();
        Assert.Equal(0, new Planner(new Policy()).DrawLuck(g, 0, g.Players[0].Hand[^1].Uid), 9);
    }

    [Fact]
    public void Drawing_the_card_that_empties_the_enemy_deck_is_luck()
    {
        // The enemy is about to win, but has no deck left: five cards to draw kill them at once. The network alone does not see that.
        var g = Board((1, "Goultard the Barbarian", 1, 1), (1, "Goultard the Barbarian", 1, 2), (1, "Goultard the Barbarian", 1, 3));
        g.Players[1].Deck.Clear();
        foreach (var d in g.Dofus[0]) d.Life = 1;
        foreach (var d in g.Dofus[1]) d.Life = 4;
        g.Players[0].Ap = 6;
        var hand = g.Players[0].Hand;
        hand.Clear();
        hand.Add(new Card("Psychopath Maskemane", 5));
        foreach (var c in g.Players[0].Deck) c.Name = "Comen Goe";
        double luck = new Planner(new Policy()).DrawLuck(g, 0, 5);
        Assert.True(luck > 0.3, $"{luck}");
    }

    // Player 0 is about to end a turn with these minions on the board.
    static Game Board(params (int Owner, string Name, int Col, int Row)[] minions)
    {
        var g = new Game(Deck.Find("ecaflip_hunter").Cards, Deck.Find("iop_forgotten").Cards, 5);
        g.Mulligan(0, new List<int>()); g.Mulligan(1, new List<int>()); g.Start();
        foreach (var (owner, name, col, row) in minions) g.Summon(owner, name, new Cell(col, row));
        return g;
    }

    [Fact]
    public void A_die_thrown_as_the_turn_ends_is_luck()
    {
        var g = Board((0, "Arty Romi", 2, 2));
        double Luck(int thrown) => new Planner(new Policy()).EndLuck(new Recording.Noted
        {
            Before = g, Dice = true, Thrown = new[] { thrown }, Showed = new List<(int, bool)>(), Act = x => x.Act(GameAction.End),
        }, 0);
        double card = Luck(1), nothing = Luck(2);                       // 1: it draws a card
        Assert.True(card > 0.005, $"a card: {card}");
        Assert.True(nothing < -0.005, $"nothing: {nothing}");
        Assert.True(Math.Abs(card + nothing) < 0.5 * (card - nothing), $"{card} {nothing}");      // both equally likely: near 0 on average
    }

    static void EveryFieldIsFilled(Type type, object from, object into)
    {
        var fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        foreach (var f in fields)
        {
            var t = Nullable.GetUnderlyingType(f.FieldType) ?? f.FieldType;
            object? v = t == typeof(int) ? 7 : t == typeof(bool) ? !(bool)f.GetValue(into)! : t == typeof(string) ? "x" : t == typeof(CardDef) ? Registry.Get("Comen Goe") : t == typeof(Source) ? (object)(Source)"x" : null;
            if (v != null) f.SetValue(from, v);
        }
        type.GetMethod("Fill", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(into, new[] { from });
        foreach (var f in fields)
            if (f.FieldType.IsValueType || f.FieldType == typeof(string) || f.FieldType == typeof(CardDef)) Assert.True(Equals(f.GetValue(from), f.GetValue(into)), $"{type.Name}.{f.Name} is not copied");
    }

    [Fact]
    public void A_look_ahead_copy_that_is_used_again_has_every_field_of_the_new_one()
    {
        var g = Board((0, "Arty Romi", 2, 2), (0, "Comen Goe", 2, 3));
        EveryFieldIsFilled(typeof(Card), g.Players[0].Hand[0].Clone(), g.Players[0].Hand[1].Clone());
        EveryFieldIsFilled(typeof(Minion), g.Minions[0].Clone(), g.Minions[1].Clone());
        EveryFieldIsFilled(typeof(Dofus), g.Dofus[0][0].Clone(), g.Dofus[1][1].Clone());
    }

    [Fact]
    public void What_a_card_notes_for_the_player_is_kept_and_copied()
    {
        // New Wave keeps its discount in the player's Counters, which the card's code holds in a variable
        var g = Board();
        var me = g.Players[0];
        me.Hand.Clear();
        g.AddToHand(0, "New Wave"); g.AddToHand(0, "Dieter Gent");
        me.Ap = 9;
        int before = g.CostOf(0, me.Hand[1]);
        g.Act(GameAction.Play(0, default));
        Assert.Equal(before - 1, g.CostOf(0, me.Hand[0]));
        var copy = g.Clone(1);
        Assert.Equal(before - 1, copy.CostOf(0, copy.Players[0].Hand[0]));
        copy.Players[0].Counters.Add("new_wave");
        Assert.Equal(1, me.Counters.Int("new_wave"));
    }

    [Fact]
    public void A_look_ahead_copy_that_is_used_again_plays_like_a_new_one()
    {
        var borrow = typeof(Game).GetMethod("Borrow", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var give = typeof(Game).GetMethod("Return", BindingFlags.Instance | BindingFlags.NonPublic)!;
        // All there is to see, hidden cards and dice included.
        static string All(Game g) => string.Join("|", g.Minions.Select(m => $"{m.Card} {m.Uid} {m.Owner} {m.Col},{m.Row} {m.Attack} {m.Life}/{m.MaxLife} {m.Armor} {m.Mp} {m.Range} {m.Resistance} {m.Silenced} {string.Join(",", m.Temps?.Select(t => t.ToString()) ?? new string[0])}")
            .Concat(g.Players.Select(p => $"{p.Ap} {p.Reserve} {p.Seeds} {string.Join(",", p.Hand.Select(c => c.Name + c.Uid + c.CostDelta))} {string.Join(",", p.Deck.Select(c => c.Name + c.Uid))} {string.Join(",", p.Discard)}"))
            .Concat(g.Dofus.SelectMany(d => d).Select(d => $"{d.Life} {d.Real} {d.Revealed} {d.Destroyed} {string.Join(",", d.Attached)}")).Append($"{g.Winner} {g.Phase} {g.TurnId} {g.Rng.Randrange(1000000)}"));
        var g = Board();
        var bot = new Bot(new Policy { Depth2 = 0 });
        int compared = 0;
        for (int i = 0; i < 300 && g.Phase == "play"; i++)
        {
            foreach (var a in g.LegalActions().Where((_, k) => k % 5 == i % 5))
            {
                var x = g.Clone((ulong)i);
                var y = (Game)borrow.Invoke(g, new object[] { (ulong)i })!;
                x.Act(a); y.Act(a);
                if (x.Phase == "play" && x.Active == g.Active) { x.Act(GameAction.End); y.Act(GameAction.End); }
                Assert.Equal(All(x), All(y));
                give.Invoke(y, null);
                compared++;
            }
            var pick = bot.Decide(g, g.Active);
            if (pick == null) { g.Act(GameAction.End); bot.NewTurn(); continue; }
            if (pick.UseReserve) g.Act(GameAction.Reserve);
            g.Act(pick.Action, pick.Choices);
        }
        Assert.True(compared > 200, compared + " plays compared");
    }

    [Fact]
    public void Twins_of_an_imagined_match_have_the_same_future()
    {
        var twin = typeof(Game).GetMethod("Twin", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var give = typeof(Game).GetMethod("Return", BindingFlags.Instance | BindingFlags.NonPublic)!;
        static string End(Game g)
        {
            var bots = new[] { new Bot(new Policy { Depth2 = 0 }), new Bot(new Policy { Depth2 = 0 }) };
            for (int i = 0; i < 12 && g.Phase == "play"; i++) Runner.TakeTurn(g, bots[g.Active]);
            return string.Join("|", g.Minions.Select(m => $"{m.Card} {m.Uid} {m.Col},{m.Row} {m.Life}")) + string.Join("|", g.Players.Select(p => string.Join(",", p.Hand.Select(c => c.Name)) + "/" + string.Join(",", p.Deck.Select(c => c.Name)))) + g.TurnId + g.Rng.Randrange(1000000);
        }
        var futures = new HashSet<string>();
        for (ulong seed = 0; seed < 8; seed++)
        {
            var world = Board().Clone(seed);
            var a = (Game)twin.Invoke(world, null)!;
            string first = End(a);
            give.Invoke(a, null);
            var b = (Game)twin.Invoke(world, null)!;            // in what the first one left
            Assert.Equal(first, End(b));
            Assert.Equal(first, End(world));                    // and the world itself was not touched
            futures.Add(first);
        }
        Assert.True(futures.Count > 1);
    }
}
