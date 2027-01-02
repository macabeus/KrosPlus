using KrosPlus.Sim;
using Xunit;

// The simulator (sim/): the rules of a match, the cards and the bot.
public class SimRulesTests
{
    static List<string> Cards(string key) => Deck.Find(key).Cards;

    /// <summary>A match in play at player p's turn, with an empty board and 10 AP.</summary>
    // A minion that the first hit killed answers all the same, when what an earlier answer hit takes it off the board first.
    [Fact]
    public void A_fallen_minion_still_answers_its_hit()
    {
        var g = Ready();
        g.Minions.ToList().ForEach(m => g.RemoveFromBoard(m));
        g.Summon(0, "Enklarver", new Cell(3, 0), false);
        var barry = g.Summon(0, "Barry", new Cell(1, 2), false);
        barry.Life = 1;
        g.Players[0].Hand.Clear();
        int deck = g.Players[0].Deck.Count;
        g.DealDamageMany(g.Minions.ToList(), 1, "Burning Blood");
        Assert.True(barry.Dead);
        Assert.Equal((1, deck - 1), (g.Players[0].Hand.Count, g.Players[0].Deck.Count));
    }

    static Game Ready(int p = 0, ulong seed = 3)
    {
        var g = new Game(Cards("ecaflip_hunter"), Cards("iop_tofu"), seed);
        g.Mulligan(0, new int[0]); g.Mulligan(1, new int[0]); g.Start();
        while (g.Active != p) g.Act(GameAction.End);
        g.Players[p].Ap = 10;
        return g;
    }

    static Minion Put(Game g, int owner, string name, int col, int row) => g.Summon(owner, name, new Cell(col, row), appearance: false);

    static void Play(Game g, string name, Cell cell = default, Target target = default)
    {
        g.Players[g.Active].Hand.RemoveAll(c => c.Name == name);
        if (g.Players[g.Active].Hand.Count >= Game.HAND_LIMIT) g.Players[g.Active].Hand.RemoveAt(0);
        g.AddToHand(g.Active, name);
        g.Act(GameAction.Play(g.Players[g.Active].Hand.Count - 1, cell, target));
        Assert.Empty(g.InvariantProblems());
    }

    [Fact]
    public void The_dice_are_the_ones_of_Pythons_random()
    {
        // python3 -c "import random; r = random.Random(42); print([r.randrange(6) for _ in range(8)])"
        var r = new Rng(42);
        Assert.Equal(new[] { 5, 0, 0, 5, 2, 1, 1, 1 }, Enumerable.Range(0, 8).Select(_ => r.Randrange(6)));
    }

    [Fact]
    public void A_style_moves_the_chances_of_a_line_the_way_it_says()
    {
        // The same turn weighed by a bot that likes cards in its hand and by one that does not: the same lines, but
        // playing nothing looks better to the first.
        double Nothing(double hoard)
        {
            var g = Ready();
            g.Players[0].Ap = 3;
            double found = -1;
            var policy = Planner.Strong(new Policy { Hoard = hoard });
            (policy.Think, policy.Wide) = (16, 0);
            var bot = new Planner(policy) { OnPlan = (_, lines) => found = lines.First(l => l.Plays == "(end the turn)").Result };
            bot.NewTurn();
            bot.Decide(g.SeenBy(0), 0);
            return found;
        }
        double plain = Nothing(0), hoards = Nothing(0.02), spends = Nothing(-0.02);
        Assert.InRange(plain, 0.01, 0.99);
        Assert.True(hoards > plain && plain > spends, $"{hoards} {plain} {spends}");
    }

    [Fact]
    public void Every_built_in_deck_has_a_measured_style_with_real_cards()
    {
        var styles = Deck.BuiltIn.Select(d => (Deck: d, Style: DeckStyle.Of(d))).ToList();
        Assert.All(styles, s =>
        {
            Assert.True(s.Style != null, s.Deck.Key + ": run krosplus sim styles");
            Assert.InRange(s.Style.Aggression, 1, 5);
            Assert.InRange(s.Style.Difficulty, 1, 5);
            Assert.All(s.Style.Favourites, c => Assert.Contains(c.Card, s.Deck.Cards));
            Assert.All(s.Style.Combos, c => { Assert.Contains(c.First, s.Deck.Cards); Assert.Contains(c.Second, s.Deck.Cards); });
        });
        // The five marks each stand for about a fifth of the decks.
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, styles.Select(s => s.Style.Aggression).Distinct().OrderBy(n => n));
        Assert.Null(DeckStyle.Of(new Deck(null, "Iop", "mine", Cards("iop_tofu"))));
    }

    [Fact]
    public void Full_Moon_lends_its_Boowolves_one_armor_however_many_there_are()
    {
        var g = Ready();                                          // recorded: match 218, turn 4
        var wolf = Put(g, 0, "Boowolf", 3, 0);
        var other = Put(g, 1, "Boowolf", 6, 0);
        var moon = Put(g, 0, "Full Moon", 2, 1);
        Assert.Equal((1, 0, 0), (g.ResistanceOf(wolf), g.ResistanceOf(moon), g.ResistanceOf(other)));
        var second = Put(g, 0, "Full Moon", 2, 2);
        Assert.Equal(1, g.ResistanceOf(wolf));
        moon.Silenced = true;
        Assert.Equal(1, g.ResistanceOf(wolf));
        second.Silenced = true;
        Assert.Equal(0, g.ResistanceOf(wolf));
    }

    [Fact]
    public void The_same_seed_gives_the_same_match()
    {
        string Log(ulong seed) => Runner.Play(new Game(Cards("cra_aggro"), Cards("sram_combo"), seed), new Bot(), new Bot(), true).LogText();
        Assert.Equal(Log(7), Log(7));
        Assert.NotEqual(Log(7), Log(8));
    }

    [Fact]
    public void Every_built_in_deck_is_one_the_game_accepts()
    {
        Assert.Equal(10, Deck.BuiltIn.Select(d => d.God).Distinct().Count());
        Assert.Equal(Deck.BuiltIn.Count, Deck.BuiltIn.Select(d => d.Key).Distinct().Count());
        Assert.All(Deck.BuiltIn.GroupBy(d => d.God), g => Assert.InRange(g.Count(), 1, 7));      // the game's page has seven places
        Assert.All(Deck.BuiltIn, d => Assert.Empty(d.NotSimulated()));
        Assert.All(Deck.BuiltIn, d => { Assert.NotEmpty(d.Author); Assert.Matches(@"^https://krosmaga\.tools/decks/view/[0-9a-f-]{36}/\d+/\d+$", d.Page); });
        foreach (var d in Deck.BuiltIn)
        {
            Assert.True(d.Problems().Count == 0, d.Key + ": " + string.Join("; ", d.Problems()));
            Assert.Contains(d.Face, d.Cards);
            Assert.All(d.Cards, c => Assert.NotNull(Registry.Trading(Registry.IdOf(c))));
        }
    }

    [Fact]
    public void A_starting_hand_names_cards_of_its_deck()
    {
        foreach (var (name, hand) in StartingHand.Known)
        {
            var deck = Deck.Find(name);
            Assert.NotNull(deck);
            Assert.Equal(name, deck!.Policy.StartingHand);
            Assert.All(hand.Only.Concat(hand.Toss).Concat(hand.WithCurve), c => Assert.Contains(c, deck.Cards));
        }
        Assert.Equal("none", Deck.PolicyFor("Xelor").StartingHand);              // not for other decks of the god
        Assert.Throws<ArgumentException>(() => new Policy().Set("starting_hand", "no_such_deck"));
    }

    [Fact]
    public void A_deck_may_choose_its_own_starting_hand()
    {
        var bot = new Bot(new Policy { StartingHand = "xelor_rollback" });
        int uid = 1000;
        List<string> Tossed(params string[] hand)
        {
            var g = new Game(Cards("xelor_rollback"), Cards("iop_tofu"), 1);
            g.Players[0].Hand.Clear();
            g.Players[0].Hand.AddRange(hand.Select(n => new Card(n, ++uid)));
            return bot.Mulligan(g, 0).Select(i => hand[i]).ToList();
        }
        Assert.Equal(new[] { "Embalming" }, Tossed("Temporal Dust", "Embalming", "Stubbyob Chopper", "Desynchronization"));
        Assert.Equal(new[] { "Desynchronization", "Hand" }, Tossed("Desynchronization", "Temporal Dust", "Hand"));
        bot.Policy.StartingHand = "none";                                        // by cost alone
        Assert.Equal(new[] { "Temporal Dust" }, Tossed("Temporal Dust", "Embalming", "Stubbyob Chopper"));
    }

    // Every card that is written in code, in matches where the rules' invariants are checked after each action.
    [Fact]
    public void Every_card_plays()
    {
        var all = Registry.Defined.Where(d => !d.Token).Select(d => d.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var dice = new Rng(5);
        for (int i = all.Count - 1; i > 0; i--) { int j = dice.Randrange(i + 1); (all[i], all[j]) = (all[j], all[i]); }
        var decks = all.Chunk(15).Where(c => c.Length == 15).Append(all.TakeLast(15).ToArray()).Select(c => c.SelectMany(n => new[] { n, n, n }).ToList()).ToList();
        var played = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
        Parallel.For(0, decks.Count * 2, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            var g = Runner.Play(new Game(decks[i % decks.Count], decks[(i * 3 + 1) % decks.Count], (ulong)i), new Bot(new Policy { Depth2 = 0 }), new Bot(new Policy { Depth2 = 0 }), true);
            Assert.True(g.Over);
            foreach (var s in g.Stats) foreach (var p in s.Played) played[p.Card] = true;
        });
        var never = all.Where(n => !played.ContainsKey(n)).ToList();
        Assert.True(never.Count < all.Count / 5, $"{never.Count} cards never played: {string.Join(", ", never)}");
    }

    [Fact]
    public void The_setup_five_dofus_three_real_and_a_reserve_AP_for_the_second_player()
    {
        var g = Ready();
        foreach (var side in g.Dofus) { Assert.Equal(5, side.Length); Assert.Equal(3, side.Count(d => d.Real)); Assert.All(side, d => Assert.Equal(5, d.Life)); }
        var fresh = new Game(Cards("cra_aggro"), Cards("cra_aggro"), 1);
        fresh.Mulligan(0, new[] { 0 }); fresh.Mulligan(1, new int[0]); fresh.Start();
        Assert.Equal((0, 1), (fresh.Players[0].Reserve, fresh.Players[1].Reserve));
        Assert.Equal((4, 4), (fresh.Players[0].Hand.Count, fresh.Players[1].Hand.Count));       // player 0 has drawn for its turn
    }

    [Fact]
    public void Two_real_Dofus_win_and_a_fake_one_widens_the_summoning_zone()
    {
        var g = Ready();
        int fake = Array.FindIndex(g.Dofus[1], d => !d.Real);
        g.DamageDofus(1, fake, 5);
        Assert.Equal(new[] { 1, 2 }, g.ZoneCols(0));
        Assert.False(g.Over);
        foreach (int r in Enumerable.Range(0, 5).Where(r => g.Dofus[1][r].Real).Take(2)) g.DamageDofus(1, r, 5);
        Assert.True(g.Over);
        Assert.Equal(0, g.Winner);
    }

    // Recorded: Remington Smisse ran up to the Dofus and did not shoot; Kokoko went to the enemy and fought it there.
    [Fact]
    public void A_minion_that_charges_does_not_shoot()
    {
        var g = Ready();
        var far = Put(g, 0, "Kokoko", 5, 1);
        var near = Put(g, 0, "Kokoko", 1, 3);
        var foe = Put(g, 1, "Maine Goon", 3, 3);
        Assert.Equal(2, g.RangeOf(far));
        int life = g.Dofus[1][1].Life;
        g.Charge(far, 2); g.Charge(near, 2);
        Assert.Equal((new Cell(7, 1), life), (far.Cell, g.Dofus[1][1].Life));
        Assert.Equal(new Cell(2, 3), near.Cell);
        Assert.Equal((-1, 2), (near.Life, foe.Life));                                // both struck
    }

    [Fact]
    public void Nomekop_Wodly_brings_cats_above_and_below_only()
    {
        var g = Ready();
        Put(g, 1, "Nun", 1, 2);
        int before = g.Minions.Count;
        Play(g, "Nomekop Wodly", new Cell(1, 1));
        Assert.Equal(before + 2, g.Minions.Count);
        Assert.NotNull(g.MinionAt(1, 0));
        Assert.Null(g.MinionAt(2, 1));
    }

    [Fact]
    public void A_minion_waits_a_turn_then_walks_its_movement()
    {
        var g = Ready();
        Play(g, "Comen Goe", new Cell(1, 0));
        var m = g.MinionAt(1, 0);
        g.Act(GameAction.End);
        Assert.Equal(1, m.Col);
        g.Act(GameAction.End); g.Act(GameAction.End);
        Assert.Equal(1 + g.MpOf(m), m.Col);
    }

    [Fact]
    public void A_curse_costs_3_and_takes_1_from_any_enemy_Dofus()
    {
        var g = Ready();
        Play(g, "Curse", default, Target.Dofus(1, 4));
        Assert.Equal(4, g.Dofus[1][4].Life);
        Assert.Equal(7, g.Players[0].Ap);
    }

    [Fact]
    public void Transcatmation_beside_a_Golden_Bow_Meow_makes_all_Golden_unless_it_is_silenced()
    {
        foreach (bool silenced in new[] { false, true })
        {
            var g = Ready();
            Put(g, 0, "Grinch", 3, 0); Put(g, 0, "Comen Goe", 3, 1);
            var golden = Put(g, 0, "Golden Bow Meow", 3, 2);
            if (silenced) g.Silence(golden);
            Play(g, "Transcatmation");
            Assert.All(g.Allies(0), m => Assert.Equal(silenced ? "Black Bow Meow" : "Golden Bow Meow", m.Card));
            Assert.Equal(3, g.Allies(0).Count);
        }
    }

    [Fact]
    public void Parched_banishes_the_last_4_cards_of_the_discard_pile()
    {
        var g = Ready();
        var target = Put(g, 1, "Bow Meow Post", 6, 2);
        g.Players[0].Discard.Clear();
        g.Players[0].Discard.AddRange(new[] { "Curse", "Orb", "Grinch", "Hunter", "Nun", "Jump" });
        Play(g, "Parched", default, target);
        Assert.Equal(new[] { "Curse", "Orb", "Parched" }, g.Players[0].Discard);
    }

    [Fact]
    public void Seeds_become_dolls_from_the_highest_column_down()
    {
        var g = Ready();
        foreach (var c in new[] { new Cell(2, 1), new Cell(4, 0), new Cell(4, 3) }) g.PlaceObject(c, "Seed", 0);
        Play(g, "Sacrificial Seeds");
        Assert.Equal(new[] { new Cell(4, 3), new Cell(4, 0), new Cell(2, 1) }, g.Allies(0).Select(m => m.Cell));
    }

    [Fact]
    public void Every_card_of_a_deck_is_played_with_its_printed_numbers()
    {
        // cards that no deck can hold, with the name of one that can
        var others = new HashSet<int> { 140, 202, 273, 387, 558, 863, 866, 1054, 1089, 1159, 1299, 1332 };
        var wrong = Registry.TradingCards.Where(c => !c.Token && !others.Contains(c.Id)).Select(c => (Card: c, Def: Registry.Get(Registry.NameOf(c.Id))))
            .Where(x => x.Card.Cost != x.Def.Cost || x.Card.IsMinion && (x.Card.Attack != x.Def.Attack || x.Card.Life != x.Def.Life || x.Card.Mp != x.Def.Mp))
            .Select(x => $"{x.Card.Id} {x.Card.Name}: {x.Card.Cost} AP {x.Card.Attack}/{x.Card.Life} mp{x.Card.Mp}, played as {x.Def.Cost} AP {x.Def.Attack}/{x.Def.Life} mp{x.Def.Mp}").ToList();
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public void Cards_that_share_a_name_are_told_apart_by_their_stars()
    {
        Assert.Equal(("Alibert#1", "Alibert#2", "Alibert#3"), (Registry.NameOf(395), Registry.NameOf(53), Registry.NameOf(221)));
        Assert.Equal("Drhellzerker@314", Registry.NameOf(314));                                         // a token has no stars
        Assert.Equal(("Drhellzerker", "Goultard@1089"), (Registry.NameOf(859), Registry.NameOf(1089)));
        // a name alone never stands for one of several levels
        Assert.False(Registry.Known("Alibert"));
        Assert.Contains("Alibert#1 (3 AP 2/4), Alibert#2", Assert.Throws<KeyNotFoundException>(() => Registry.Get("Alibert")).Message);
        Assert.False(Registry.Known("Vampyro#1"));                                                      // that character's 1 star card has another name
        Assert.DoesNotContain(Registry.TradingCards, c => !Registry.Known(Registry.NameOf(c.Id)));
        // every card is found again by its name, and no name holds two cards that differ
        foreach (var same in Registry.TradingCards.Where(c => c.Rarity == "infinite" && !c.Token && c.Id != 1089).GroupBy(c => Registry.NameOf(c.Id)))
        {
            Assert.Contains(Registry.IdOf(same.Key), same.Select(c => c.Id));
            Assert.Single(same.Select(c => (c.Cost, c.Attack, c.Life, c.Mp)).Distinct());
        }
    }

    [Fact]
    public void Adamai_keeps_its_star_level()
    {
        Assert.Equal(("Adamai#1", "Adamai#1", "Adamai#2", "Adamai#3"), (Registry.NameOf(446), Registry.NameOf(1387), Registry.NameOf(329), Registry.NameOf(1489)));
        Assert.Equal((4, 6, 8), (Registry.Get("Adamai#1").Cost, Registry.Get("Adamai#2").Cost, Registry.Get("Adamai#3").Cost));
        var g = Ready();
        Minion three = Put(g, 1, "Atcham#1", 6, 1), four = Put(g, 1, "Drheller", 6, 2);
        g.SetAttack(three, 3); g.SetAttack(four, 4);
        var targets = g.TargetsFor(0, Registry.Get("Adamai#1"));
        Assert.Contains((Target)three, targets);
        Assert.DoesNotContain((Target)four, targets);
        Assert.Contains((Target)four, g.TargetsFor(0, Registry.Get("Adamai#2")));
    }

    [Fact]
    public void A_minion_that_a_seed_kills_is_pushed_no_further()
    {
        var g = Ready();
        var m = Put(g, 1, "Gwavah", 5, 2);
        m.Life = 1;
        g.PlaceObject(new Cell(6, 2), "Seed", 0);
        g.Push(m, 3);
        Assert.False(m.OnBoard);
        Assert.Empty(g.InvariantProblems());
    }

    [Fact]
    public void Seeds_wait_in_a_reserve_beside_the_hand()
    {
        var g = Ready();
        var me = g.Players[0];
        Play(g, "Bag of Seeds");
        int hand = me.Hand.Count;
        Assert.Equal(2, me.Seeds);
        Assert.DoesNotContain(me.Hand, c => c.Name == "Seed");
        while (me.Hand.Count < Game.HAND_LIMIT) g.AddToHand(0, "Tofu");
        g.AddSeeds(0);                                              // a full hand does not matter
        Assert.Equal(3, me.Seeds);

        var cells = g.LegalActions().Where(a => a.IsSeed).Select(a => new Cell(a.Target.A, a.Target.B)).ToList();
        Assert.Equal(20, cells.Count);                              // the whole own half, columns 1 to 4
        Assert.All(cells, c => Assert.InRange(c.Col, 1, 4));
        var plant = GameAction.Plant(Target.At(3, 2));
        Assert.Equal(plant, GameAction.Parse(plant.ToString()));
        var copy = g.Clone();
        int ap = me.Ap, discard = me.Discard.Count;
        g.Act(plant);
        Assert.Equal((2, ap - 1, Game.HAND_LIMIT, discard), (me.Seeds, me.Ap, me.Hand.Count, me.Discard.Count));
        Assert.Equal("Seed", g.Objects[3, 2].Name);
        Assert.Equal(3, copy.Players[0].Seeds);
        Put(g, 0, "Letit Bloe", 4, 4);
        Assert.Throws<IllegalPlayException>(() => g.Act(GameAction.Plant(Target.At(4, 4))));   // taken
        Assert.Throws<IllegalPlayException>(() => g.Act(GameAction.Plant(Target.At(5, 2))));   // the other half
        Assert.Equal(2, me.Seeds);

        g.AddSeeds(0, 20);
        Assert.Equal(Game.SEED_LIMIT, me.Seeds);
        me.Seeds = 0;
        Assert.DoesNotContain(g.LegalActions(), a => a.IsSeed);
        Assert.Throws<IllegalPlayException>(() => g.Act(GameAction.Plant(Target.At(4, 4))));
        Assert.Empty(g.InvariantProblems());
    }

    [Fact]
    public void Larch_gains_1_AT_for_each_allied_Seed_on_the_ground()
    {
        foreach (var (cell, attack) in new[] { (new Cell(1, 3), 3 + 2), (new Cell(1, 0), 3 + 2) })      // the Seed he lands on goes after his APPEARANCE
        {
            var g = Ready();
            g.RemovePrism(0, 0);
            g.PlaceObject(new Cell(1, 0), "Seed", 0); g.PlaceObject(new Cell(4, 2), "Seed", 0); g.PlaceObject(new Cell(6, 2), "Seed", 1);
            g.AddSeeds(0);
            Play(g, "Larch", cell);
            var larch = g.Allies(0).Single();
            Assert.Equal(attack, g.AttackOf(larch));
            Play(g, "Sacrificial Seeds");                       // the Seeds go, the AT stays
            Assert.Equal(attack, g.AttackOf(larch));
        }
        var none = Ready();
        Play(none, "Larch", new Cell(1, 3));
        Assert.Equal(3, none.AttackOf(none.Allies(0).Single()));
    }

    [Fact]
    public void A_glyph_goes_on_its_owners_half_only()
    {
        var g = Ready();
        IEnumerable<int> Columns(int p) => g.TargetsFor(p, Registry.Get("Burning Glyph")).Select(t => t.A).Distinct().OrderBy(c => c);
        Assert.Equal(new[] { 1, 2, 3, 4 }, Columns(0));
        Assert.Equal(new[] { 5, 6, 7, 8 }, Columns(1));
    }

    [Fact]
    public void Nobody_strikes_back_at_a_distance_and_a_silenced_minion_has_no_range()
    {
        var g = Ready();
        var (a, b) = (Put(g, 0, "Letit Bloe", 3, 0), Put(g, 1, "Letit Bloe", 5, 0));
        g.Fight(a, b, 2);
        Assert.Equal(a.MaxLife, a.Life);
        Assert.True(b.Life < b.MaxLife);
        Assert.Equal(3, g.RangeOf(a));
        g.Silence(a);
        Assert.Equal(1, g.RangeOf(a));
        Play(g, "Golden Young Wild Boar", new Cell(1, 2));
        Assert.All(g.Minions.Where(m => m.Card == "Young Wild Sow"), m => Assert.Equal(1, g.RangeOf(m)));
        Assert.Equal(2, g.Minions.Count(m => m.Card == "Young Wild Sow"));
        g.Players[0].Hand.Clear();
        g.AddToHand(0, "Lynx Eye");
        g.Players[0].Ap = 10;
        Assert.DoesNotContain(g.LegalActions(), x => !x.IsSeed && x.Hand == 0);       // no ally with range
    }

    [Fact]
    public void Vampyro_and_the_dead_of_the_HORDE_make_cards_cheaper_wherever_they_are()
    {
        var g = Ready();
        Play(g, "Vampyro#3", new Cell(1, 0));
        var v = g.Minions.Single(m => m.Card == "Vampyro#3");
        Assert.All(g.Players[0].Deck, c => Assert.Equal(-1, c.CostDelta));
        Assert.Equal(-1, v.CostDelta);
        g.Destroy(Put(g, 0, "Bat", 1, 1));
        Assert.Equal(-2, v.CostDelta);
        var back = g.ReturnToHand(v);
        Assert.Equal(7, g.CostOf(0, back));
        g.Players[0].Ap = 10;
        g.Act(GameAction.Play(g.Players[0].Hand.IndexOf(back), new Cell(1, 0)));
        Assert.Equal(3, g.Players[0].Ap);
        Assert.Equal(-3, g.Minions.Single(m => m.Card == "Vampyro#3").CostDelta);
    }

    [Fact]
    public void A_minion_that_crossed_the_board_goes_under_the_deck()
    {
        var g = Ready();
        var m = Put(g, 0, "Vampyro#3", 8, 0);
        m.CostDelta = -2;
        int n = g.Players[0].Deck.Count;
        g.LeaveBoard(m, toDeck: true);
        Assert.Equal(n + 1, g.Players[0].Deck.Count);
        Assert.Equal(("Vampyro#3", -2), (g.Players[0].Deck[0].Name, g.Players[0].Deck[0].CostDelta));     // the next draw is the last of the list
    }

    [Fact]
    public void Three_Orbs_become_a_Golden_Orb_and_two_of_those_the_Necronomigore()
    {
        var g = Ready();
        var hand = g.Players[0].Hand;
        hand.Clear();
        for (int i = 0; i < 3; i++) g.AddToHand(0, "Orb");
        Assert.Equal(new[] { "Golden Orb" }, hand.Select(c => c.Name));
        for (int i = 0; i < 3; i++) g.AddToHand(0, "Orb");
        Assert.Equal(new[] { "Necronomigore" }, hand.Select(c => c.Name));
        Play(g, "Necronomigore", target: Target.Dofus(0, 1));
        Assert.Empty(hand.Where(c => c.Name == "Necronomigore"));
        Assert.DoesNotContain("Necronomigore", g.Players[0].Discard);       // or another card could fetch it back
        for (int turn = 1; turn <= 6; turn++)
        {
            Assert.DoesNotContain("from Necronomigore", g.LogText());
            g.Act(GameAction.End);
            if (g.Phase == "play") g.Act(GameAction.End);
        }
        Assert.All(g.Dofus[1], d => Assert.Equal(0, d.Life));                // 5 to each of them
    }

    [Fact]
    public void A_copy_plays_on_without_touching_the_match()
    {
        var g = Ready();
        Put(g, 1, "Grinch", 6, 1);
        string before = g.Render(0) + g.LogText();
        var copy = g.Clone();
        Play(copy, "Die Alright");
        copy.Act(GameAction.End);
        Assert.Equal(before, g.Render(0) + g.LogText());
    }

    [Fact]
    public void An_action_reads_back_from_its_text()
    {
        var g = Ready();
        Put(g, 1, "Grinch", 6, 1); Put(g, 0, "Grinch", 3, 1);
        foreach (var a in g.LegalActions(true)) Assert.Equal(a, GameAction.Parse(a.ToString()));
    }

    [Fact]
    public void An_illegal_play_is_refused_and_changes_nothing()
    {
        var g = Ready();
        Put(g, 0, "Grinch", 1, 0);
        g.Players[0].Hand.Clear();
        g.AddToHand(0, "Comen Goe");
        Assert.Throws<IllegalPlayException>(() => g.Act(GameAction.Play(0, new Cell(1, 0))));
        Assert.Throws<IllegalPlayException>(() => g.Act(GameAction.Play(0, new Cell(5, 0))));
        Assert.Equal(10, g.Players[0].Ap);
        Assert.Single(g.Players[0].Hand);
    }

    [Fact]
    public void A_card_set_added_from_outside_plays()
    {
        Registry.Add(new CardSet { Name = "test", Cards = { new CardDef("Test Bolt", 1) { Target = "minion", OnPlay = (game, ctx) => game.DealDamage(ctx.Target, 2, "Test Bolt") } } });
        var g = Ready();
        var m = Put(g, 1, "Bow Meow Post", 6, 2);
        Play(g, "Test Bolt", default, m);
        Assert.Equal(3, m.Life);
    }

    [Fact]
    public void An_effect_on_many_goes_from_the_front_of_the_active_player_back()
    {
        foreach (int p in new[] { 0, 1 })
        {
            var g = Ready(p);
            foreach (var (c, r) in new[] { (3, 1), (6, 2), (3, 4), (5, 0) }) Put(g, 1 - p, "Tofu", c, r);
            var cells = g.Enemies(p).Select(m => (m.Col, m.Row)).ToList();
            Assert.Equal(p == 0 ? new[] { (6, 2), (5, 0), (3, 4), (3, 1) } : new[] { (3, 1), (3, 4), (5, 0), (6, 2) }, cells);
        }
    }

    [Fact]
    public void Cards_point_only_where_the_game_lets_them()
    {
        var g = Ready();
        var (own, foe, wall) = (Put(g, 0, "Tofu", 2, 0), Put(g, 1, "Tofu", 6, 0), Put(g, 0, "Eliacube", 3, 2));
        List<Target> Of(string name) => g.TargetsFor(0, Registry.Get(name));
        Assert.DoesNotContain(Target.Of(foe), Of("Iop's Strength"));
        Assert.Contains(Target.Of(own), Of("Iop's Strength"));
        Assert.DoesNotContain(Target.Of(wall), Of("Charge"));                        // it cannot charge
        Assert.All(Of("Weakening Trap"), t => Assert.True(t.Kind == 'c' && t.A <= 4));
        // legal but pointless: not offered, yet a player may do it
        Play(g, "Burning Arrow", target: own);
        Assert.DoesNotContain(own, g.Minions);
    }

    [Fact]
    public void A_trap_waits_for_an_enemy()
    {
        var g = Ready();
        Play(g, "Weakening Trap", target: Target.At(3, 1));
        var own = Put(g, 0, "Letit Bloe", 2, 1);
        g.MoveTo(own, new Cell(3, 1));
        Assert.NotNull(g.Objects[new Cell(3, 1)]);
        g.RemoveFromBoard(own);
        var foe = Put(g, 1, "Letit Bloe", 4, 1);
        g.MoveTo(foe, new Cell(3, 1));
        Assert.Equal(1, foe.Attack);
        Assert.Null(g.Objects[new Cell(3, 1)]);
    }

    [Fact]
    public void Brotherhood_discards_the_copies_of_the_chosen_minion()
    {
        var g = Ready();
        var (one, _) = (Put(g, 1, "Tofu", 7, 0), Put(g, 1, "Letit Bloe", 7, 1));
        int i = 0;
        foreach (var n in new[] { "Tofu", "Tofu", "Letit Bloe" }) g.Players[1].Deck[++i] = new Card(n, 900 + i);
        int bloe = g.Players[1].Deck.Count(c => c.Name == "Letit Bloe");
        Play(g, "Count Harebourg#1", new Cell(1, 0), one);
        Assert.DoesNotContain(g.Players[1].Deck, c => c.Name == "Tofu");
        Assert.Equal(bloe, g.Players[1].Deck.Count(c => c.Name == "Letit Bloe"));
        Assert.Equal(2, g.Players[1].Discard.Count(n => n == "Tofu"));
    }

    [Fact]
    public void A_Nox_silenced_while_it_dies_keeps_the_reserve()
    {
        foreach (var victim in new[] { "Belgodass", "Tofu" })
        {
            var g = Ready();
            var nox = Put(g, 1, "Nox#2", 6, 1);
            Put(g, 0, victim, 2, 2);
            g.Players[1].Reserve = 6;
            g.DealDamage(nox, 20);
            Assert.Empty(g.Minions);
            Assert.Equal(victim == "Belgodass" ? 6 : 0, g.Players[1].Reserve);
        }
    }

    [Fact]
    public void An_Enutrof_and_a_Drheller_become_one()
    {
        var g = Ready();
        var d = Put(g, 0, "Young Drheller", 2, 0);
        Play(g, "Golgor", new Cell(1, 0), d);
        var m = Assert.Single(g.Minions);
        Assert.Equal(("Drhellzerker", 4 + 2, 6 + 1), (m.Card, m.Attack, m.Life));
    }

    [Fact]
    public void Every_card_of_the_game_has_its_effect()
    {
        Assert.Empty(Registry.TradingCards.Select(c => Registry.NameOf(c.Id)).Distinct().Where(n => Registry.Get(n).EffectIgnored));
    }

    [Fact]
    public void A_played_spell_lies_in_the_discard_pile_for_those_who_answer_it()
    {
        var g = Ready();
        var thief = Put(g, 1, "Scoundrel", 7, 1);
        thief.Life = 1;
        g.Players[0].Discard.Clear();
        g.Players[0].Ap = 12;
        Play(g, "Die Alright");
        Assert.Contains(g.Players[1].Hand, c => c.Name == "Die Alright");
        Assert.Empty(g.Players[0].Discard);
    }

    [Fact]
    public void Prisms_can_be_worth_nothing_or_twice_and_can_be_pulled_over()
    {
        var g = Ready();
        for (int r = 0; r < Game.ROWS; r++) g.Prisms[0][r] = g.Prisms[1][r] = true;
        g.Players[0].Reserve = 0;
        var twice = Put(g, 0, "Count Harebourg#2", 3, 1);
        Put(g, 0, "Tofu", 1, 0);
        Assert.Equal(2, g.Players[0].Reserve);
        var off = Put(g, 1, "White Larva", 6, 1);
        Put(g, 0, "Tofu", 1, 4);
        Assert.Equal((2, false), (g.Players[0].Reserve, g.Prisms[0][4]));
        g.RemoveFromBoard(off); g.RemoveFromBoard(twice);

        Play(g, "Attraction");
        Assert.DoesNotContain(true, g.Prisms[1]);
        Assert.Equal("AP Prism", g.Objects[new Cell(2, 0)].Name);                  // stopped by the Tofu on 1,0
        g.Players[0].Reserve = 0;
        g.MoveTo(g.MinionAt(1, 0), new Cell(2, 0));
        Assert.Equal(1, g.Players[0].Reserve);
    }

    [Fact]
    public void Badenalty_hits_the_Dofus_of_his_row_for_each_enemy_prism()
    {
        var g = Ready();
        g.Prisms[1][0] = g.Prisms[0][2] = true;
        Put(g, 0, "Badenalty", 3, 3);
        g.RemovePrism(0, 2, 0);
        g.RemovePrism(1, 0, 0);
        Assert.Equal((5, 4), (g.Dofus[1][2].Life, g.Dofus[1][3].Life));
    }

    [Fact]
    public void Costs_can_be_nothing_for_a_turn_or_cards_of_the_discard_pile()
    {
        var g = Ready();
        g.AddToHand(0, "Golgor");
        g.Players[0].Ap = 12;
        Play(g, "Cottonsock");
        Assert.All(g.Players[0].Hand, c => Assert.Equal(0, g.CostOf(0, c)));
        Assert.True(g.CostOf(0, g.AddToHand(0, "Golgor")) > 0);

        g = Ready();
        g.Players[0].Ap = 2;
        Play(g, "Eternal Rest");
        g.Players[0].Discard.Clear();
        g.Players[0].Discard.AddRange(new[] { "Tofu", "Tofu", "Tofu", "Tofu", "Bat" });
        Play(g, "Young Drheller", new Cell(1, 0));
        Assert.Equal(5 - g.Def("Young Drheller").Cost, g.Players[0].Discard.Count);
        Assert.Equal(0, g.Players[0].Ap);
        g.Players[0].Discard.Clear();
        g.AddToHand(0, "Golgor");
        Assert.False(g.Playable(0, g.Players[0].Hand[^1]));
        g.Act(GameAction.End);
        Assert.False(g.PaysWithPile(0));
    }

    [Fact]
    public void The_dead_may_go_to_a_hand_a_deck_or_nowhere()
    {
        var g = Ready();
        g.Players[0].Hand.Clear(); g.Players[0].Discard.Clear();
        var (a, b, c) = (Put(g, 0, "Tofu", 2, 0), Put(g, 0, "Letit Bloe", 2, 1), Put(g, 0, "Tofu", 2, 2));
        Play(g, "Eniraser", target: a);
        Play(g, "Burying", target: b);
        g.Players[0].Discard.Clear();
        g.Destroy(a); g.Destroy(b);
        Assert.Equal("Tofu", Assert.Single(g.Players[0].Hand).Name);
        Assert.Equal("Letit Bloe", g.Players[0].Deck[^1].Name);
        Assert.Empty(g.Players[0].Discard);
        Put(g, 1, "Necro Drheller", 7, 3);
        g.Destroy(c);
        Assert.Empty(g.Players[0].Discard);
        g.Players[0].Discard.Add("Pruned Rat");
        g.Destroy(Put(g, 0, "Ratou", 2, 0));
        Assert.Contains(g.Players[0].Hand, x => x.Name == "Pruned Rat");
    }

    [Fact]
    public void Heals_hurt_with_a_Bloodsucker_Tsu_Tsu_and_a_Blood_Tie_takes_the_damage_of_a_Dofus()
    {
        var g = Ready();
        var golem = Put(g, 0, "Golgor", 3, 0);
        Play(g, "Blood Tie", target: golem);
        int row = Enumerable.Range(0, Game.ROWS).Single(r => g.Dofus[0][r].Counters.On("blood_tie"));
        Assert.False(g.DamageDofus(0, row, 2));
        Assert.Equal((5, 4), (g.Dofus[0][row].Life, golem.Life));
        Put(g, 1, "Bloodsucker Tsu Tsu", 7, 0);
        g.Heal(golem, 1);
        Assert.Equal(3, golem.Life);
    }

    [Fact]
    public void Armor_that_lasts_as_long_as_another_is_there()
    {
        var g = Ready();
        var gobbly = Put(g, 0, "Black Gobbly", 2, 0);
        Assert.Equal(0, gobbly.Armor);
        var white = Put(g, 0, "White Gobbly", 2, 1);
        Assert.Equal(1, gobbly.Armor);
        g.Destroy(white);
        Assert.Equal(0, gobbly.Armor);
        // a family can be given
        var flea = Put(g, 0, "Fleeflee", 3, 3);
        flea.Joined = new HashSet<string> { "gobbal" };
        Assert.True(g.HasTag(flea, "gobbal"));
    }

    [Fact]
    public void The_King_of_the_Striches_keeps_them_in_their_row()
    {
        for (int king = 0; king < 2; king++)
        {
            var g = Ready();
            var strich = Put(g, 1, "Strichon", 6, 2);
            if (king == 1) Put(g, 1, "King of the Striches", 8, 0);
            Play(g, "Letit Bloe", new Cell(1, 0));
            Assert.Equal(king == 1, strich.Row == 2);
        }
    }

    [Fact]
    public void Rollback_lets_everybody_charge_before_the_match_is_decided()
    {
        var g = Ready();
        for (int r = 0; r < Game.ROWS; r++) { g.Dofus[1][r].Real = r < 3; g.Dofus[1][r].Life = 1; }
        for (int r = 0; r < 4; r++) Put(g, 0, "Letit Bloe", 7, r);
        g.Players[0].Reserve = 3;
        Play(g, "Rollback");
        Assert.Equal(0, g.Winner);
        Assert.Equal(4, g.Dofus[1].Count(d => d.Destroyed));
    }

    [Fact]
    public void An_Evil_Dandelion_answers_the_hit_that_kills_it()
    {
        var g = Ready();
        var evil = Put(g, 1, "Evil Dandelion", 6, 3);
        g.DealDamage(evil, 9);
        Assert.Equal(("Downy Dandelion", false), (g.MinionAt(4, 3)?.Card, evil.OnBoard));
    }

    [Fact]
    public void The_bot_keeps_its_traps_while_the_opponents_hand_is_full()
    {
        foreach (int held in new[] { 10, 6 })
        {
            var g = Ready();
            foreach (var pl in g.Players) pl.Hand.Clear();
            g.AddToHand(0, "Lethal Trap");
            while (g.Players[1].Hand.Count < held) g.AddToHand(1, "Parched");
            g.Players[0].Ap = 2;
            foreach (var bot in new[] { new Bot(new Policy { Depth2 = 0 }), Planner.Opponent(new Policy()) })
            {
                var pick = bot.Decide(g, 0);
                if (held == 10) Assert.Null(pick);
            }
        }
    }

    [Fact]
    public void Dofus_that_trade_places_take_everything_along()
    {
        var g = Ready();
        g.Dofus[1][2].Life = 3;
        bool real = g.Dofus[1][2].Real;
        Play(g, "Ush#3", new Cell(1, 0), Target.Dofus(1, 2));
        Assert.Equal((3, real, 2), (g.Dofus[1][0].Life, g.Dofus[1][0].Real, g.Dofus[1][0].Home));
    }

    [Fact]
    public void Eternity_puts_all_spells_back_and_brings_the_minions_that_are_left()
    {
        var g = Ready();
        var pl = g.Players[0];
        pl.Hand.Clear();
        foreach (var n in new[] { "Curse", "Parched", "Tofu" }) g.AddToHand(0, n);
        pl.Deck = new List<Card> { new("Parched", 900), new("Golgor", 901), new("Parched", 902) };
        Play(g, "Eternity");
        Assert.Equal(new[] { "Golgor", "Tofu" }, pl.Hand.Select(c => c.Name).OrderBy(n => n));
        Assert.Equal(4, pl.Deck.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_planner_does_not_depend_on_threads_nor_on_what_is_hidden(bool strong)
    {
        var policy = strong ? Planner.Strong(new Policy()) : new Policy { Think = 24, Beam = 3, Lines = 5 };
        for (ulong seed = 1; seed < 4; seed++)
        {
            var g = Ready(0, seed);
            for (int turn = 0; turn < 6; turn++) { Runner.TakeTurn(g, new Bot()); }
            if (g.Phase != "play") continue;
            int p = g.Active;
            // as in a match: what it may see. A copy of the match itself has its decks in another order.
            string Pick(Game on, int threads) { var x = new Planner(policy) { Threads = threads }.Decide(on.SeenBy(p), p); return x == null ? "end" : x.UseReserve + " " + g.DescribeAction(x.Action, p); }
            var first = Pick(g, 1);
            Assert.Equal(first, Pick(g, 3));
            var other = g.Clone(g.Seed);
            foreach (var c in other.Players[1 - p].Hand.Concat(other.Players[1 - p].Deck).Where(c => !c.Shown)) { c.Name = "Comen Goe"; c.CostSet = null; }
            Assert.Equal(first, Pick(other, 1));
        }
    }

    [Fact]
    public void A_minion_never_points_at_the_cell_it_will_stand_on()
    {
        var g = Ready();
        g.Players[0].Hand.Clear();
        g.AddToHand(0, "Chafer Archer");
        g.Players[0].Ap = 5;
        var plays = g.LegalActions().Where(a => a.Kind == ActionKind.Play).ToList();
        Assert.NotEmpty(plays);
        Assert.DoesNotContain(plays, a => a.Target.Equals(Target.At(a.Cell)));
        var cell = plays[0].Cell;
        Assert.Throws<IllegalPlayException>(() => g.Act(GameAction.Play(0, cell, Target.At(cell))));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void The_bot_thinks_of_the_cell_right_in_front(int p)
    {
        var g = Ready(p);
        g.Players[p].Hand.Clear();
        g.AddToHand(p, "Chafer Archer");
        g.Players[p].Ap = 5;
        var bot = new Bot();
        List<Bot.Scored> scored = null;
        bot.OnDecision = (_, s) => scored ??= s;
        bot.Decide(g, p);
        foreach (var cell in scored.Select(s => s.Action.Cell).Distinct())
            Assert.Contains(scored, s => s.Action.Cell.Equals(cell) && s.Action.Target.Equals(Target.At(new Cell(cell.Col + (p == 0 ? 1 : -1), cell.Row))));
    }

    [Fact]
    public void The_planner_keeps_to_its_plan_without_a_play_that_is_refused()
    {
        var policy = Planner.Strong(new Policy());
        (policy.Think, policy.Wide, policy.WideWorlds, policy.Lines) = (8, 12, 1, 4);
        int thought = 0, played = 0;
        var refused = new List<string>();
        for (int k = 0; k < 6; k++)
        {
            var bots = Enumerable.Range(0, 2).Select(_ => new Planner(policy) { OnPlan = (_, _) => thought++ }).ToArray();
            var g = new Game(Deck.BuiltIn[k * 4].Cards, Deck.BuiltIn[k * 4 + 1].Cards, (ulong)k + 40);
            for (int p = 0; p < 2; p++) g.Mulligan(p, new int[0]);
            g.Start();
            while (g.Phase == "play") played += Runner.Steps(g, bots[g.Active], refused.Add).Count();
        }
        Assert.Empty(refused);
        Assert.True(thought < played, $"{thought} times thought for {played} plays and ends of turns");
    }

    [Fact]
    public void The_planner_thinks_again_when_a_fallen_Dofus_is_not_as_it_guessed()
    {
        var print = typeof(Planner).GetMethod("Print", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        var g = Ready();
        var other = g.Clone(g.Seed);
        string Print(Game x) => (string)print.Invoke(null, new object[] { x });
        Assert.Equal(Print(g), Print(other));
        foreach (var (x, real) in new[] { (g, true), (other, false) }) { var d = x.Dofus[1][0]; (d.Destroyed, d.Revealed, d.Real) = (true, true, real); }
        Assert.NotEqual(g.ZoneWidth(0), other.ZoneWidth(0));                     // a fake one leaves more room to summon
        Assert.NotEqual(Print(g), Print(other));
    }

    [Theory]
    [InlineData("Lethargy Glyph")]
    [InlineData("Retreat Glyph")]
    [InlineData("Burning Glyph")]
    [InlineData("Death Glyph")]
    public void The_bot_keeps_a_Glyph_that_would_hit_nobody(string glyph)
    {
        List<Bot.Scored> Thought(Action<Game> with)
        {
            var g = Ready();
            g.Players[0].Hand.Clear();
            g.AddToHand(0, glyph);
            g.Players[0].Ap = 7;
            Put(g, 1, "Goultard#1", 8, 2);                     // far away
            with(g);
            var scored = new List<Bot.Scored>();
            new Bot { OnDecision = (_, s) => scored.AddRange(s) }.Decide(g, 0);
            return scored.Where(s => s.Card.Name == glyph).ToList();
        }
        Assert.Empty(Thought(_ => { }));
        Assert.All(Thought(g => Put(g, 1, "Tofu", 4, 1)), s => Assert.True(Math.Abs(s.Action.Target.A - 4) <= 1 && Math.Abs(s.Action.Target.B - 1) <= 1));
        Assert.NotEmpty(Thought(g => Put(g, 1, "Tofu", 4, 1)));
        Assert.All(Thought(g => Put(g, 0, "Jade", 1, 3)), s => Assert.Equal(3, s.Action.Target.B));        // armor for the Feca behind it
        Assert.NotEmpty(Thought(g => Put(g, 0, "Jade", 1, 3)));
        Assert.NotEmpty(Thought(g => { while (g.Players[0].Hand.Count < 9) g.AddToHand(0, "Parched"); }));     // the hand is about to overflow
    }

    [Fact]
    public void The_planner_takes_a_win()
    {
        var g = Ready();
        for (int r = 0; r < 5; r++) { var d = g.Dofus[1][r]; (d.Revealed, d.Real) = (true, r < 3); if (r == 0) d.Destroyed = true; }
        g.Dofus[1][1].Life = 1;
        g.Players[0].Hand.Clear();
        foreach (var n in new[] { "Tofu", "Curse", "Sylvan Power" }) g.AddToHand(0, n);
        Runner.TakeTurn(g, new Planner(new Policy { Think = 12 }));
        Assert.Equal(0, g.Winner);
    }

    // Reported: with 10 AP it held both Curses, then put Ertan Knapz down between them, who suffers for every card played after him.
    [Fact]
    public void The_planner_plays_its_Curses_before_the_rest_and_does_not_put_off_a_likely_win()
    {
        for (ulong seed = 1; seed < 6; seed++)
        {
            var g = Ready(0, seed);
            for (int r = 0; r < 5; r++) { var d = g.Dofus[1][r]; (d.Revealed, d.Destroyed, d.Real) = (r is 2 or 3, r is 2 or 3, r is 0 or 2 or 4); }
            g.Dofus[1][0].Life = 2;
            foreach (var pl in g.Players) pl.Hand.Clear();
            foreach (var n in new[] { "Prince Lackbeard", "Curse", "Ertan Knapz", "Curse", "Glai" }) g.AddToHand(0, n);
            (g.Players[0].Ap, g.Players[0].Reserve) = (10, 0);
            var bot = new Planner(Planner.Strong(new Policy()));
            for (int i = 0; i < 2; i++)
            {
                var pick = bot.Decide(g.SeenBy(0), 0);
                Assert.Equal("Curse", g.CardOf(0, pick.Action).Name);
                g.Act(pick.Action, pick.Choices);
            }
            Assert.Equal(0, g.Winner);
        }
    }

    // Reported: about to lose whatever it did, it gave the attack of its Red Piwi to a minion of the player.
    [Fact]
    public void The_planner_does_not_help_the_enemy_in_a_lost_match()
    {
        for (ulong seed = 1; seed < 9; seed++)
        {
            var g = Ready(0, seed);
            for (int r = 0; r < 5; r++)
            {
                var (mine, theirs) = (g.Dofus[0][r], g.Dofus[1][r]);
                (mine.Real, mine.Revealed, mine.Destroyed, mine.Life) = (r is 0 or 1 or 3, r == 3, r > 2, new[] { 5, 1, 2, 0, 0 }[r]);
                (theirs.Real, theirs.Revealed, theirs.Destroyed, theirs.Life) = (r is 1 or 3 or 4, r != 2, r is 0 or 2, r is 0 or 2 ? 0 : 5);
            }
            foreach (var (name, col, row) in new[] { ("Tormented Lily", 2, 0), ("Untamed Recruit", 7, 0), ("Bow Meow Post", 6, 1), ("Baby Puddly", 1, 2), ("Eliacube", 6, 4), ("Baby Puddly", 7, 4) }) Put(g, 1, name, col, row);
            foreach (var pl in g.Players) pl.Hand.Clear();
            foreach (var n in new[] { "Comen Goe", "Red Piwi" }) g.AddToHand(0, n);
            (g.Players[0].Ap, g.Players[0].Reserve) = (10, 0);
            var bot = new Planner(Planner.Strong(new Policy()));
            var played = new List<string>();
            while (bot.Decide(g.SeenBy(0), 0) is Pick pick)
            {
                played.Add(g.DescribeAction(pick.Action, 0));
                if (pick.Action.Target.Kind == 'm') Assert.True(g.MinionByUid(pick.Action.Target.A).Owner == 0, $"seed {seed}: {string.Join(", ", played)}");
                g.Act(pick.Action, pick.Choices);
            }
            Assert.True(played.Count >= 2, $"seed {seed}: {string.Join(", ", played)}");      // it does not give up either
        }
    }

    [Fact]
    public void A_poisoned_minion_is_judged_by_what_is_left_of_it_at_the_Dofus()
    {
        var g = Ready();
        var far = Put(g, 0, "Kamasutar", 2, 4);
        var near = Put(g, 0, "Kamasutar", 7, 1);
        Assert.Equal((6, 6), (g.LastsFor(far), g.LastsFor(near)));
        foreach (var m in new[] { far, near }) m.Counters["attached"] = "Gangreed";
        Assert.Equal((0, 5), (g.LastsFor(far), g.LastsFor(near)));
        near.Counters["attached"] = "Gangreed,Gangreed";
        Assert.Equal(4, g.LastsFor(near));
        double before = Bot.Evaluate(g, 0, new Policy());
        far.Counters["attached"] = "";
        Assert.True(Bot.Evaluate(g, 0, new Policy()) > before);
    }

    // The game lets a player aim at more than the bots try: whatever is legal must play.
    [Fact]
    public void Every_card_plays_on_every_target_the_game_allows()
    {
        Game Table()
        {
            var g = Ready();
            g.Players[0].Discard.AddRange(Enumerable.Repeat("Tofu", 12));
            Put(g, 0, "Tofu", 3, 1); Put(g, 1, "Tofu", 6, 3); Put(g, 0, "Kamasutar", 2, 4); Put(g, 1, "Goultard#1", 7, 0);
            foreach (var side in g.Dofus) side[2].Life = 2;
            return g;
        }
        var wrong = new List<string>(); int tried = 0;
        foreach (var d in Registry.Defined.Where(d => !d.Token))
        {
            var table = Table();
            var cells = d.IsMinion ? table.CellsFor(0, d) : new List<Cell> { default };
            if (cells.Count == 0) continue;
            var targets = table.Minions.Select(m => (Target)m).Concat(from o in new[] { 0, 1 } from r in Enumerable.Range(0, Game.ROWS) select Target.Dofus(o, r)).Append(Target.None).ToList();
            for (int i = 0; i < targets.Count; i++)
            {
                var g = Table();
                g.Players[0].Hand.RemoveAt(0);
                g.AddToHand(0, d.Name);
                var target = i < table.Minions.Count ? (Target)g.Minions[i] : targets[i];
                var play = GameAction.Play(g.Players[0].Hand.Count - 1, cells[0], target);
                try { g.CheckPlay(0, play); } catch (IllegalPlayException) { continue; }
                tried++;
                try { g.Act(play); foreach (var p in g.InvariantProblems()) wrong.Add($"{d.Name} on {target.Kind}{target.A}{target.B}: {p}"); }
                catch (Exception e) when (e is not IllegalPlayException) { wrong.Add($"{d.Name} on {target.Kind}{target.A}{target.B}: {e.GetType().Name}"); }
            }
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        Assert.True(tried > 1000, tried + " tried");
    }

    [Fact]
    public void Fortifying_Word_heals_a_Dofus_or_a_minion()
    {
        var g = Ready();
        g.Dofus[0][1].Life = 1;
        Play(g, "Fortifying Word", default, Target.Dofus(0, 1));
        Assert.Equal(3, g.Dofus[0][1].Life);
        var m = Put(g, 0, "Kamasutar", 2, 2);
        m.Life = 1;
        g.Players[0].Ap = 10;
        Play(g, "Fortifying Word", default, m);
        Assert.Equal(3, m.Life);
    }

    [Fact]
    public void The_network_tells_who_is_ahead_whichever_side_it_sees()
    {
        var net = Net.BuiltIn;
        Assert.Equal((0, 1), (net.Card(""), net.Card("a card of the next extension")));
        Assert.True(net.Card("Comen Goe") > 1);
        double Ahead(int p, int winner)
        {
            var g = Ready(p, 5);
            foreach (int r in new[] { 0, 1 }) { var d = g.Dofus[1 - winner][r]; (d.Revealed, d.Real, d.Life) = (true, true, 1); }
            Put(g, winner, "Goultard#1", winner == 0 ? 4 : 5, 2);
            return net.LogOdds(g, p);
        }
        foreach (int p in new[] { 0, 1 }) Assert.True(Ahead(p, p) > 1 && Ahead(p, 1 - p) < -1, $"player {p}: {Ahead(p, p)} ahead, {Ahead(p, 1 - p)} behind");
    }

    [Fact]
    public void A_turn_ends_in_time_and_the_next_one_gets_new_time()
    {
        var policy = Planner.Strong(new Policy());
        policy.Think = 100000;                           // minutes, if nothing stopped it
        var bot = new Planner(policy) { TurnMs = 400 };
        var g = Ready();
        int thought = 0;
        for (int turn = 0; turn < 3; turn++)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Runner.TakeTurn(g, bot);
            Assert.InRange(clock.ElapsedMilliseconds, 0, 15000);             // wide: other tests run at the same time
            if (clock.ElapsedMilliseconds >= 100) thought++;
        }
        Assert.InRange(thought, 2, 3);                                       // a turn with a single thing to do takes no time
    }

    sealed class Watched : Game
    {
        public readonly List<string> Moves = new();
        public Watched() : base(Cards("ecaflip_hunter"), Cards("iop_tofu"), 3) { }
        protected override void Advance(Minion m, int steps, string label = null) { Moves.Add(m.Card); base.Advance(m, steps, label); }
    }

    // Recorded twice: the front minion is looked for again after each walk.
    [Fact]
    public void A_minion_that_charged_during_the_walk_may_walk_earlier()
    {
        var g = new Watched();
        g.Mulligan(0, new int[0]); g.Mulligan(1, new int[0]); g.Start();
        while (g.Active != 0) g.Act(GameAction.End);
        foreach (var m in new[] { Put(g, 0, "Golgor", 5, 4), Put(g, 0, "Skidmonk", 4, 0), Put(g, 0, "Chorizo the Chump", 3, 2) }) m.EnteredTurn = g.TurnId - 1;
        Put(g, 1, "Baby Tofu", 6, 4);
        g.Moves.Clear();
        g.Act(GameAction.End);
        Assert.Equal(new[] { "Golgor", "Chorizo the Chump", "Chorizo the Chump", "Skidmonk" }, g.Moves);      // it charges, then walks
    }

    // Recorded: Forbank (2, and 1 from a Skidmonk) and a drheller of 3 make one of 6, which gets the 1 again.
    [Fact]
    public void A_merge_adds_the_attack_that_the_newcomer_shows()
    {
        var g = Ready();
        Put(g, 0, "Skidmonk", 3, 3);
        var d = Put(g, 0, "Armored Young Drheller", 2, 0);
        Play(g, "Forbank", new Cell(1, 0), d);
        var made = Assert.Single(g.Minions, m => m.Card == "Drhellzerker");
        Assert.Equal((2 + 1 + d.Def.Attack + 1), g.AttackOf(made));
    }

    // What the client lets a player point at must reach the card.
    [Fact]
    public void Every_card_that_the_client_lets_point_somewhere_takes_a_target()
    {
        var deaf = new List<string>();
        foreach (var name in Registry.Defined.Select(d => d.Name).Distinct())
        {
            var d = Registry.Get(name);
            if (d.Token || d.Aim == 7 && d.Keywords.Contains("necro")) continue;             // NECRO: GameAction.Reveal
            if (d.Aim > 0 && d.Target == null && d.TargetsFrom == null && !d.AnyCell && !(d.IsMinion && (d.Aim == 119 || d.Aim == 5 && d.Tags.Contains("forgotten"))))
                deaf.Add($"{name} {(d.IsMinion ? "m" : "s")}{d.Aim}");
        }
        Assert.True(deaf.Count == 0, string.Join("; ", deaf));
    }

    // Recorded: the only one of 24 hits on a Mummy that gave no AP to the reserve.
    [Fact]
    public void Life_that_drops_to_1_is_no_damage()
    {
        var g = Ready();
        var mummy = Put(g, 1, "Mummy", 6, 2);
        int had = g.Players[1].Reserve;
        Play(g, "Sellor Noob", new Cell(1, 1), mummy);
        Assert.Equal((1, had), (mummy.Life, g.Players[1].Reserve));
        g.DealDamage(mummy, 1, "a test");
        Assert.Equal(had + 1, g.Players[1].Reserve);
    }

    [Fact]
    public void A_Pruned_Rat_comes_back_when_it_dies_itself()
    {
        var g = Ready();
        var rat = Put(g, 0, "Pruned Rat", 4, 2);
        g.DealDamage(rat, 9, "a test");
        Assert.Contains(g.Players[0].Hand, x => x.Name == "Pruned Rat");
        Assert.DoesNotContain("Pruned Rat", g.Players[0].Discard);
    }

    [Fact]
    public void What_a_minion_turns_into_does_not_walk_a_second_time()
    {
        var g = Ready();
        while (g.Active != 0) g.Act(GameAction.End);
        Put(g, 0, "Alpha Boowolf", 1, 2).EnteredTurn = g.TurnId - 1;
        Put(g, 1, "Tofu", 5, 2);
        g.Act(GameAction.End);
        Assert.Equal("Boowerewolf", g.Minions.Single(m => m.Owner == 0).Card);
        Assert.Equal(4, g.Minions.Single(m => m.Owner == 0).Col);
    }

    [Fact]
    public void Tamma_Hok_is_gone_before_the_spell_does_anything()
    {
        var g = Ready();
        Put(g, 0, "Tamma Hok", 7, 0);
        var foe = Put(g, 1, "Mummy", 6, 2);
        Play(g, "Piercing Arrow", target: foe);
        Assert.DoesNotContain(g.Minions, m => m.Card == "Tamma Hok");
    }

    [Fact]
    public void GM_Wabbit_counts_its_own_death()
    {
        var g = Ready();
        g.Players[0].Hand.Clear();
        g.Destroy(Put(g, 0, "GM Wabbit", 4, 2));
        Assert.Equal("Boney Wabbit", Assert.Single(g.Players[0].Hand).Name);
    }

    // Recorded with Camouflage on both sides; no irremovable minion was moved in any match.
    [Fact]
    public void No_card_moves_an_irremovable_minion_and_it_still_walks()
    {
        var g = Ready();
        while (g.Active != 0) g.Act(GameAction.End);
        var m = Put(g, 0, "Tofu", 2, 2);
        m.EnteredTurn = g.TurnId - 1;
        g.GiveKeyword(m, "irremovable");
        g.Charge(m, 2); g.Push(m, 1); g.Teleport(m, 2);
        Assert.False(g.ChangeRow(m));
        Assert.Equal(new Cell(2, 2), m.Cell);
        g.Act(GameAction.End);
        Assert.True(m.Col > 2);
    }

    [Fact]
    public void A_White_Larva_takes_its_own_prism_and_stops_the_others()
    {
        var g = Ready();
        while (g.Active != 0) g.Act(GameAction.End);
        int curse = Array.IndexOf(Game.PRISM_ROWS, "Curse");
        g.Players[0].Hand.Clear();
        for (int r = 0; r < Game.ROWS; r++) g.Prisms[0][r] = true;
        Play(g, "White Larva", new Cell(1, curse));
        Assert.Equal("Curse", Assert.Single(g.Players[0].Hand).Name);
        int had = g.Players[0].Reserve, other = Enumerable.Range(0, Game.ROWS).First(r => r != curse);
        Play(g, "Baby Tofu", new Cell(1, other));
        Assert.Equal(had, g.Players[0].Reserve);
        Assert.Single(g.Players[0].Hand);
        Assert.False(g.Prisms[0][other]);
    }

    // Recorded with Attraction: the prisms stop before the player's own ones, and who walks there collects them.
    [Fact]
    public void Attracted_prisms_lie_on_the_way_until_a_minion_takes_them()
    {
        var g = Ready();
        while (g.Active != 0) g.Act(GameAction.End);
        for (int p = 0; p < 2; p++) for (int r = 0; r < Game.ROWS; r++) g.Prisms[p][r] = true;
        int curse = Array.IndexOf(Game.PRISM_ROWS, "Curse");
        Play(g, "Attraction");
        Assert.All(g.Prisms[1], Assert.False);
        Assert.Equal(("Curse Prism", 1), (g.Objects[new Cell(2, curse)].Name, g.Objects[new Cell(2, curse)].Owner));
        g.Players[0].Hand.Clear();
        Put(g, 0, "Tofu", 2, curse);
        Assert.Equal("Curse", Assert.Single(g.Players[0].Hand).Name);
        Assert.False(g.Objects.Has(new Cell(2, curse)));
    }

    // Recorded with the pile Black Tofu, Soul Switch, Grave Reaper, Tombstone, Baron Sramedi, Ogivol Scalarcin...
    [Fact]
    public void Army_of_Shadows_takes_back_the_minions_only()
    {
        var g = Ready();
        while (g.Active != 0) g.Act(GameAction.End);
        g.Players[0].Hand.Clear();
        g.Players[0].Discard.AddRange(new[] { "Ogivol Scalarcin", "Soul Switch", "Black Tofu", "Tombstone" });
        Play(g, "Army of Shadows");
        Assert.Equal(new[] { "Tombstone", "Ogivol Scalarcin" }, g.Players[0].Hand.Select(c => c.Name));
    }

    [Fact]
    public void Kip_Agau_becomes_one_with_a_Drheller()
    {
        var g = Ready();
        while (g.Active != 0) g.Act(GameAction.End);
        var d = Put(g, 0, "Armored Young Drheller", 3, 0);
        Play(g, "Kip Agau", new Cell(1, 4), d);
        Assert.Equal("Drhellzerker", Assert.Single(g.Minions).Card);
    }

    // Recorded: Fleeflee was told to be a Tofu and no longer a flea.
    [Fact]
    public void Fleeflee_changes_its_family_for_the_other_one()
    {
        var g = Ready();
        while (g.Active != 0) g.Act(GameAction.End);
        Play(g, "Fleeflee", new Cell(1, 0), Put(g, 0, "Tofu", 4, 2));
        var m = g.Minions.Single(x => x.Card == "Fleeflee");
        Assert.True(g.HasTag(m, "tofu"));
        Assert.False(g.HasTag(m, "puce"));
    }

    [Fact]
    public void Celestial_Tofu_keeps_the_Tofus_and_discards_the_rest_from_the_deck()
    {
        var g = Ready();
        while (g.Active != 0) g.Act(GameAction.End);
        var p = g.Players[0];
        p.Hand.Clear();
        p.Discard.Clear();
        foreach (var n in new[] { "Poo#3", "Shovel Kiss", "Tofurby" }) p.Deck.Add(new Card(n, 900000 + p.Deck.Count));
        Play(g, "Celestial Tofu", new Cell(1, 0));
        Assert.Contains("Shovel Kiss", p.Discard);
        Assert.Contains(p.Hand, c => c.Name == "Tofurby");
        Assert.DoesNotContain(p.Hand, c => c.Name == "Shovel Kiss");
    }

    // Recorded: Shake then Uppercut, and stunned minions that lived through a fight; those that were not hurt sleep on.
    [Fact]
    public void Damage_wakes_a_stunned_minion()
    {
        var g = Ready();
        while (g.Active != 0) g.Act(GameAction.End);
        var hurt = Put(g, 0, "Prince Lackbeard", 2, 1);
        var other = Put(g, 0, "Prince Lackbeard", 2, 3);
        hurt.EnteredTurn = other.EnteredTurn = g.TurnId - 1;
        g.Stun(hurt); g.Stun(other);
        g.DealDamage(hurt, 1);
        g.Act(GameAction.End);
        Assert.True(hurt.Col > 2);
        Assert.Equal(2, other.Col);
    }

    // Recorded: Eleanor (3 MP) and a Young Drheller (3 MP) gave a Drhellzerker with 3 MP, an enemy with 2 MP on the row.
    [Fact]
    public void What_the_appearance_of_a_merging_Enutrof_gives_itself_is_lost()
    {
        var g = Ready();
        while (g.Active != 0) g.Act(GameAction.End);
        Put(g, 1, "Tofu", 7, 0);
        Play(g, "Eleanor", new Cell(1, 0), Put(g, 0, "Young Drheller", 3, 2));
        Assert.Equal(3, g.MpOf(g.Minions.Single(m => m.Card == "Drhellzerker")));
    }

    // Recorded: a Necro Drheller and a Wild Gobball killed each other, and both cards were banished.
    [Fact]
    public void Necro_Drheller_banishes_what_dies_with_it()
    {
        var g = Ready();
        var necro = Put(g, 0, "Necro Drheller", 3, 1);
        var other = Put(g, 1, "Tofu", 4, 1);
        int mine = g.Players[0].Discard.Count, theirs = g.Players[1].Discard.Count;
        g.DealDamageMany(new List<Minion> { necro, other }, 20, "test");
        Assert.True(necro.Dead && other.Dead);
        Assert.Equal((mine, theirs), (g.Players[0].Discard.Count, g.Players[1].Discard.Count));
    }

    // Recorded: a Moumoune killed in a fight still came back as a Drhellzerker, her card in the discard pile.
    [Fact]
    public void Moumoune_turns_into_a_Drhellzerker_even_when_killed()
    {
        var g = Ready();
        var me = Put(g, 0, "Moumoune", 3, 1);
        g.DealDamage(me, 20);
        Assert.Equal((3, 1, 6), g.Minions.Where(m => m.Card == "Drhellzerker@1199").Select(m => (m.Col, m.Row, m.Life)).Single());
        Assert.Contains("Moumoune", g.Players[0].Discard);
    }

    // Recorded: a Loot of the other side gave its item to Bernadetta Racci's.
    [Fact]
    public void Bernadetta_Racci_gets_an_item_for_each_Loot()
    {
        var g = Ready();
        while (g.Active != 0) g.Act(GameAction.End);
        g.PlaceObject(new Cell(6, 0), "Loot", 1);
        Play(g, "Bernadetta Racci", new Cell(1, 0));
        Assert.Contains(g.Players[0].Hand, c => c.Name is "Shovel" or "Elixir of Life" or "Antique Draw");
        Assert.False(g.Objects.Has(new Cell(6, 0)));
    }

    // Recorded: the player put Melita's Glyph on the cell of an older one, which was taken away.
    [Fact]
    public void Melita_may_replace_a_Glyph()
    {
        var g = Ready();
        while (g.Active != 0) g.Act(GameAction.End);
        g.PlaceObject(new Cell(4, 4), "Glyph", 0);
        Play(g, "Melita", new Cell(1, 0), Target.At(new Cell(4, 4)));
        Assert.Equal(("Glyph", 1), (g.Objects[new Cell(4, 4)].Name, g.Objects.Values.Count(o => o.Name == "Glyph")));
    }

    // Recorded: with a summoning zone 3 columns wide, Coneys still came on the first column only.
    [Fact]
    public void Coneys_come_on_the_starting_cells_only()
    {
        var g = Ready();
        while (g.Active != 0) g.Act(GameAction.End);
        foreach (var d in g.Dofus[1].Where(d => !d.Real).Take(2)) { d.Destroyed = true; d.Life = 0; }
        Assert.True(g.ZoneCols(0).Count > 1);
        Put(g, 0, "Tofu", 1, 2);
        Play(g, "Coneys");
        Assert.Equal(new[] { (1, 0), (1, 1), (1, 3), (1, 4) }, g.Minions.Where(m => m.Card == "Coney").Select(m => (m.Col, m.Row)).OrderBy(x => x));
    }

    // Recorded: +1 AT when a Black Gobbly came after it, no second one for the next, and it stayed when the other Gobball was gone.
    [Fact]
    public void White_Gobbly_grows_once_with_the_first_other_Gobball()
    {
        var g = Ready();
        while (g.Active != 0) g.Act(GameAction.End);
        Play(g, "White Gobbly", new Cell(1, 0));
        var me = g.Minions.Single(m => m.Card == "White Gobbly");
        int before = g.AttackOf(me);
        Play(g, "Black Gobbly", new Cell(1, 1));
        Assert.Equal(before + 1, g.AttackOf(me));
        Play(g, "Black Gobbly", new Cell(1, 2));
        foreach (var m in g.Minions.Where(m => m != me && m.Owner == 0).ToList()) g.DealDamage(m, 20);
        Assert.Equal(before + 1, g.AttackOf(me));
    }

    // Recorded: it grew beside a Razetime alone, and not when nobody else was there.
    [Fact]
    public void White_Gobbly_grows_with_any_other_minion_of_its_player()
    {
        var g = Ready();
        while (g.Active != 0) g.Act(GameAction.End);
        Put(g, 1, "Black Gobball", 7, 4);
        Play(g, "White Gobbly", new Cell(1, 0));
        var me = g.Minions.Single(m => m.Card == "White Gobbly");
        int before = g.AttackOf(me);
        Play(g, "Tofu", new Cell(1, 1));
        Assert.Equal(before + 1, g.AttackOf(me));
    }

    // Recorded: a Sufod stood in between, so the enemy behind it stayed where it was.
    [Fact]
    public void Katar_pulls_nobody_past_another_minion()
    {
        foreach (bool between in new[] { true, false })
        {
            var g = Ready();
            while (g.Active != 0) g.Act(GameAction.End);
            var foe = Put(g, 1, "Black Gobball", 5, 1);
            if (between) Put(g, 0, "Tofu", 4, 1);
            Play(g, "Katar#1", new Cell(1, 1));
            Assert.Equal(between ? 5 : 2, foe.Col);
        }
    }

    // Recorded: with no other Sram card in hand it goes back to the deck itself, and one card is drawn.
    [Fact]
    public void Rebate_goes_back_to_the_deck_too()
    {
        var g = Ready();
        while (g.Active != 0) g.Act(GameAction.End);
        g.Players[0].Hand.Clear();
        int deck = g.Players[0].Deck.Count;
        Play(g, "Rebate");
        Assert.Equal((deck, 1), (g.Players[0].Deck.Count, g.Players[0].Hand.Count));
        Assert.DoesNotContain("Rebate", g.Players[0].Discard);
    }

    [Fact]
    public void Baddoboss_leaves_what_does_not_fit_in_the_discard_pile()
    {
        var g = Ready();
        g.Players[0].Hand.Clear();
        while (g.Players[0].Hand.Count < Game.HAND_LIMIT - 2) g.AddToHand(0, "Tofu");
        int pile = g.Players[0].Discard.Count;
        g.Destroy(Put(g, 0, "Baddoboss", 3, 3));
        Assert.Equal(Game.HAND_LIMIT, g.Players[0].Hand.Count);
        Assert.Equal(pile + 2, g.Players[0].Discard.Count);         // itself and the third Bandit
    }

    // Recorded: a Stubbyob Chopper with 3 AT took 2 from a Crackler.
    [Fact]
    public void Armor_piercing_does_not_pass_resistance()
    {
        var g = Ready();
        var crackler = Put(g, 0, "Crackler", 3, 3);
        g.AddArmor(crackler, 2);
        g.DealDamage(crackler, 3, piercing: true);
        Assert.Equal((2, 2), (crackler.Life, crackler.Armor));
        g.DropLife(crackler, 1);
        Assert.Equal(1, crackler.Life);
    }

    // Recorded: a Jeanne Kholmine stunned on the turn it was played walked on its owner's next turn.
    [Fact]
    public void A_stun_on_the_turn_a_minion_arrives_ends_with_that_turn()
    {
        var g = Ready();
        var m = g.Summon(0, "Tofu", new Cell(1, 3), appearance: false);
        m.EnteredTurn = g.TurnId;
        g.Stun(m);
        g.Act(GameAction.End);
        Assert.Equal(1, m.Col);
        Assert.False(m.Counters.On("stun"));
        g.Act(GameAction.End);
        g.Act(GameAction.End);
        Assert.True(m.Col > 1);
    }

    // Recorded: a Wobot 02 taken with Seduction walked for its new owner that same turn, and a Fear Flask gave it back.
    [Fact]
    public void A_seduced_minion_walks_at_once_and_goes_back_when_it_is_silenced()
    {
        var g = Ready();
        var m = Put(g, 1, "Tofu", 4, 2);
        m.EnteredTurn = g.TurnId - 1;
        g.Players[0].Ap = 12;
        Play(g, "Seduction", target: Target.Of(m));
        Assert.Equal(0, m.Owner);
        g.Act(GameAction.End);
        Assert.True(!m.OnBoard || m.Col > 4);
        var other = Put(g, 0, "Crackler", 4, 3);
        g.Seduce(other, 1);
        g.Silence(other);
        Assert.Equal(0, other.Owner);
    }

    // Recorded: a Lethargy Glyph was put on a Loot of the opponent, which went.
    [Fact]
    public void A_Glyph_card_may_replace_what_lies_on_the_cell()
    {
        var g = Ready();
        g.PlaceObject(new Cell(3, 2), "Loot", 1);
        var m = Put(g, 1, "Crackler", 4, 3);
        Assert.Contains(Target.At(new Cell(3, 2)), g.TargetsFor(0, Registry.Get("Lethargy Glyph")));
        Play(g, "Lethargy Glyph", target: Target.At(new Cell(3, 2)));
        Assert.Equal(("Glyph", 0), (g.Objects[new Cell(3, 2)].Name, g.Objects[new Cell(3, 2)].Owner));
        Assert.True(m.Counters.On("stun"));
    }

    // Recorded: a Bomb hurts enemies only, its owner's minion takes it back, and it is played again for 1 AP, over a prism too.
    [Fact]
    public void A_Bomb_goes_back_to_the_hand_of_its_owner_and_hurts_the_others()
    {
        var g = Ready();
        g.PlaceObject(new Cell(3, 2), "Bomb", 0);
        g.PlaceObject(new Cell(5, 3), "Bomb", 0);
        var mine = Put(g, 0, "Drheller", 2, 2);
        var foe = Put(g, 1, "Drheller", 6, 3);
        int hand = g.Players[0].Hand.Count, life = mine.Life + mine.Armor, his = foe.Life + foe.Armor;
        g.Charge(mine, 1);
        g.Charge(foe, 1);
        Assert.Equal((life, his - 2), (mine.Life + mine.Armor, foe.Life + foe.Armor));
        Assert.Equal((hand + 1, "Bomb"), (g.Players[0].Hand.Count, g.Players[0].Hand.Last().Name));
        Assert.Equal(0, g.Objects.Count);
        g.RespawnPrisms();
        Assert.True(g.Prisms[0][1]);
        Play(g, "Bomb", target: Target.At(new Cell(1, 1)));
        Assert.False(g.Prisms[0][1]);
        Assert.Equal("Bomb", g.Objects[new Cell(1, 1)].Name);
    }

    // Recorded: he died in a fight that killed the attacker too, and one of the Bombs lay on the attacker's cell.
    [Fact]
    public void The_Bombs_of_Remington_Smisse_may_take_the_cell_of_the_enemy_that_dies_with_him()
    {
        bool there = false;
        for (ulong seed = 1; seed < 40 && !there; seed++)
        {
            var g = Ready().Clone(seed);
            var foe = Put(g, 1, "Bat", 4, 1);
            foe.Life = 1;
            var me = Put(g, 0, "Remington Smisse#2", 3, 1);
            foe.Attack = 9;
            g.Fight(foe, me);
            Assert.Equal(2, g.Objects.Items().Count(o => o.Value.Name == "Bomb" && Math.Abs(o.Cell.Col - 3) + Math.Abs(o.Cell.Row - 1) == 1));
            there = g.Objects.Has(new Cell(4, 1));
        }
        Assert.True(there);
    }

    // Recorded: the other Gobballs go from the board to the hand, with a Necro Drheller in play too; all else is banished.
    [Fact]
    public void Excarnus_keeps_the_other_Gobballs_from_the_Necro_Drheller()
    {
        var g = Ready();
        Put(g, 0, "Necro Drheller", 3, 1);
        var excarnus = Put(g, 0, "Excarnus", 3, 3);
        var gobball = Put(g, 0, "White Gobbly", 3, 0);
        var other = Put(g, 0, "Crackler", 3, 2);
        g.Players[0].Hand.Clear();
        g.Players[0].Discard.Clear();
        foreach (var m in new[] { gobball, other, excarnus }) g.Destroy(m);
        Assert.Equal("White Gobbly", Assert.Single(g.Players[0].Hand).Name);
        Assert.Empty(g.Players[0].Discard);
    }

    // Recorded: the Pain Flask that killed the Necro Drheller had left the game before.
    [Fact]
    public void A_spell_is_banished_even_when_it_kills_the_Necro_Drheller()
    {
        var g = Ready();
        var necro = Put(g, 1, "Necro Drheller", 6, 1);
        necro.Life = 1;
        g.Players[0].Discard.Clear();
        Play(g, "Pain Flask", target: Target.Of(necro));
        Assert.True(necro.Dead);
        Assert.Empty(g.Players[0].Discard);
    }

    // Recorded: Djaycy Awooare makes her charge first, and she grows after that.
    [Fact]
    public void Gzenah_grows_after_what_the_other_Iop_does()
    {
        var g = Ready();
        var gzenah = Put(g, 0, "Gzenah", 3, 1);
        var foe = Put(g, 1, "Crackler", 4, 1);
        foe.Attack = 0; foe.Life = foe.MaxLife = 9; foe.Armor = foe.Resistance = 0; foe.Silenced = true;
        int attack = gzenah.Attack;
        Play(g, "Djaycy Awooare", new Cell(1, 3));
        Assert.Equal(9 - attack, foe.Life);
        Assert.Equal(attack + 1, gzenah.Attack);
    }

    // Recorded: the copy went to the discard pile, while a card that exists only in play (a Curse) is just lost.
    [Fact]
    public void A_copy_made_for_a_full_hand_goes_to_the_discard_pile()
    {
        var g = Ready();
        var tsu = Put(g, 0, "Tsu Tsu Mikaze", 3, 1);
        while (g.Players[0].Hand.Count < Game.HAND_LIMIT) g.AddToHand(0, "Crackler");
        g.Players[0].Discard.Clear();
        g.DealDamage(tsu, 1);
        Assert.Equal("Tsu Tsu Mikaze", Assert.Single(g.Players[0].Discard));
        Assert.Null(g.Make(0, "Curse"));
        Assert.Single(g.Players[0].Discard);
        Assert.Equal(Game.HAND_LIMIT, g.Players[0].Hand.Count);
    }

    // Recorded: a Lebolas behind a stunned Betty Boops did not shoot at the minion 3 cells away.
    [Fact]
    public void Nobody_shoots_past_a_minion_of_its_own_side()
    {
        foreach (bool behind in new[] { true, false })
        {
            var g = Ready();
            var shooter = Put(g, 0, "Lebolas", 2, 1);
            var friend = Put(g, 0, "Betty Boops", 3, behind ? 1 : 2);
            var foe = Put(g, 1, "Crackler", 5, 1);
            foreach (var m in new[] { shooter, friend }) m.EnteredTurn = g.TurnId - 2;
            shooter.Mp = 0;
            g.Stun(friend);
            int life = foe.Life;
            g.Act(GameAction.End);
            Assert.Equal(behind, foe.Life == life);
        }
    }

    // Recorded: Lynn Dakartta, who looks for a Glyph, with no card left in the deck: 1 damage to every Dofus.
    [Fact]
    public void Looking_for_a_card_in_an_empty_deck_hurts_like_a_draw()
    {
        var g = Ready();
        g.Players[0].Deck.Clear();
        int life = g.Dofus[0].Sum(d => d.Life);
        g.RemovePrism(0, 2);
        Play(g, "Lynn Dakartta", new Cell(1, 2));
        Assert.Equal(life - Game.ROWS, g.Dofus[0].Sum(d => d.Life));
    }

    // Recorded: a Deserboss that came with Soul Switch hurt nobody.
    [Fact]
    public void The_minion_of_Soul_Switch_comes_without_its_APPEARANCE()
    {
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var g = Ready(seed: seed);
            var foe = Put(g, 1, "Crackler", 7, 3);
            int life = foe.Life, armor = foe.Armor, hand = g.Players[1].Hand.Count, minions = g.Minions.Count;
            for (int i = 0; i < 2; i++) g.Players[0].Discard.Add("Tofu");
            g.RemovePrism(0, 1);
            Play(g, "Soul Switch", target: Target.At(new Cell(1, 1)));
            Assert.Equal(6, g.MinionAt(1, 1).Def.Cost);
            Assert.Equal((life, armor, hand, minions + 1), (foe.Life, foe.Armor, g.Players[1].Hand.Count, g.Minions.Count));
        }
    }

    // Recorded: Sufod drew nothing while the only Sram card left in the deck was a spell.
    [Theory]
    [InlineData("Sufod", "Sanction", "Skhul")]
    [InlineData("Clot the Crapulous", "Punishment", "Disciple of Agony")]
    [InlineData("Call to Brawl", "Iop's Wrath", "Archilles")]
    public void The_first_of_a_family_is_a_minion(string card, string spell, string minion)
    {
        foreach (bool there in new[] { false, true })
        {
            var g = Ready();
            g.Players[0].Hand.Clear();
            g.Players[0].Discard.Add("Tofu");
            g.Players[0].Deck.RemoveAll(c => c.Name != g.Players[0].Deck[0].Name);
            g.Players[0].Deck[0] = new Card(spell, 9001);
            if (there) g.Players[0].Deck.Insert(0, new Card(minion, 9002));
            for (int r = 0; r < Game.ROWS; r++) g.RemovePrism(0, r);
            Play(g, card, Registry.Get(card).IsMinion ? new Cell(1, 2) : default);
            Assert.DoesNotContain(g.Players[0].Hand, c => c.Name == spell);
            Assert.Equal(there, g.Players[0].Hand.Any(c => c.Name == minion));
        }
    }

    // Recorded: a full hand, 3 cards in the deck: the second card stays in the discard pile, 1 damage to every Dofus.
    [Fact]
    public void Second_Wind_with_a_full_hand_and_too_few_cards()
    {
        var g = Ready();
        var me = g.Players[0];
        me.Discard.Clear();
        me.Discard.AddRange(new[] { "Tofu", "Crackler", "Barry" });
        me.Deck.RemoveRange(0, me.Deck.Count - 3);
        while (me.Hand.Count < Game.HAND_LIMIT) g.AddToHand(0, "Bow Meow");
        int life = g.Dofus[0].Sum(d => d.Life);
        Play(g, "Second Wind");
        Assert.Equal((1, Game.HAND_LIMIT), (me.Hand.Count(c => c.Name == "Barry"), me.Hand.Count));
        Assert.Equal((1, 1, 6), (me.Discard.Count(n => n == "Tofu"), me.Discard.Count(n => n == "Crackler"), me.Discard.Count));
        Assert.Equal((0, life - Game.ROWS), (me.Deck.Count, g.Dofus[0].Sum(d => d.Life)));
    }

    // Recorded twice: a row with two Glyphs takes 2 damage from each of them, a row without none.
    [Fact]
    public void Crail_strikes_once_for_each_Glyph()
    {
        var g = Ready();
        var twice = Put(g, 1, "Comen Goe", 5, 0); var once = Put(g, 1, "Comen Goe", 5, 2); var spared = Put(g, 1, "Comen Goe", 5, 4);
        foreach (var m in new[] { twice, once, spared }) (m.Life, m.MaxLife, m.Armor) = (9, 9, 0);
        foreach (var at in new[] { new Cell(2, 0), new Cell(3, 0), new Cell(3, 2) }) g.PlaceObject(at, "Glyph", 0);
        Play(g, "Crail", new Cell(1, 3));
        Assert.Equal((5, 7, 9), (twice.Life, once.Life, spared.Life));
    }

    // Recorded: Emperor Salamis and its victim fell in the same fight, and its owner got the AP.
    [Fact]
    public void Emperor_Salamis_is_paid_for_the_one_that_takes_it_along()
    {
        var g = Ready();
        for (int r = 0; r < Game.ROWS; r++) { g.RemovePrism(0, r); g.RemovePrism(1, r); }
        var salamis = Put(g, 0, "Emperor Salamis", 4, 2); var foe = Put(g, 1, "Crackler", 5, 2);
        (salamis.Life, foe.Life, foe.Armor) = (1, 1, 0);
        salamis.EnteredTurn = -5;
        int reserve = g.Players[0].Reserve;
        g.Act(GameAction.End);
        Assert.False(salamis.Alive || foe.Alive);
        Assert.Equal(reserve + 1, g.Players[0].Reserve);
    }

    // Recorded: a dying Shesearch that killed Bellaphone went to the hand of Bellaphone's owner; full, to that player's pile.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Bellaphone_takes_the_one_that_kills_it(bool full)
    {
        var g = Ready();
        for (int r = 0; r < Game.ROWS; r++) { g.RemovePrism(0, r); g.RemovePrism(1, r); }
        var killer = Put(g, 0, "Crackler", 4, 2); var bella = Put(g, 1, "Bellaphone", 5, 2);
        (killer.Life, killer.Armor, killer.EnteredTurn, bella.Life) = (1, 0, -5, 1);
        g.Players[1].Hand.Clear();
        while (full && g.Players[1].Hand.Count < Game.HAND_LIMIT) g.AddToHand(1, "Tofu");
        int mine = g.Players[0].Discard.Count;
        g.Act(GameAction.End);
        Assert.False(killer.OnBoard || bella.OnBoard);
        Assert.Equal(mine, g.Players[0].Discard.Count);
        Assert.Equal((!full, full), (g.Players[1].Hand.Any(c => c.Name == "Crackler"), g.Players[1].Discard.Contains("Crackler")));
    }

    // Recorded: the minion on the targeted cell is hit like those around it.
    [Fact]
    public void Earthquake_strikes_the_targeted_cell_too()
    {
        var g = Ready();
        var centre = Put(g, 1, "Comen Goe", 6, 2); var beside = Put(g, 1, "Comen Goe", 7, 3); var far = Put(g, 1, "Comen Goe", 8, 0);
        foreach (var m in new[] { centre, beside, far }) (m.Life, m.MaxLife, m.Armor) = (9, 9, 0);
        Play(g, "Earthquake", target: Target.At(6, 2));
        Assert.Equal((6, 6, 9), (centre.Life, beside.Life, far.Life));
    }

    // Recorded: Kralamore answers Dargon's death by healing two allies, and the fallen Dargon still takes 1 AT for each.
    [Fact]
    public void Dargon_answers_the_heals_its_own_death_brings()
    {
        var g = Ready();
        for (int r = 0; r < Game.ROWS; r++) { g.RemovePrism(0, r); g.RemovePrism(1, r); }
        var killer = Put(g, 0, "Crackler", 4, 2); var dargon = Put(g, 1, "Dargon", 5, 2);
        Put(g, 1, "Kralamore", 8, 4);
        var hurt = new[] { Put(g, 1, "Crackler", 8, 0), Put(g, 1, "Crackler", 8, 1) };
        foreach (var m in hurt) (m.Life, m.MaxLife, m.Armor) = (3, 9, 0);
        (killer.Attack, killer.Life, killer.MaxLife, killer.EnteredTurn) = (7, 20, 20, -5);
        (dargon.Life, dargon.Armor) = (1, 0);
        g.Act(GameAction.End);
        Assert.False(dargon.Alive);
        Assert.Equal((5, 5, 5), (killer.Attack, hurt[0].Life, hurt[1].Life));
    }

    // Recorded twice: Bump strengthened the allies of its column, and nobody else.
    [Fact]
    public void Bump_with_one_star_armors_its_own_column()
    {
        var g = Ready();
        while (g.Active != 0) g.Act(GameAction.End);
        var column = Put(g, 0, "Crackler", 1, 4); var row = Put(g, 0, "Crackler", 3, 1); var foe = Put(g, 1, "Crackler", 1, 3);
        foreach (var m in new[] { column, row, foe }) m.Armor = 0;
        g.Players[0].Ap = 10;
        Play(g, "Bump#1", new Cell(1, 1));
        Assert.Equal((2, 0, 0), (column.Armor, row.Armor, foe.Armor));
    }
}
