using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim.Review
{
    /// <summary>
    /// What a play told its player in the middle of a turn: a die, a coin, a drawn card, a shown Dofus, what came or went where by
    /// luck. The review judges what comes after it apart from what came before. Read from the recorded messages, so saved reviews
    /// need not hold it.
    /// </summary>
    public sealed class Learned
    {
        public int Seq;                                  // the message that told it
        public string Kind = "";                         // die, coin, card (drawn), dofus, given (a card not from the deck), lost (from the deck to the discard pile), summon, row (a minion changed it), gift (Kwismas)
        public string Card = "";                         // what threw it; else the card or minion it is about
        public string By = "";                           // the card that did it
        public int Value;                                // of the die or coin
        public int Row;                                  // of the Dofus or minion
        public bool Mine, Real;

        public static List<Learned> Of(IEnumerable<(int Seq, string Json)> messages, int me)
        {
            static int I(JsonItem e, string k) => (int)e.Number(k);
            static string Name(int id) => Registry.NameOf(id) is string n ? Registry.Plain(n).Replace(" Token", "") : "";
            var rows = Enumerable.Range(0, 10).Select(i => i % 5).ToArray();       // a Dofus can change its row
            var minions = new Dictionary<int, (string Card, int Row)>();
            var all = new List<Learned>();
            foreach (var (seq, json) in messages)
            {
                var body = JsonItem.Parse(json);
                if (!body.TryGetProperty("events", out _)) continue;
                foreach (var e in body.List("events"))
                {
                    int o = I(e, "int1"), from = I(e, "int3"), to = I(e, "int4");
                    string by = Name(I(e, "relatedTradingCardId")), card = Name(I(e, "uint1"));
                    void Add(string kind, string what, int row = 0) => all.Add(new Learned { Seq = seq, Kind = kind, Card = what, By = by, Row = row, Mine = o == me });
                    switch (e.Text("eventType"))
                    {
                        case "FIGHT_OBJECT_MOVED" when e.TryGetProperty("cellCoord2", out var at):
                            if (o is >= 92 and <= 101) rows[o - 92] = I(at, "y");
                            else if (minions.TryGetValue(o, out var m) && m.Row != I(at, "y"))
                            {
                                minions[o] = (m.Card, I(at, "y"));
                                if (by != "") Add("row", m.Card, I(at, "y"));
                            }
                            break;
                        case "NEW_SUMMON" when e.TryGetProperty("cellCoord1", out var at):
                            minions[o] = (card, I(at, "y"));
                            if (by != "") Add("summon", card, I(at, "y"));
                            break;
                        case "NEW_A_O_E" when by == "Kwismas Queen": Add("gift", card); break;
                        case "DICE_THROW": all.Add(new Learned { Seq = seq, Kind = I(e, "int3") == 2 ? "coin" : "die", Card = by, By = by, Value = I(e, "int2") }); break;
                        case "CARD_MOVED" when o == me && from == 2 && to == 1: Add("card", card); break;
                        case "CARD_MOVED" when o == me && from == 2 && to == 3 && by != "": Add("lost", card); break;
                        case "CARD_MOVED" when card == "Comen Goe" && by == card && to is 1 or 4:
                            // the coin before it: to its owner's hand or to the other's
                            if (all.LastOrDefault(l => l.Kind == "coin" && l.Card == card) is Learned coin) (coin.Real, coin.Mine) = (true, o == me == (to == 1));
                            break;
                        // made, from a discard pile, or from the enemy: not what returns from the board, and a prism gives always the same
                        case "CARD_MOVED" when o == me && to == 1 && from != 7 && by != "" && !by.EndsWith("Prism"): Add("given", card); break;
                        case "DOFUS_REVEALED" when o is >= 92 and <= 101:
                            all.Add(new Learned { Seq = seq, Kind = "dofus", By = by, Row = rows[o - 92], Mine = (o - 92) / 5 == me, Real = I(e, "int2") > 0 });
                            break;
                    }
                }
            }
            return all;
        }

        // What a coin decided: the first effect of "X OR Y", and the second.
        static readonly Dictionary<string, (string First, string Second)> coins = new Dictionary<string, (string, string)>
        {
            ["All or Nothing"] = (": your minions charged 2 cells", ": your minions moved back 2 cells"),
            ["Arty Romi"] = (" drew a card", " drew nothing"),
            ["Catar"] = (" gained 2 AT", " took 2 damage"),
            ["Clawer Tonkino"] = (" took 1 damage", " took 2 damage"),
            ["Comen Goe"] = (" went back to its owner", " went to the other player"),
            ["Craps"] = (" did 6 damage to the enemy Dofus", " did 3 damage to the enemy Dofus"),
            ["Felinor"] = (" gave you an Ecaflip Die", " gave you a Loaded Die"),
            ["Grufon"] = (" showed the enemy Dofus", " showed nothing"),
            ["Remus"] = (" gave you a Crook Die", " gave you Cheating"),
            ["Roll Again"] = (" drew 2 cards", " drew 1 card"),
            ["Untamed Recruit"] = (" gained 1 AR", " took 1 damage"),
            ["Wendy Fall"] = (" stayed in play", " came back to your hand"),
        };

        // What these do to the board and the hand is luck. What others do there is said only when there is nothing else to say.
        static readonly HashSet<string> lucky = new HashSet<string>
        {
            "Dwarfants", "Elite Young Drheller", "Emperor Jellix", "Green Larva", "Hunter", "King Jellix", "Kwismas Queen", "Loot", "Meowxchange", "Mushd", "Nomekop Wodly",
            "Pet Drheller", "Royal Drheller", "Scoundrel", "Soul Switch", "Strawberry Jelly", "Strich", "Swindler",
        };

        /// <summary>All that one play told, as a sentence or two: "Die Alright rolled a 6." Empty for nothing.</summary>
        public static string Text(IEnumerable<Learned> what, int me)
        {
            static string And(IEnumerable<string> of) { var x = of.ToList(); return x.Count < 2 ? string.Concat(x) : string.Join(", ", x.Take(x.Count - 1)) + " and " + x[x.Count - 1]; }
            string In(Learned l) => (l.Card == "" ? "a minion" : l.Card) + " in row " + ToldPlay.Lane(l.Row, me);
            var list = what.ToList();
            var said = new List<string>();
            List<string> Drawn(Func<Learned, bool> which) => list.Where(l => l.Kind == "card" && which(l)).Select(l => l.Card == "" ? "a card" : l.Card).ToList();
            foreach (var by in list.Where(l => l.Kind == "die").GroupBy(l => l.Card))
                said.Add((by.Key == "" ? "The die" : by.Key) + " rolled " + And(by.Select(l => l.Value.ToString())) + ".");
            var thrown = new HashSet<string>(list.Where(l => l.Kind == "coin").Select(l => l.Card));
            foreach (var c in list.Where(l => l.Kind == "coin"))
            {
                string did = !coins.TryGetValue(c.Card, out var x) ? c.Value == 1 ? ": the first of its two effects" : ": the second of its two effects" : c.Value == 1 ? x.First : x.Second;
                if (c.Real) did = c.Mine ? " went to your hand" : " went to the enemy's hand";
                if (c.Card == "Roll Again" && Drawn(l => l.By == c.Card) is var two && two.Count > 0 && thrown.Count == list.Count(l => l.Kind == "coin")) did += ": " + And(two);
                said.Add((c.Card == "" ? "The coin" : c.Card) + did + ".");
            }
            bool nothing = !list.Any(l => l.Kind is "die" or "coin" or "card" or "dofus");
            foreach (var by in list.Where(l => l.Kind is "summon" or "row" or "given" or "lost" or "gift" && !thrown.Contains(l.By) && (nothing || lucky.Contains(l.By))).GroupBy(l => (l.Kind, l.By)))
            {
                string cards = And(by.Select(l => l.Card == "" ? "a card" : l.Card));
                said.Add(by.Key.By + by.Key.Kind switch
                {
                    "row" when by.All(l => l.Card == l.By) => " moved to row " + ToldPlay.Lane(by.Last().Row, me),
                    "row" => " moved " + And(by.Select(l => In(l).Replace(" in row ", " to row "))),
                    "summon" => " summoned " + And(by.Select(In)),
                    "gift" => " put " + by.Count() + (by.Count() == 1 ? " gift" : " gifts") + " on the board",
                    "lost" => " sent " + cards + " from your deck to the discard pile",
                    _ => " gave you " + cards,
                } + ".");
            }
            var drawn = Drawn(l => l.By != "Roll Again" || !thrown.Contains(l.By));
            if (drawn.Count > 0) said.Add("You drew " + And(drawn) + ".");
            foreach (var side in list.Where(l => l.Kind == "dofus").GroupBy(l => l.Mine))
            {
                string whose = side.Key ? "Your" : "The enemy";
                if (side.Count() < 3) foreach (var d in side) said.Add(whose + " Dofus in row " + ToldPlay.Lane(d.Row, me) + " is " + (d.Real ? "real" : "a fake") + ".");
                else said.Add((side.Key ? "Your" : "The enemy's") + " real Dofus are in rows " + And(side.Where(d => d.Real).Select(d => ToldPlay.Lane(d.Row, me)).OrderBy(r => r).Select(r => r.ToString())) + ".");
            }
            return string.Join(" ", said);
        }
    }
}
