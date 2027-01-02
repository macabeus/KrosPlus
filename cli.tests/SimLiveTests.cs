using KrosPlus.Sim;
using KrosPlus.Sim.Live;
using Xunit;
using Json = System.Collections.Generic.Dictionary<string, object>;

// The offline match as the game's client sees it (sim/Live): the messages it receives, and nothing else.
public class SimLiveTests
{
    // Follows the messages the way the game does.
    sealed class Client
    {
        static readonly string[] Roots = { "TURN_STARTED", "TURN_ENDED", "MOVEMENT_PHASE_STARTED", "CARD_TO_BE_PLAYED", "A_P_RESERVE_USED" };
        static readonly string[] About =
        {
            "DAMAGE", "FIGHT_STARTED", "FIGHT_ATTACK", "ATTACK_GAINED", "ARMOR_GAINED", "MOVEMENT_POINT_BOOST", "LIFE_HEALED", "SHOOTER_RANGE", "PROPERTY_APPLIED",
            "PROPERTY_UNAPPLIED", "FIGHT_OBJECT_SILENCED", "SUMMONING_CHANGED_TEAM", "A_O_E_ACTIVATED",
        };
        readonly int human;
        readonly Dictionary<int, (string Kind, int X, int Y)> objects = new();
        readonly HashSet<int> gone = new();
        public Client(int human) { this.human = human; }

        static int Int(Json e, string k) => e.TryGetValue(k, out var v) && v != null ? Convert.ToInt32(v) : 0;
        static (int, int) At(Json e, string k) => (Int((Json)e[k], "x"), Int((Json)e[k], "y"));
        public static List<Json> Events(Json body)
        {
            var events = body.TryGetValue("events", out var v) ? ((System.Collections.IEnumerable)v).Cast<Json>().ToList() : new();
            foreach (var e in events) Assert.True(!Needs.Missing(e).Any(), $"{e["eventType"]} without {string.Join(", ", Needs.Missing(e))}: the game drops the whole message");
            return events;
        }

        public void Read(string type, Json body)
        {
            if (type.EndsWith("DofusPlacementEvent"))
                foreach (var (k, p) in new[] { ("myDofusesIds", human), ("opponentDofusesIds", 1 - human) })
                {
                    int row = 0;
                    foreach (var id in (System.Collections.IEnumerable)body[k]) objects[Convert.ToInt32(id)] = ("dofus", Game.DofusCol(p), row++);
                }
            if (!type.EndsWith(".GameEventsEvent")) return;
            var events = Events(body);
            Assert.Contains((string)events[0]["eventType"], Roots);
            var seen = new Dictionary<int, Json>();
            foreach (var e in events)
            {
                Assert.True(!e.ContainsKey("parentId") || e["parentId"] == null || seen.ContainsKey(Int(e, "parentId")), "an event before its cause");
                Assert.True(seen.TryAdd(Int(e, "id"), e), "an event id twice");
                Event(e, seen);
            }
        }

        void Event(Json e, Dictionary<int, Json> seen)
        {
            string t = (string)e["eventType"];
            int o = Int(e, "int1");
            if (t is "NEW_SUMMON" or "NEW_A_O_E")
            {
                var (x, y) = At(e, "cellCoord1");
                string kind = t == "NEW_SUMMON" ? "minion" : "ground";
                Assert.False(objects.ContainsKey(o), "an object made twice");
                Assert.NotNull(Registry.Trading(Int(e, "uint1")));
                if (kind == "minion") Assert.DoesNotContain((kind, x, y), objects.Values);
                objects[o] = (kind, x, y);
            }
            else if (t == "FIGHT_OBJECT_REMOVED")
            {
                // Stepped on: destroyed, not taken back (the client animates them differently). Recorded: a Bomb goes back to its owner's hand.
                if (e.TryGetValue("parentId", out var p) && p != null && seen[Convert.ToInt32(p)] is var up && (string)up["eventType"] == "A_O_E_ACTIVATED" && Int(up, "int1") == o)
                    Assert.Equal(!((bool)up["bool1"] && Registry.NameOf(Int(up, "uint1")) == "Bomb" && !seen.Values.Any(x => (string)x["eventType"] == "HAND_FULL" && Equals(x["parentId"], p))), (bool)e["bool1"]);   // no room in the hand: never recorded
                // recorded: a killed Moumoune is removed once more as she turns into a Drhellzerker
                bool again = gone.Contains(o) && e.TryGetValue("parentId", out var into) && into != null && (string)seen[Convert.ToInt32(into)]["eventType"] == "FIGHT_OBJECT_TRANSFORMED"
                    || gone.Contains(o) && !(bool)e["bool1"] && seen.Values.Any(x => (string)x["eventType"] == "CARD_MOVED" && Int(x, "int4") == 1 && Registry.NameOf(Int(x, "uint1")) == "Feline Hero");       // recorded: he too
                Assert.True(objects.Remove(o) || again, "removes an object the client does not have");
                gone.Add(o);
            }
            else if (t == "FIGHT_OBJECT_MOVED" && o is >= 92 and <= 101 && !objects.ContainsKey(o)) Assert.Contains(o, gone);      // recorded: a destroyed Dofus trades places too (Ush, Guy)
            else if (t == "FIGHT_OBJECT_MOVED")
            {
                var (x, y) = At(e, "cellCoord1");
                string kind = objects[o].Kind;
                Assert.Contains(kind, new[] { "minion", "dofus", "ground" });
                Assert.Equal((kind, x, y), objects[o]);
                (x, y) = At(e, "cellCoord2");
                objects[o] = (kind, x, y);
            }
            else if ((t == "FIGHT_OBJECT_SILENCED" || t == "PROPERTY_APPLIED" && Int(e, "int2") == 3) && !objects.ContainsKey(o)) Assert.True(gone.Contains(o), t + " of an object the client never had");      // recorded: Belgodass and its killer die together; Zorine counts once more
            else if (o < 2 && t.StartsWith("PROPERTY_") && Int(e, "int2") is 29 or 14 or 35) { }      // Eternal Rest, Bloodsucker Tsu Tsu, White Larva: of the player
            else if (About.Contains(t)) Assert.True(objects.ContainsKey(o), t + " of an object the client does not have");
            // Never the name of a card that goes between the opponent's hand and deck (the graveyards, 3 and 6, are for all to see).
            // 4: out of the other side's hand, told by who takes it.
            if (t == "CARD_MOVED" && o == human && Int(e, "int3") == 4) Assert.Equal(0, Int(e, "uint1"));
            if (t == "CARD_MOVED" && o != human && Int(e, "int3") != 4 && Int(e, "uint1") != 0) Assert.True(new[] { Int(e, "int3"), Int(e, "int4") }.Any(z => z is 3 or 6 or 7), $"names a hidden card: {Registry.Trading(Int(e, "uint1")).Name} {Int(e, "int3")}->{Int(e, "int4")}");
            if (t == "PLAYER_CARD_COST_MODIFIED") Assert.Equal(human, o);
        }
    }

    static LiveMatch Match(string mine, string theirs, int human, ulong seed, Bot? player = null)
    {
        var bot = Deck.Find(theirs);
        var m = new LiveMatch(new LiveOptions { HumanDeck = Deck.Find(mine).Cards.Select(Registry.IdOf).ToList(), BotDeck = bot.Cards, Bot = player ?? new Bot(bot.Policy.Clone()), Human = human, Seed = seed });
        m.Game.Check = true;
        return m;
    }

    static Place Cell(int x, int y) => new() { Kind = "CELL", X = x, Y = y };

    static Place PlaceOf(Game g, int p, Target t) => t.Kind switch
    {
        'm' => Cell(g.MinionByUid(t.A).Col, g.MinionByUid(t.A).Row), 'd' => Cell(Game.DofusCol(t.A), t.B), 'r' => Cell(Game.SummonCol(p), t.A), 'c' => Cell(t.A, t.B),
        _ => new Place { Kind = p == 1 ? "SECOND_PLAYER_GOD" : "FIRST_PLAYER_GOD" },
    };

    [Fact]
    public void A_planted_Seed_gives_the_events_of_a_real_match()
    {
        var m = Match("sadida_chafer", "cra_aggro", 0, 5);
        var g = m.Game;
        void Send(ClientCommand c) { foreach (var _ in m.Run(c)) { } }
        Send(new ClientCommand { Type = "MulliganChoiceCmd" });
        Send(new ClientCommand { Type = "PlayerReadyCmd" });
        g.Players[0].Ap = 3;
        g.AddSeeds(0, 2);
        m.Take();
        Send(new ClientCommand { Type = "PlaySeedCmd", First = Cell(4, 3) });
        var sent = m.Take();
        Assert.EndsWith("PlayCardSuccessEvent", sent[0].Type);
        var events = sent.Where(x => x.Body.ContainsKey("events")).SelectMany(x => ((System.Collections.IEnumerable)x.Body["events"]).Cast<Dictionary<string, object>>()).ToList();
        Assert.Equal(new[] { "CARD_TO_BE_PLAYED", "ACTION_POINTS_USED", "SEED_RESERVE_MODIFIED", "NEW_A_O_E", "CARD_PLAYED", "SEED_PLANTED" },
                     events.SkipWhile(e => (string)e["eventType"] != "CARD_TO_BE_PLAYED").Select(e => (string)e["eventType"]));
        var first = events.First(e => (string)e["eventType"] == "CARD_TO_BE_PLAYED");
        Assert.Equal(537, Convert.ToInt32(first["uint1"]));
        Assert.Equal(first["int3"], events.First(e => (string)e["eventType"] == "NEW_A_O_E")["int3"]);      // the same card
        Assert.Empty(g.ClientProblems());
        Send(new ClientCommand { Type = "PlaySeedCmd", First = Cell(5, 3) });                                // the other half
        Assert.EndsWith("CommandErrorEvent", m.Take().Single().Type);
        Assert.Equal(1, g.Players[0].Seeds);
    }

    // The events a card of the human's gives, on a board put there before.
    static List<Dictionary<string, object>> Played(string name, int x, int y, Action<LiveGame> before)
    {
        var m = Match("sadida_chafer", "cra_aggro", 0, 5);
        var g = m.Game;
        void Send(ClientCommand c) { foreach (var _ in m.Run(c)) { } }
        Send(new ClientCommand { Type = "MulliganChoiceCmd" });
        Send(new ClientCommand { Type = "PlayerReadyCmd" });
        g.Players[0].Hand.Clear();
        g.Players[0].Ap = 10;
        before(g);
        g.AddToHand(0, name);
        m.Take();
        Send(new ClientCommand { Type = "PlayCardCmd", CardId = g.Players[0].Hand.Last().Uid, First = x < 0 ? new Place { Kind = "FIRST_PLAYER_GOD" } : Cell(x, y) });
        Assert.Empty(g.ClientProblems());
        return m.Take().Where(e => e.Body.ContainsKey("events")).SelectMany(e => Client.Events(e.Body))
            .SkipWhile(e => (string)e["eventType"] != "CARD_TO_BE_PLAYED").TakeWhile(e => (string)e["eventType"] != "CARD_PLAYED").ToList();
    }

    [Fact]
    public void Sylvan_Power_strengthens_all_minions_at_once()
    {
        var types = Played("Sylvan Power", -1, 0, g => { for (int r = 0; r < 3; r++) g.Summon(0, "Bat", new Cell(1, r), false); })
            .Select(e => (string)e["eventType"]).Where(t => t.EndsWith("_GAINED")).ToList();
        Assert.Equal(new[] { "ATTACK_GAINED", "ATTACK_GAINED", "ATTACK_GAINED", "ARMOR_GAINED", "ARMOR_GAINED", "ARMOR_GAINED" }, types);
    }

    // Recorded: Eleanor shows her effect on the enemy whose movement she takes, and only while she takes it.
    [Fact]
    public void Eleanor_shows_her_effect_on_the_enemy_ahead()
    {
        int ahead = 0;
        var events = Played("Eleanor", 1, 1, g => ahead = g.Summon(1, "Bat", new Cell(5, 1), false).Uid);
        int came = Convert.ToInt32(events.Last(e => (string)e["eventType"] == "NEW_SUMMON")["id"]);
        var shown = events.Single(e => (string)e["eventType"] == "NEW_TRIGGERABLE_CAPACITY" && Convert.ToInt32(e["parentId"]) == came);
        Assert.Equal(ahead, Convert.ToInt32(shown["int1"]));
        Assert.Contains(events, e => (string)e["eventType"] == "TRIGGERABLE_CAPACITY_ENDED" && Equals(e["int2"], shown["int2"]));
    }

    // Recorded: what Sire Flexington gives back comes from the blow, also when the Dofus falls.
    [Fact]
    public void Sire_Flexington_answers_the_blow_and_not_the_fall()
    {
        var events = Played("Curse", 9, 1, g =>
        {
            g.Summon(1, "Sire Flexington", new Cell(7, 3), false);
            (g.Dofus[1][1].Life, g.Dofus[1][1].Real) = (1, false);
        });
        var blows = events.Where(e => (string)e["eventType"] == "DAMAGE").TakeLast(2).ToList();
        Assert.Contains(events, e => (string)e["eventType"] == "FIGHT_OBJECT_REMOVED");
        Assert.Equal(blows[0]["id"], blows[1]["parentId"]);
    }

    // Recorded: a silenced minion loses its NECRO before its armor.
    [Fact]
    public void A_silence_takes_NECRO_before_armor()
    {
        var types = Played("Silencing Word", 5, 1, g => g.Buff(g.Summon(1, "Untamed Recruit", new Cell(5, 1), false), armor: 2))
            .Select(e => (string)e["eventType"]).SkipWhile(t => t != "FIGHT_OBJECT_SILENCED").ToList();
        Assert.InRange(types.IndexOf("PROPERTY_UNAPPLIED"), 1, types.IndexOf("ARMOR_GAINED") - 1);
    }

    // Recorded with a Crackler: the client hears that no RESISTANCE is left, or it goes on showing it.
    [Theory]
    [InlineData("Crackler", 1)]
    [InlineData("Barry", 0)]
    public void A_silence_tells_that_the_resistance_is_gone(string card, int times)
    {
        int who = 0;
        var told = Of(Played("Silencing Word", 5, 1, g => who = g.Summon(1, card, new Cell(5, 1), false).Uid).SkipWhile(e => (string)e["eventType"] != "FIGHT_OBJECT_SILENCED").ToList(), "RESISTANCE");
        Assert.Equal(times, told.Count);
        Assert.All(told, e => Assert.Equal((who, 0), (Num(e, "int1"), Num((Json)e["valueModification1"], "valueAfter"))));
    }

    static List<Json> Newcomers(List<Json> events, string card) => Of(events, "NEW_SUMMON").Where(e => Registry.NameOf(Convert.ToInt32(e["uint1"])) == card).ToList();

    // Recorded with Toothy Arachnee: what it gives to several newcomers comes once for all, under the first of them.
    [Fact]
    public void Newcomers_get_a_shared_keyword_together()
    {
        var events = Played("Black Crow", 1, 0, g => g.Summon(1, "Toothy Arachnee", new Cell(5, 3), false));
        var crobaks = Newcomers(events, "Crobak");
        var given = Of(events, "PROPERTY_APPLIED").Where(e => crobaks.Any(c => Equals(c["int1"], e["int1"]))).ToList();
        Assert.Equal((4, 4), (crobaks.Count, given.Count));
        Assert.All(given, e => Assert.Equal(crobaks[0]["id"], e["parentId"]));
        Assert.True(events.IndexOf(given[0]) > events.IndexOf(crobaks[3]));
    }

    // Recorded: the sows still get it, and all lose it with the Arachnee that became one.
    [Fact]
    public void Transformed_minions_get_and_lose_what_one_of_them_gave()
    {
        int toothy = 0;
        var events = Played("Golden Young Wild Boar", 1, 4, g => { g.Summon(1, "Bat", new Cell(5, 1), false); toothy = g.Summon(1, "Toothy Arachnee", new Cell(5, 3), false).Uid; g.Summon(0, "Bat", new Cell(3, 2), false); });
        var sows = Newcomers(events, "Young Wild Sow");
        var left = Of(events, "FIGHT_OBJECT_REMOVED").Single(e => Convert.ToInt32(e["int1"]) == toothy);
        var (got, lost) = (Of(events, "PROPERTY_APPLIED").Where(e => sows.Any(c => Equals(c["int1"], e["int1"]))).ToList(), Of(events, "PROPERTY_UNAPPLIED"));
        Assert.Equal((3, 3, 4), (sows.Count, got.Count, lost.Count));           // the boar loses it too
        Assert.All(got, e => Assert.Equal(sows[0]["id"], e["parentId"]));
        Assert.All(lost, e => Assert.Equal(left["id"], e["parentId"]));
    }

    // Recorded: Enklarver hits all again, and that is over, deaths too, before Barry draws: for the second hit first.
    [Fact]
    public void What_an_answer_hits_is_settled_before_the_next_answer()
    {
        int barry = 0, bat = 0;
        var events = Played("Burning Blood", -1, 0, g =>
        {
            g.Summon(0, "Enklarver", new Cell(3, 0), false);
            barry = g.Summon(0, "Barry", new Cell(1, 2), false).Uid;
            var m = g.Summon(1, "Bat", new Cell(5, 1), false);
            (bat, m.Life, m.MaxLife) = (m.Uid, 2, 2);
        });
        var hits = Of(events, "DAMAGE").Where(e => Convert.ToInt32(e["int1"]) == barry).Select(e => e["id"]).ToList();
        var draws = Of(events, "CARD_MOVED").Where(e => hits.Contains(e.GetValueOrDefault("parentId"))).ToList();
        Assert.Equal(new[] { hits[1], hits[0] }, draws.Select(e => e["parentId"]));
        Assert.True(events.FindIndex(e => (string)e["eventType"] == "FIGHT_OBJECT_REMOVED" && Convert.ToInt32(e["int1"]) == bat) < events.IndexOf(draws[0]));
    }

    [Fact]
    public void Each_transformed_minion_is_replaced_before_the_next_one()
    {
        var events = Played("Golden Young Wild Boar", 1, 4, g => { for (int r = 0; r < 3; r++) g.Summon(1, "Bat", new Cell(5, r), false); });
        var types = events.Select(e => (string)e["eventType"]).SkipWhile(t => t != "FIGHT_OBJECT_TRANSFORMED").Take(12).ToList();
        Assert.Equal(Enumerable.Repeat(new[] { "FIGHT_OBJECT_TRANSFORMED", "FIGHT_OBJECT_REMOVED", "CARD_MOVED", "NEW_SUMMON" }, 3).SelectMany(t => t), types);
    }

    [Fact]
    public void Orbs_merge_with_the_events_of_a_real_match()
    {
        var events = Played("Funereal Initiate", 1, 4, g => { foreach (var n in new[] { "Golden Orb", "Orb", "Orb" }) g.AddToHand(0, n); });
        string Line(Dictionary<string, object> e) => (string)e["eventType"] == "CARD_FUSION" ? "fusion" : e["int3"] + ">" + e["int4"];
        var seen = events.Where(e => (string)e["eventType"] is "CARD_MOVED" or "CARD_FUSION").ToList();
        seen = seen.Skip(seen.FindIndex(e => Line(e) == "fusion") - 1).ToList();
        Assert.Equal(new[] { "0>1", "fusion", "1>0", "1>0", "1>0", "0>1", "fusion", "1>0", "1>0", "0>1" }, seen.Select(Line));
        int Of(int i, string k) => Convert.ToInt32(seen[i][k]);
        Assert.Equal((Of(0, "id"), Of(5, "id")), (Of(1, "parentId"), Of(6, "parentId")));
        Assert.All(new[] { 2, 3, 4, 5 }, i => Assert.Equal(Of(1, "id"), Of(i, "parentId")));
        Assert.All(new[] { 7, 8, 9 }, i => Assert.Equal(Of(6, "id"), Of(i, "parentId")));
        Assert.Equal("Necronomigore", Registry.NameOf(Of(9, "uint1")));
    }

    [Fact]
    public void The_clients_deck_keeps_the_star_levels()
    {
        var deck = Deck.Find("sadida_chafer").Cards.Select(Registry.IdOf).ToList();
        deck[0] = 446;                                                                       // the 4 AP Adamai
        for (ulong seed = 0; seed < 12; seed++)
        {
            var m = new LiveMatch(new LiveOptions { HumanDeck = deck, BotDeck = Deck.Find("cra_aggro").Cards, Human = 0, Seed = seed });
            var me = m.Game.Players[0];
            var card = me.Hand.Concat(me.Deck).Single(c => c.Name.StartsWith("Adamai"));
            Assert.Equal(("Adamai#1", 4), (card.Name, m.Game.CostOf(0, card)));
        }
        Assert.True(LiveMatch.PlaysInFull(446));
    }

    static List<Json> Play(LiveMatch m, string card, Place first, Place? second = null)
    {
        void Send(string name, Place to, Place? other)
        {
            m.Game.Players[0].Ap = 10;
            m.Take();
            foreach (var _ in m.Run(new ClientCommand { Type = "PlayCardCmd", CardId = m.Game.AddToHand(0, name).Uid, First = to, Second = other! })) { }
        }
        if (card != "Curse") Send("Curse", Cell(9, 4), null);       // its message carries what the test changed by hand
        Send(card, first, second);
        return m.Take().SelectMany(x => Client.Events(x.Body)).ToList();
    }
    static LiveMatch Started(ulong seed = 5)
    {
        var m = Match("ecaflip_hunter", "iop_forgotten", 0, seed);
        foreach (var c in new[] { "MulliganChoiceCmd", "PlayerReadyCmd" }) foreach (var _ in m.Run(new ClientCommand { Type = c })) { }
        m.Game.Players[0].Hand.Clear(); m.Game.Players[1].Hand.Clear();
        return m;
    }
    static List<Json> Of(List<Json> events, string type) => events.Where(e => (string)e["eventType"] == type).ToList();

    [Fact]
    public void A_minion_played_on_a_Loot_takes_it_once()
    {
        var m = Started();
        for (int r = 0; r < Game.ROWS; r++) m.Game.Prisms[0][r] = false;
        m.Game.PlaceObject(new Cell(1, 2), "Loot", 0);
        var events = Play(m, "Tofu", Cell(1, 2));
        var gone = Assert.Single(Of(events, "FIGHT_OBJECT_REMOVED"), e => !e.ContainsKey("relatedTradingCardId") || Registry.Trading(Convert.ToInt32(e["relatedTradingCardId"])).Name == "Loot");
        Assert.True((bool)gone["bool1"]);
        Assert.Equal(Assert.Single(Of(events, "A_O_E_ACTIVATED"))["id"], gone["parentId"]);
        Assert.DoesNotContain(Of(events, "NEW_A_O_E"), e => Registry.Trading(Convert.ToInt32(e["uint1"])).Name == "Loot");
    }

    // From an offline match: the second target was not the one the player clicked, and the client was not told of it.
    [Fact]
    public void Both_places_of_a_play_count_and_are_told()
    {
        var m = Started();
        var g = m.Game;
        string Spot(Json e, string k) => !e.TryGetValue(k, out var o) ? "" : o is Json l && (string)l["locType"] == "CELL" ? $"{((Json)l["cell"])["x"]},{((Json)l["cell"])["y"]}"
            : ((Json)o!)["locType"] + " " + (((Json)o!).TryGetValue("rowIndex", out var r) ? r : ((Json)o!)["columnIndex"]);
        string Told(List<Json> events) { var e = Of(events, "CARD_TO_BE_PLAYED").Last(); return $"{Spot(e, "location1")} {Spot(e, "location2")}".Trim(); }
        g.Summon(0, "Young Drheller", new Cell(4, 2), appearance: false);
        var clicked = g.Summon(0, "Young Drheller", new Cell(4, 3), appearance: false);
        var foe = g.Summon(1, "Golgor", new Cell(6, 4), appearance: false);
        int had = g.AttackOf(clicked), theirs = g.AttackOf(foe);

        Assert.Equal("6,4 4,3", Told(Play(m, "Infected Flask", Cell(6, 4), Cell(4, 3))));
        Assert.Equal((theirs, had), (g.AttackOf(clicked), g.AttackOf(foe)));

        for (int r = 0; r < Game.ROWS; r++) g.Prisms[1][r] = true;
        Assert.Equal("1,0 8,3", Told(Play(m, "Badaclocom", Cell(1, 0), Cell(8, 3))));
        Assert.Equal(new[] { true, true, true, false, true }, g.Prisms[1]);

        Assert.Equal("1,1 9,2", Told(Play(m, "Kerub the Broker", Cell(1, 1), Cell(9, 2))));
        Assert.Equal(new[] { 2 }, Enumerable.Range(0, Game.ROWS).Where(r => g.Dofus[1][r].Revealed));

        Assert.Equal("ROW 4", Told(Play(m, "Gutting Gust", new Place { Kind = "ROW", Row = 4 })));
        g.Summon(1, "Golgor", new Cell(6, 1), appearance: false);
        Assert.Equal("COLUMN 6", Told(Play(m, "Incision", new Place { Kind = "COLUMN", X = 6 })));
    }

    [Fact]
    public void A_prism_that_a_card_destroys_is_destroyed_and_one_that_changes_is_taken_away()
    {
        var m = Started();
        for (int r = 0; r < Game.ROWS; r++) m.Game.Prisms[1][r] = true;
        m.Game.Prisms[0][3] = false;
        var events = Play(m, "Don Puffnando", Cell(1, 3), Cell(8, 1));
        Assert.True((bool)Assert.Single(Of(events, "FIGHT_OBJECT_REMOVED"))["bool1"]);

        events = Play(m, "Kip Agau", Cell(1, 4), Cell(8, 2));
        var change = Assert.Single(Of(events, "FIGHT_OBJECT_TRANSFORMED"));
        var under = events.Where(e => e.ContainsKey("parentId") && Equals(e["parentId"], change["id"])).ToList();
        Assert.Equal(new[] { "FIGHT_OBJECT_REMOVED", "NEW_A_O_E" }, under.Select(e => (string)e["eventType"]));
        Assert.False((bool)under[0]["bool1"]);
    }

    [Fact]
    public void A_trap_counts_down_and_hits_all_Dofus_after_the_minions()
    {
        var m = Started();
        var g = m.Game;
        g.AddToHand(0, "Activated Lethal Trap");
        g.Summon(0, "Tormented Lily", new Cell(3, 3));
        g.Summon(0, "Tofu", new Cell(2, 1));
        Assert.Single(Of(Play(m, "Curse", Cell(9, 0)), "CARD_COUNTER_CREATED"));
        foreach (var _ in m.Run(new ClientCommand { Type = "EndOfTurnCmd" })) { }
        var all = m.Take().SelectMany(x => Client.Events(x.Body)).ToList();
        var turn = all.Skip(all.FindIndex(e => (string)e["eventType"] == "TURN_ENDED")).ToList();
        int counter = turn.FindIndex(e => (string)e["eventType"] == "CARD_COUNTER_CHANGED");
        Assert.True(counter > turn.FindIndex(e => (string)e["eventType"] == "ATTACK_GAINED"));
        Assert.Equal(new[] { "DAMAGE", "DAMAGE", "DAMAGE", "DAMAGE", "DAMAGE", "CARD_MOVED" }, turn.Skip(counter + 1).Take(6).Select(e => (string)e["eventType"]));
        Assert.All(g.Dofus[0], d => Assert.Equal(4, d.Life));
        Assert.Empty(g.Players[0].Hand.Where(c => c.Name == "Activated Lethal Trap"));
    }

    [Fact]
    public void Two_minions_merge_with_the_events_of_a_real_match()
    {
        var m = Started();
        m.Game.Prisms[0][3] = false;
        m.Game.Summon(0, "Young Drheller", new Cell(2, 3), false);
        var events = Play(m, "Golgor", Cell(1, 3), Cell(2, 3));
        var types = events.Select(e => (string)e["eventType"]).SkipWhile(t => t != "DYNAMIC_CARD_VALUES").ToList();
        Assert.Equal(new[] { "DYNAMIC_CARD_VALUES", "PHORZERKER_TRANSFORMATION", "FIGHT_OBJECT_REMOVED", "CARD_MOVED",
                             "FIGHT_OBJECT_TRANSFORMED", "FIGHT_OBJECT_REMOVED", "CARD_MOVED", "NEW_SUMMON", "CARD_PLAYED" }, types);
        var values = Assert.Single(Of(events, "DYNAMIC_CARD_VALUES"));
        Assert.Equal(new[] { 7, 7, 6 }, new[] { "int2", "int3", "int4" }.Select(k => Convert.ToInt32(values[k])));
        Assert.Equal(values["int1"], Of(events, "NEW_SUMMON").Last()["int3"]);
        Assert.Empty(m.Game.ClientProblems());
    }

    [Fact]
    public void What_comes_of_a_die_stands_under_its_throw()
    {
        bool back = false, gone = false;
        for (ulong seed = 1; seed < 40 && !(back && gone); seed++)
        {
            var m = Started(seed);
            var foe = m.Game.Summon(1, "Crackler", new Cell(5, 2), false);
            var events = Play(m, "Ecaflip Die", Cell(5, 2));
            var roll = Assert.Single(Of(events, "DICE_THROW"));
            Assert.Equal(foe.Uid, Convert.ToInt32(roll["int1"]));
            Assert.Equal(roll["id"], Of(events, "DAMAGE").First()["parentId"]);
            var fetched = Of(events, "CARD_MOVED").Where(e => Convert.ToInt32(e["int3"]) == 3 && Convert.ToInt32(e["int4"]) == 1).ToList();
            if (Convert.ToInt32(roll["int2"]) > 3) { Assert.Empty(fetched); gone = true; continue; }
            Assert.Equal(roll["id"], Assert.Single(fetched)["parentId"]);
            Assert.Equal(0, Convert.ToInt32(Assert.Single(Of(events, "CARD_PLAYED"))["parentId"]));
            back = true;
        }
        Assert.True(back && gone);
    }

    static string Parent(List<Json> events, Json e) => e.TryGetValue("parentId", out var id) && id != null ? (string)events.Single(x => Equals(x["id"], id))["eventType"] : "";

    [Fact]
    public void A_card_is_paid_once()
    {
        var events = Play(Started(), "Tofu", Cell(1, 2));
        Assert.Single(Of(events, "ACTION_POINTS_USED"));
        Assert.Empty(Of(events, "ACTION_POINTS_GAINED"));
        Assert.Single(Of(events, "CARD_MOVED"), e => Convert.ToInt32(e["int3"]) == 1 && Convert.ToInt32(e["int4"]) == 7);
    }

    [Fact]
    public void A_shield_dodges_the_hit()
    {
        var m = Started();
        var foe = m.Game.Summon(1, "Crackler", new Cell(5, 2), false);
        m.Game.GiveKeyword(foe, "shield");
        var events = Play(m, "Burning Arrow", Cell(5, 2));
        Assert.Equal(foe.Uid, Convert.ToInt32(Assert.Single(Of(events, "DAMAGE_DODGED"))["int1"]));
        Assert.Equal(4, Convert.ToInt32(Assert.Single(Of(events, "PROPERTY_UNAPPLIED"))["int2"]));
        Assert.Empty(Of(events, "DAMAGE"));
    }

    [Fact]
    public void What_a_death_brings_stands_under_it()
    {
        var m = Started();
        m.Game.Summon(1, "Tofu", new Cell(5, 2), false);
        var events = Play(m, "Burning Arrow", Cell(5, 2));
        var drawn = Assert.Single(Of(events, "CARD_MOVED"), e => Convert.ToInt32(e["int3"]) == 2);
        Assert.Equal("FIGHT_OBJECT_REMOVED", Parent(events, drawn));
    }

    [Fact]
    public void An_Elite_Archer_brought_down_to_one_cell_still_shoots_and_its_range_is_told_first()
    {
        var m = Started();
        m.Game.Summon(0, "Cara Byne", new Cell(3, 2), false);
        var events = Play(m, "Elite Archer", Cell(3, 2));
        int range = events.FindIndex(e => (string)e["eventType"] == "SHOOTER_RANGE"), attack = events.FindIndex(e => (string)e["eventType"] == "ATTACK_GAINED");
        Assert.True(range >= 0 && range < attack);
        Assert.Equal(true, events[range]["bool1"]);
    }

    // Recorded: the three cards of Clinging to Life come out of the Dofus that falls.
    [Fact]
    public void Clinging_to_Life_draws_under_the_Dofus_it_destroys()
    {
        var m = Started();
        var events = Play(m, "Clinging to Life", Cell(0, 1));
        var fell = Assert.Single(Of(events, "FIGHT_OBJECT_REMOVED"));
        Assert.Equal(3, Of(events, "CARD_MOVED").Count(e => e.TryGetValue("parentId", out var p) && Equals(p, fell["id"])));
    }

    // Recorded with Burning Blood: a Mandhal answers its wound before an Edass the Killjoy played later counts it.
    [Fact]
    public void The_one_that_is_hit_answers_before_a_younger_one_counts_it()
    {
        var m = Started();
        var mandhal = m.Game.Summon(1, "Mandhal", new Cell(8, 2), false);
        var edass = m.Game.Summon(0, "Edass the Killjoy", new Cell(1, 4), false);
        var who = Of(Play(m, "Burning Blood", null), "ATTACK_GAINED").Select(e => Convert.ToInt32(e["int1"])).ToList();
        Assert.Equal(new[] { mandhal.Uid, edass.Uid }, who.Take(2));
    }

    // Recorded: the client is told that a Seed hurts more next to a Dogwood Soldier, and when that is over.
    [Fact]
    public void A_Seed_planted_with_a_Dogwood_Soldier_in_play_is_shown_as_stronger()
    {
        var m = Started();
        var soldier = m.Game.Summon(0, "Dogwood Soldier", new Cell(1, 4), false);
        m.Game.PlaceObject(new Cell(4, 3), "Seed", 0);
        var gained = Assert.Single(Of(Play(m, "Curse", Cell(9, 4)), "DAMAGE_GAINED"));
        Assert.Equal(gained["triggerer"], gained["int1"]);
        m.Game.Destroy(soldier);
        Assert.Equal(gained["int1"], Assert.Single(Of(Play(m, "Curse", Cell(9, 4)), "DAMAGE_GAINED"))["int1"]);
    }

    // Recorded with Eniraser: the card goes straight from the board to the hand.
    [Fact]
    public void An_erased_minion_that_dies_goes_from_the_board_to_the_hand()
    {
        var m = Started();
        var tofu = m.Game.Summon(0, "Tofu", new Cell(3, 2), false);
        Assert.Single(Of(Play(m, "Eniraser", Cell(3, 2)), "PERSISTENT_FX"));
        tofu.Life = 1;
        var events = Play(m, "Orb", Cell(3, 2));
        var gone = Assert.Single(Of(events, "FIGHT_OBJECT_REMOVED"));
        var card = Assert.Single(Of(events, "CARD_MOVED").Where(e => e.TryGetValue("parentId", out var p) && Equals(p, gone["id"])));
        Assert.Equal((7, 1), (Convert.ToInt32(card["int3"]), Convert.ToInt32(card["int4"])));
    }

    // Recorded: the Dofus the first one destroys is shown after the last charge.
    [Fact]
    public void Gerbean_shows_the_Dofus_that_falls_once_all_have_charged()
    {
        var m = Started();
        m.Game.Dofus[1][2].Life = 1;
        foreach (var at in new[] { new Cell(8, 2), new Cell(3, 1) }) m.Game.Summon(0, "Crackler", at, false).Life--;
        var events = Play(m, "Gerbean", null);
        int shown = events.FindIndex(e => (string)e["eventType"] == "DOFUS_REVEALED"), last = events.FindLastIndex(e => (string)e["eventType"] == "FIGHT_OBJECT_MOVED");
        Assert.True(last >= 0 && shown > last);
    }

    // The game drops a whole message over one missing 0: this Ayt Diod was never seen, nor the Curse that hit his Sinistro.
    [Fact]
    public void A_Sinistro_comes_and_goes_with_every_number_the_game_wants()
    {
        var m = Started();
        var come = Assert.Single(Of(Play(m, "Ayt Diod", Cell(1, 2), Cell(0, 1)), "PERSISTENT_FX"));
        Assert.Equal((0, true, true), (Convert.ToInt32(come["int2"]), (bool)come["bool1"], (bool)come["bool2"]));
        // any play that hurts the Dofus takes the Sinistro away
        m.Game.Dofus[0][1].Life--;
        var gone = Assert.Single(Of(Play(m, "Curse", Cell(9, 4)), "PERSISTENT_FX"));
        Assert.Equal((0, 0, false, false), (Convert.ToInt32(gone["int2"]), Convert.ToInt32(gone["int3"]), (bool)gone["bool1"], (bool)gone["bool2"]));
    }

    [Fact]
    public void The_Sinistro_is_on_its_Dofus_and_shoots()
    {
        var m = Started();
        var events = Play(m, "Sinistro", Cell(0, 2));
        int dofus = Convert.ToInt32(Assert.Single(Of(events, "PERSISTENT_FX"))["int1"]);
        var foe = m.Game.Summon(1, "Chestnut Bow Meow", new Cell(6, 2), false);
        foreach (var _ in m.Run(new ClientCommand { Type = "EndOfTurnCmd" })) { }
        var all = m.Take().SelectMany(x => Client.Events(x.Body)).ToList();
        int shot = all.FindIndex(e => (string)e["eventType"] == "SINISTRO_SHOT");
        Assert.Equal(dofus, Convert.ToInt32(all[shot]["int1"]));
        var hit = all.Skip(shot).First(e => (string)e["eventType"] == "DAMAGE");
        Assert.Equal((foe.Uid, dofus), (Convert.ToInt32(hit["int1"]), Convert.ToInt32(hit["int2"])));
    }

    [Fact]
    public void A_stunned_minion_wakes_after_the_walk()
    {
        var m = Started();
        var mine = m.Game.Summon(0, "Crackler", new Cell(3, 2), false);
        mine.EnteredTurn = 0;                                                                // it would walk
        m.Game.Stun(mine);
        Play(m, "Curse", Cell(9, 0));
        foreach (var _ in m.Run(new ClientCommand { Type = "EndOfTurnCmd" })) { }
        var all = m.Take().SelectMany(x => Client.Events(x.Body)).Select(e => ((string)e["eventType"], e.TryGetValue("int2", out var v) && v != null ? Convert.ToInt32(v) : -1)).ToList();
        int woke = all.FindIndex(e => e.Item1 == "PROPERTY_UNAPPLIED" && e.Item2 == 18);
        Assert.True(woke > all.FindIndex(e => e.Item1 == "MOVEMENT_PHASE_ENDED"));
    }

    // Recorded: an icon stays on Katar with 2 stars; the one with 1 star acts as it comes.
    [Fact]
    public void Katar_shows_one_lasting_icon_with_two_stars()
    {
        var events = Played("Katar#2", 1, 2, g => { });
        int katar = Num(events.First(e => Kind(e) == "NEW_SUMMON"), "int1");
        Assert.Single(events, e => Kind(e) == "NEW_TRIGGERABLE_CAPACITY" && Num(e, "int1") == katar);
        Assert.DoesNotContain(events, e => Kind(e) == "TRIGGERABLE_CAPACITY_ENDED" && Num(e, "int1") == katar);
    }

    // Recorded: the cards in the other player's hand show the damage Joris takes off, until it is gone.
    [Fact]
    public void Joris_weakens_the_spells_shown_in_the_other_hand_while_it_is_there()
    {
        var boost = Assert.Single(Of(Played("Joris#2", 1, 2, g => { }), "PLAYER_DAMAGES_BOOST"));
        Assert.Equal((1, -2), (Num(boost, "int1"), Num(boost, "sint1")));
        var m = Started();
        m.Game.Players[0].Ap = 10;
        boost = Assert.Single(Of(Play(m, "Joris#2", Cell(1, 2)), "PLAYER_DAMAGES_BOOST"));
        var joris = m.Game.Minions.Single(x => x.Card == "Joris#2");
        joris.Life = 1; joris.Armor = 0;
        m.Game.Players[0].Ap = 10;
        var events = Play(m, "Sacrier's Foot", Cell(1, 2));
        Assert.False(joris.Alive);
        var gone = Assert.Single(Of(events, "PLAYER_DAMAGES_BOOST"));
        Assert.Equal((Num(boost, "int2"), 0), (Num(gone, "int2"), Num(gone, "sint1")));
        Assert.Equal("EFFECT_STOPPED", Kind(events.Single(e => Num(e, "id") == Num(gone, "parentId") && Kind(e) != "CARD_TO_BE_PLAYED")));
    }

    // Recorded: Merkator falls in a fight, and Krobax is told it is alone before Merkator leaves.
    [Fact]
    public void Krobax_is_alone_from_the_blow_that_fells_its_last_Vigilante()
    {
        var m = Started();
        var krobax = m.Game.Summon(0, "Krobax", new Cell(1, 0), false);
        var mate = m.Game.Summon(0, "Beelzebug", new Cell(4, 2), false); var foe = m.Game.Summon(1, "Crackler", new Cell(5, 2), false);
        (mate.Life, mate.Armor, mate.EnteredTurn, foe.Life, foe.MaxLife, foe.Attack) = (1, 0, -5, 20, 20, 9);
        Play(m, "Curse", Cell(9, 0));
        foreach (var _ in m.Run(new ClientCommand { Type = "EndOfTurnCmd" })) { }
        var all = m.Take().SelectMany(x => Client.Events(x.Body)).ToList();
        Assert.False(mate.Alive);
        int left = all.FindIndex(e => Kind(e) == "FIGHT_OBJECT_REMOVED" && Num(e, "int1") == mate.Uid);
        var lost = all.Take(left).Where(e => Kind(e) == "PROPERTY_UNAPPLIED" && Num(e, "int1") == krobax.Uid).Select(e => Num(e, "int2"));
        Assert.Equal(new[] { 3, 0 }, lost);
        Assert.DoesNotContain(all.Skip(left), e => Kind(e) == "PROPERTY_UNAPPLIED" && Num(e, "int1") == krobax.Uid);
        Assert.Empty(m.Game.ClientProblems());
    }

    // Whole matches, a pilot in the client's seat: every god on both sides.
    [Fact]
    public void The_client_always_has_the_same_picture_as_the_match()
    {
        var keys = Deck.BuiltIn.Select(d => d.Key).ToList();
        var refused = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, keys.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            int human = i / 2 % 2;
            var m = Match(keys[i], keys[(i * 7 + 3) % keys.Count], human, (ulong)i + 40);
            PlayOut(m, human, refused.Add, keys[i]);
        });
        Assert.True(refused.Count < 5, string.Join("; ", refused));
    }

    // The log of an offline match says what the bot thought; writing it down must not change how it plays.
    [Fact]
    public void The_diary_tells_what_the_bot_thought_and_how_long()
    {
        var bot = new Planner(new Policy { Think = 8, Beam = 3, Lines = 4, Horizon = 1 });
        var deck = Deck.Find("iop_tofu");
        var diary = new Diary(bot);
        var with = Runner.Play(new Game(deck.Cards, Deck.Find("cra_mid").Cards, 5), diary, new PassPlayer());
        var without = Runner.Play(new Game(deck.Cards, Deck.Find("cra_mid").Cards, 5), new Planner(bot.Policy), new PassPlayer());
        Assert.Equal(without.LogText(), with.LogText());
        var lines = diary.Text().Split('\n');
        Assert.StartsWith("policy ", lines[0]);
        Assert.StartsWith("mulligan: ", lines[1]);
        Assert.StartsWith("turn 1: 1 AP, reserve ", lines[2]);
        Assert.Contains(lines, l => l.StartsWith("  thought ") && l.Contains(" playouts: ") && l.Contains("% "));
        Assert.Contains(lines, l => l.StartsWith("  plays "));
        Assert.Contains(lines, l => l.StartsWith("  ends with ") && l.EndsWith(" s"));
        Assert.StartsWith("thinking per turn: median ", lines[^1]);
        Assert.Equal(diary.Turns.Count, lines.Count(l => l.StartsWith("turn ")));
    }

    /// <summary>A whole match with a quick bot in the client's seat.</summary>
    static void PlayOut(LiveMatch m, int human, Action<string> note, string what)
    {
        m.Note = note;
        var g = m.Game;
        var client = new Client(human);
        var pilot = new Bot(new Policy { Depth2 = 0 });
        void Send(ClientCommand c)
        {
            foreach (var _ in m.Run(c)) Drain();
        }
        void Drain()
        {
            foreach (var (type, body) in m.Take())
                try { client.Read(type, body); }
                catch (Exception e) { throw new Exception($"{what}, turn {g.Round}: {e.Message}\n{string.Join("\n", Client.Events(body).Select(x => $"{x["eventType"]} {Num(x, "id")}<{Num(x, "parentId")} {Num(x, "int1")} {Num(x, "int2")} {Num(x, "uint1")}").TakeLast(60))}"); }
            if (g.Started) Assert.True(g.ClientProblems().Count == 0, $"{what}, turn {g.Round}: {string.Join("; ", g.ClientProblems())}");
        }
        Drain();
        Send(new ClientCommand { Type = "MulliganChoiceCmd", CardIds = g.Players[human].Hand.Where(c => c.Def.Cost > 4).Select(c => c.Uid).ToList() });
        Send(new ClientCommand { Type = "PlayerReadyCmd" });
        for (int n = 0; g.Phase == "play" && n < 3000; n++)
        {
            Assert.Equal(human, g.Active);
            var pick = pilot.Decide(g.SeenBy(human), human);
            if (pick == null) { Send(new ClientCommand { Type = "EndOfTurnCmd" }); pilot.NewTurn(); continue; }
            if (pick.UseReserve) Send(new ClientCommand { Type = "UseAPReserveCmd" });
            var card = g.CardOf(human, pick.Action);
            var c = new ClientCommand { Type = pick.Action.IsSeed ? "PlaySeedCmd" : "PlayCardCmd", CardId = card.Uid };
            if (card.Def.IsMinion)
            {
                c.First = Cell(pick.Action.Cell.Col, pick.Action.Cell.Row);
                if (!pick.Action.Target.IsNone) c.Second = PlaceOf(g, human, pick.Action.Target);
            }
            else c.First = PlaceOf(g, human, pick.Action.Target);
            Send(c);
            if (g.Phase == "play" && g.Players[human].Hand.Contains(card)) { Send(new ClientCommand { Type = "EndOfTurnCmd" }); pilot.NewTurn(); }
        }
        Assert.True(g.Over, "the match never ended");
    }

    // Cards that are in no recorded match, in the client's words too.
    [Fact]
    public void The_cards_never_recorded_play_in_the_clients_words()
    {
        var decks = new[]
        {
            "Arachnoplasm|Badenalty|Black Gobbly|Bloodsucker Tsu Tsu|Bram Beardamon|Fleeflee|Uptown Rat|Feeled Rat|Pruned Rat|White Larva|Attraction|Blood Tie|Offended Oracle|Coney|Adamai#2",
            "Eternal Rest|Movement|Weakening Trap|Boomerang Trap|Necro Drheller|Ghoul Taka|Ghoul|Bat|Pruned Rat|Ratou|King of the Striches|Strichon|Loony Strich|Golden Mummy|Parched",
            "Cottonsock|Burying|Young Drheller|Eniraser|Rallying|Dogwood Soldier|Arachnoplasm|Arachnee|Count Harebourg#2|Fleeflee|Black Gobbly|Defusing|Lucky Find|Badenalty|Attraction",
            "Alibert#1|Julith Jurgen#1|Lilotte#2|Lou#1|Phaerys#1|Remington Smisse#1|Remington Smisse#3|Remington Smisse#2|Ush#2|Ush#3|Ush#1|White Gobbly@232|Guy|Corrupted Drheller|Treacherous Heroine",
        }.Select(d => d.Split('|').SelectMany(n => new[] { n, n, n }).ToList()).ToList();
        var refused = new System.Collections.Concurrent.ConcurrentBag<string>();
        var played = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
        Parallel.For(0, 16, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i =>
        {
            var m = new LiveMatch(new LiveOptions { HumanDeck = decks[i % 4].Select(Registry.IdOf).ToList(), BotDeck = decks[(i + 1 + i / 8) % 4], Human = i / 4 % 2, Seed = (ulong)i });
            PlayOut(m, i / 4 % 2, refused.Add, "deck " + i % 4);
            foreach (var s in m.Game.Stats) foreach (var p in s.Played) played[p.Card] = true;
        });
        Assert.True(refused.Count < 5, string.Join("; ", refused));
        var never = decks.SelectMany(d => d).Distinct().Where(n => !played.ContainsKey(n)).ToList();
        Assert.True(never.Count < 6, "never played: " + string.Join(", ", never));
    }

    // Decks of random cards: whatever meets on the board, the messages hold together.
    [Fact]
    public void Random_decks_play_in_the_clients_words()
    {
        var all = Registry.Defined.Where(d => !d.Token).Select(d => d.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var refused = new System.Collections.Concurrent.ConcurrentBag<string>();
        var wrong = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, 24, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i =>
        {
            var r = new Random(i);
            List<string> Cards() => Enumerable.Range(0, 15).Select(_ => all[r.Next(all.Count)]).SelectMany(n => new[] { n, n, n }).ToList();
            var m = new LiveMatch(new LiveOptions { HumanDeck = Cards().Select(n => Registry.IdOf(n)).ToList(), BotDeck = Cards(), Human = i % 2, Seed = (ulong)i });
            try { PlayOut(m, i % 2, refused.Add, "random deck " + i); }
            catch (Exception e) { wrong.Add(e.Message); }
        });
        Assert.True(wrong.IsEmpty, wrong.Count + " wrong: " + string.Join("\n\n", wrong.Take(8)));
        Assert.True(refused.Count < 5, string.Join("; ", refused));
    }

    static string Kind(Json e) => (string)e["eventType"];
    static int Num(Json e, string k) => e.TryGetValue(k, out var v) && v != null ? Convert.ToInt32(v) : 0;

    [Fact]
    public void A_minions_ability_icon_comes_with_it_and_a_silence_ends_it()
    {
        int goon = 0;
        var events = Played("Maine Goon", 1, 2, g => { });
        var born = events.First(e => Kind(e) == "NEW_SUMMON");
        Assert.Contains(events, e => Kind(e) == "NEW_TRIGGERABLE_CAPACITY" && Num(e, "int1") == Num(born, "int1") && Num(e, "parentId") == Num(born, "id"));
        events = Played("Phaerys#2", 1, 2, g => goon = g.Summon(1, "Maine Goon", new Cell(6, 2), false).Uid);
        var hush = events.First(e => Kind(e) == "FIGHT_OBJECT_SILENCED" && Num(e, "int1") == goon);
        Assert.Contains(events, e => Kind(e) == "TRIGGERABLE_CAPACITY_ENDED" && Num(e, "int1") == goon && Num(e, "parentId") == Num(hush, "id"));
    }

    [Fact]
    public void A_card_with_another_cost_is_told_with_it()
    {
        var m = Started();
        var g = m.Game;
        g.Players[0].Hand.Clear();
        g.AddToHand(0, "Crackler", 1);
        g.Players[0].Ap = 5;
        m.Take();
        var told = Play(m, "Curse", Cell(9, 0)).Where(e => Kind(e) == "PLAYER_CARD_COST_MODIFIED").ToList();
        Assert.Contains(told, e => Num(e, "sint1") == 1);
        Assert.Empty(g.ClientProblems());
    }

    [Fact]
    public void What_is_replaced_on_entering_gets_its_share_before_the_client_hears_of_the_other()
    {
        var events = Played("Black Bow Meow", 1, 2, g =>
        {
            g.Summon(0, "Golden Bow Meow", new Cell(3, 0), false);
            g.Summon(0, "Goultard the Barbarian", new Cell(3, 4), false);
        });
        var known = events.Where(e => Kind(e) == "NEW_SUMMON").ToList();
        known = known.Skip(known.Count - 2).ToList();                 // the ones before are the test's own
        Assert.True(known.Count == 2, string.Join(" ", events.Select(e => Kind(e) + ":" + Num(e, "int1") + "<" + Num(e, "parentId"))));
        foreach (var e in events.Where(e => Kind(e) is "ATTACK_GAINED" or "MOVEMENT_POINT_BOOST"))
            foreach (var born in known.Where(b => Num(b, "int1") == Num(e, "int1"))) Assert.True(events.IndexOf(e) > events.IndexOf(born));
        Assert.Equal(2, events.Count(e => Kind(e) == "ATTACK_GAINED" && known.Any(b => Num(b, "int1") == Num(e, "int1"))));
    }

    [Fact]
    public void Wagnar_makes_spells_in_the_hand_cheaper_too()
    {
        int before = 0, uid = 0;
        Game at = null;
        Played("Wagnar", 1, 2, g => { at = g; var c = g.AddToHand(0, "Orb"); uid = c.Uid; before = g.CostOf(0, c); });
        Assert.Equal(Math.Max(0, before - 1), at.CostOf(0, at.Players[0].Hand.First(c => c.Uid == uid)));
    }

    [Fact]
    public void Rearrangement_brings_the_same_glyph_card_back()
    {
        var events = Played("Rearrangement", 0, 0, g => g.PlaceObject(new Cell(2, 2), "Glyph", 0));
        var gone = events.Single(e => Kind(e) == "FIGHT_OBJECT_REMOVED");
        var card = events.Single(e => Kind(e) == "CARD_MOVED" && Num(e, "parentId") == Num(gone, "id"));
        Assert.Equal((7, 1), (Num(card, "int3"), Num(card, "int4")));
    }

    // Recorded: the Dofus first, then the Glyphs from the far one back.
    [Fact]
    public void Backlash_takes_the_Dofus_before_the_Glyphs()
    {
        var events = Played("Backlash", 9, 1, g =>
        {
            g.Dofus[1][1].Real = false;
            foreach (int col in new[] { 2, 4, 3 }) g.PlaceObject(new Cell(col, 2), "Glyph", 0);
            g.Players[0].Ap = 14;
        });
        var gone = events.Where(e => Kind(e) == "FIGHT_OBJECT_REMOVED").Select(e => Num(e, "int1")).ToList();
        int dofus = Num(events.First(e => Kind(e) == "DOFUS_REVEALED"), "int1");
        Assert.Equal(4, gone.Count);
        Assert.Equal(dofus, gone[0]);
        Assert.Equal(new[] { 1, 2, 0 }, gone.Skip(1).Select(x => gone.Skip(1).OrderBy(y => y).ToList().IndexOf(x)));       // put on columns 2, 4, 3
    }

    // Recorded: Feline Hero returns under the fall of the Dofus, before the fight ends; then he is removed once more.
    [Fact]
    public void Feline_Hero_returns_when_the_Dofus_falls()
    {
        var events = Played("Intimidation", -1, 0, g =>
        {
            int row = Array.FindIndex(g.Dofus[1], d => !d.Real);
            g.Dofus[1][row].Life = 1;
            g.Summon(0, "Feline Hero", new Cell(7, row), false);
        });
        var back = events.Single(e => Kind(e) == "CARD_MOVED" && Num(e, "int3") == 7 && Num(e, "int4") == 1);
        var gone = events.Where(e => Kind(e) == "FIGHT_OBJECT_REMOVED").ToList();
        var dofus = gone.First(e => (bool)e["bool1"] && Num(e, "int1") is >= 92 and <= 101);
        Assert.Equal(Num(dofus, "id"), Num(gone.Single(e => Num(e, "id") == Num(back, "parentId")), "parentId"));
        int end = events.FindIndex(e => Kind(e) == "FIGHT_ENDED");
        Assert.True(events.IndexOf(back) < end);
        Assert.Equal(1, events.Skip(end).Count(e => Kind(e) == "FIGHT_OBJECT_REMOVED"));
    }

    // Recorded: a Bomb played over a prism, which goes under it.
    [Fact]
    public void A_Bomb_card_is_laid_on_the_board()
    {
        var events = Played("Bomb", 1, 1, g => g.RespawnPrisms());
        Assert.Equal((1, 7), (Num(events.First(e => Kind(e) == "CARD_MOVED"), "int3"), Num(events.First(e => Kind(e) == "CARD_MOVED"), "int4")));
        var laid = events.Single(e => Kind(e) == "NEW_A_O_E");
        Assert.Equal(Num(events[0], "int3"), Num(laid, "int3"));
        Assert.Equal(Num(laid, "id"), Num(events.Single(e => Kind(e) == "FIGHT_OBJECT_REMOVED"), "parentId"));
    }

    // Recorded: Second Wind with a full hand.
    [Fact]
    public void A_retrieved_card_that_does_not_fit_goes_under_the_full_hand_and_discards_do_not()
    {
        var events = Played("Second Wind", -1, 0, g =>
        {
            foreach (var n in new[] { "Young Drheller", "Crackler" }) g.Players[0].Discard.Add(n);
            for (int i = 0; i < Game.HAND_LIMIT - 1; i++) g.AddToHand(0, "Tofu");
        });
        var full = events.Single(e => Kind(e) == "HAND_FULL");
        var drheller = events.Single(e => Kind(e) == "CARD_MOVED" && Num(e, "parentId") == Num(full, "id"));
        Assert.Equal(3, Num(drheller, "int4"));
        Assert.Equal(4, events.Count(e => Kind(e) == "CARD_MOVED" && Num(e, "int3") == 2 && Num(e, "int4") == 3 && Num(e, "parentId") == 0));
    }

    // Recorded: the reserve is spent before the card leaves the hand, then its AP come twice.
    [Fact]
    public void The_Sandglass_spends_the_reserve_first()
    {
        LiveGame at = null;
        var events = Played("Xelor's Sandglass", -1, 0, g => { at = g; g.Players[0].Reserve = 4; });
        Assert.Equal((15, 0), (at.Players[0].Ap, at.Players[0].Reserve));
        var kinds = events.Select(Kind).ToList();
        Assert.InRange(kinds.IndexOf("A_P_RESERVE_USED"), 1, kinds.LastIndexOf("CARD_MOVED"));
        Assert.Equal(2, kinds.Count(k => k == "ACTION_POINTS_GAINED"));
    }

    [Fact]
    public void Damage_to_many_goes_from_the_far_column_back()
    {
        var at = new Dictionary<int, int>();
        var events = Played("Sacrier's Foot", 4, 1, g =>
        {
            foreach (int col in new[] { 6, 2, 4 }) at[g.Summon(1, "Crackler", new Cell(col, 1), false).Uid] = col;
        });
        Assert.Equal(new[] { 6, 4, 2 }, events.Where(e => Kind(e) == "DAMAGE" && at.ContainsKey(Num(e, "int1"))).Select(e => at[Num(e, "int1")]).Distinct());
    }

    [Fact]
    public void Minions_dying_together_leave_before_what_they_lent_goes()
    {
        int scout = 0; var dead = new List<int>();
        var events = Played("Sacrier's Foot", 6, 1, g =>
        {
            scout = g.Summon(1, "Elite Scout", new Cell(4, 3), false).Uid;
            foreach (int col in new[] { 6, 5 }) { var m = g.Summon(1, "Grambo Chief", new Cell(col, 1), false); m.Life = 1; m.Armor = 0; dead.Add(m.Uid); }
        });
        var order = events.SkipWhile(e => Kind(e) != "FIGHT_OBJECT_REMOVED").Where(e => Kind(e) == "FIGHT_OBJECT_REMOVED" && dead.Contains(Num(e, "int1")) || Kind(e) == "MOVEMENT_POINT_BOOST" && Num(e, "int1") == scout).Select(Kind).ToList();
        Assert.Equal(2, order.TakeWhile(k => k == "FIGHT_OBJECT_REMOVED").Count());
        Assert.Contains("MOVEMENT_POINT_BOOST", order);
    }

    [Fact]
    public void The_thinking_bot_plays_a_whole_match_in_the_clients_words()
    {
        var bot = Planner.Opponent(Deck.Find("sram_counter").Policy);
        (bot.Policy.Think, bot.Policy.Beam, bot.Policy.Lines, bot.Policy.Wide) = (16, 3, 4, 12);
        var m = Match("cra_mid", "sram_counter", 0, 9, bot);
        var notes = new List<string>();
        m.Note = notes.Add;
        var client = new Client(0);
        void Send(string type)
        {
            foreach (var _ in m.Run(new ClientCommand { Type = type }))
            {
                foreach (var (kind, body) in m.Take()) client.Read(kind, body);
                if (m.Game.Started) Assert.Empty(m.Game.ClientProblems());
            }
        }
        Send("MulliganChoiceCmd"); Send("PlayerReadyCmd");
        for (int n = 0; m.Game.Phase == "play" && n < 60; n++) Send("EndOfTurnCmd");        // the player only passes
        Assert.Equal(1, m.Game.Winner);
        Assert.DoesNotContain(notes, x => x.StartsWith("bot:"));
    }

    static LiveMatch Ready(int human = 0)
    {
        var m = Match("ecaflip_hunter", "iop_forgotten", human, 5);
        foreach (var t in new[] { "MulliganChoiceCmd", "PlayerReadyCmd" }) foreach (var _ in m.Run(new ClientCommand { Type = t })) { }
        m.Take();
        Assert.Equal(human, m.Game.Active);
        return m;
    }

    [Fact]
    public void A_play_the_rules_forbid_is_answered_with_an_error_only()
    {
        var m = Ready();
        var card = m.Game.Players[0].Hand[0];
        foreach (var _ in m.Run(new ClientCommand { Type = "PlayCardCmd", CardId = card.Uid, First = Cell(5, 2) })) { }
        Assert.EndsWith("CommandErrorEvent", Assert.Single(m.Take()).Type);
        Assert.Contains(card, m.Game.Players[0].Hand);
        foreach (var _ in m.Run(new ClientCommand { Type = "PlayCardCmd", CardId = 12345, First = Cell(1, 2) })) { }
        Assert.EndsWith("CommandErrorEvent", Assert.Single(m.Take()).Type);
    }

    [Fact]
    public void Giving_up_ends_the_match_for_the_bot()
    {
        var m = Ready();
        foreach (var _ in m.Run(new ClientCommand { Type = "ResignCmd" })) { }
        var (type, body) = Assert.Single(m.Take());
        Assert.EndsWith("GameFinishedEvent", type);
        Assert.Equal(1, Convert.ToInt32(body["winnerPlayer"]));
    }

    [Fact]
    public void The_opponent_is_named_KrosPlus_AI_and_stands_on_its_pedestal()
    {
        var started = Match("ecaflip_hunter", "iop_forgotten", 0, 5).Take()[0].Body;
        var profile = (Json)((List<Json>)started["players"])[1]["profile"];
        Assert.Equal("KrosPlus AI", ((Json)profile["nickName"])["nickname"]);
        Assert.Contains((List<Json>)profile["custom"], c => Convert.ToInt32(c["slot"]) == 0);
    }

    [Fact]
    public void A_deck_the_match_cannot_use_is_refused()
    {
        Assert.Throws<ArgumentException>(() => new LiveMatch(new LiveOptions { HumanDeck = new List<int> { 1, 2 }, BotDeck = Deck.Find("iop_forgotten").Cards }));
        Assert.Throws<ArgumentException>(() => new LiveMatch(new LiveOptions { HumanDeck = Enumerable.Repeat(99999999, 45).ToList(), BotDeck = Deck.Find("iop_forgotten").Cards }));
    }
}
