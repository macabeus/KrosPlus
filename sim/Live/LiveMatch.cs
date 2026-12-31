#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim.Live
{
    using Json = Dictionary<string, object>;

    /// <summary>A place on the client's board, as its commands give it.</summary>
    public sealed class Place
    {
        /// <summary>CELL, ROW, COLUMN; anything else is no place on the board.</summary>
        public string Kind;
        public int X, Y, Row;
    }

    /// <summary>What the client sends during a match.</summary>
    public sealed class ClientCommand
    {
        /// <summary>MulliganChoiceCmd, PlayerReadyCmd, PlayCardCmd, PlaySeedCmd, UseAPReserveCmd, EndOfTurnCmd or ResignCmd.</summary>
        public string Type;
        public List<int> CardIds = new List<int>();
        public int CardId;
        public Place First, Second;
    }

    public sealed class LiveOptions
    {
        /// <summary>The trading cards of the client's deck.</summary>
        public List<int> HumanDeck;
        public List<string> BotDeck;
        /// <summary>What the bot's deck is called, for the log.</summary>
        public string BotDeckName;
        /// <summary>The bot; null: one with the default policy.</summary>
        public Bot Bot;
        /// <summary>The client's player number: 0 plays first.</summary>
        public int Human;
        public ulong Seed;
        public int HumanGod = 4, BotGod = 1;
        public string HumanName = "You", BotName = "KrosPlus AI";
        public int HumanLevel = 1;
        /// <summary>What each avatar wears: slot -> item.</summary>
        public Dictionary<int, int> HumanLook, BotLook;
    }

    /// <summary>
    /// One match between the client and the bot: give it the client's commands, send the client what
    /// Take() returns. It is the whole "server" of an offline match, with no network in it.
    /// </summary>
    public sealed class LiveMatch
    {
        static readonly string[] boards = { null, "iop", "cra", "eniripsa", "ecaflip", "enutrof", "sram", "xelor", "sacrieur", "feca", "sadida" };
        // The usual look of an avatar: 0 the pedestal it stands on, 1 the trophy, then chat lines and emotes.
        // Without a pedestal the avatar floats over the sea.
        static readonly int[] usualLook = { 403, 145, 795, 892, 365, 437, 90, 900, 718, 19, 464, 429 };

        public readonly LiveGame Game;
        /// <summary>Lines for a log: refused plays.</summary>
        public Action<string> Note = _ => { };
        /// <summary>What the bot thought, for a log after the match.</summary>
        public readonly Diary Diary;
        readonly int human, other;
        bool waiting;

        public LiveMatch(LiveOptions o)
        {
            if (o.HumanDeck == null || o.HumanDeck.Count != 45) throw new ArgumentException($"no usable 45-card deck (got {o.HumanDeck?.Count ?? 0} cards)");
            var unknown = o.HumanDeck.Where(i => Registry.Trading(i) == null).ToList();
            if (unknown.Count > 0) throw new ArgumentException("unknown card ids: " + string.Join(", ", unknown));
            var mine = o.HumanDeck.Select(Registry.NameOf).ToList();
            human = o.Human; other = 1 - human;
            Diary = new Diary(o.Bot ?? new Bot());
            Game = new LiveGame(human == 0 ? mine : o.BotDeck, human == 0 ? o.BotDeck : mine, human, o.Seed, o.HumanDeck);
            Json Player(int i)
            {
                bool me = i == human;
                int god = me ? o.HumanGod : o.BotGod;
                var look = me ? o.HumanLook ?? new Dictionary<int, int>()
                              : o.BotLook ?? Enumerable.Range(0, usualLook.Length).ToDictionary(s => s, s => usualLook[s]);
                return new Json
                {
                    ["index"] = i, ["godId"] = god, ["boardName"] = god > 0 && god < boards.Length ? boards[god] : "iop",
                    ["profile"] = new Json
                    {
                        ["nickName"] = new Json { ["nickname"] = me ? o.HumanName : o.BotName, ["tag"] = "0" }, ["level"] = me ? o.HumanLevel : 1,
                        ["victoryCount"] = 0, ["defeatCount"] = 0,
                        ["custom"] = look.OrderBy(x => x.Key).Select(x => new Json { ["slot"] = x.Key, ["customId"] = x.Value }).ToList(),
                    },
                };
            }
            Game.Send(LiveGame.Public + "GameStartedEvent", ("players", new List<Json> { Player(0), Player(1) }), ("backgroundName", "Bonta"),
                      ("boardColumnsCount", Sim.Game.COLS), ("boardRowsCount", Sim.Game.ROWS), ("myIndex", human), ("myCardsCount", mine.Count),
                      ("opponentCardsCount", o.BotDeck.Count), ("gameType", "VERSUS_IA"), ("dofusBaseLife", Sim.Game.DOFUS_LIFE));
            Game.Offer();
        }

        /// <summary>Does the simulator play this trading card with its whole effect?</summary>
        public static bool PlaysInFull(int tradingCard) =>
            Registry.Trading(tradingCard) is TradingCard && !Registry.Get(Registry.NameOf(tradingCard)).EffectIgnored;

        /// <summary>The messages for the client since the last call: the type and the content (dictionaries, lists,
        /// strings, numbers and booleans).</summary>
        public List<(string Type, Json Body)> Take()
        {
            var messages = Game.Outbox;
            Game.Outbox = new List<(string, Json)>();
            return messages;
        }

        /// <summary>Run a command, and the bot's turn when it is its turn. It stops after every step that made
        /// messages, so that they can go out while the bot thinks.</summary>
        public IEnumerable<bool> Run(ClientCommand c)
        {
            var g = Game;
            switch (c.Type)
            {
                case "MulliganChoiceCmd" when g.Phase == "mulligan" && !g.MulliganDone[human]:
                    g.Exchange(c.CardIds, Diary.Mulligan(Game.SeenBy(other), other));
                    waiting = true;
                    yield return true;
                    break;
                case "PlayerReadyCmd" when waiting:
                    waiting = false;
                    g.Begin();
                    yield return true;
                    break;
                case "ResignCmd" when g.Phase != "over":
                    g.Concede(human);
                    yield return true;
                    break;
                case "PlayCardCmd":
                case "PlaySeedCmd":
                    if (g.Phase == "play" && g.Active == human) Play(c); else Refuse("not your turn");
                    yield return true;
                    break;
                case "UseAPReserveCmd" when g.Phase == "play" && g.Active == human && g.Players[human].Reserve > 0:
                    g.Act(GameAction.Reserve);
                    yield return true;
                    break;
                case "EndOfTurnCmd" when g.Phase == "play" && g.Active == human:
                    g.Act(GameAction.End);
                    yield return true;
                    break;
            }
            foreach (var step in BotTurn()) yield return step;
        }

        void Refuse(string why)
        {
            Note("refused: " + why);
            Game.Send(LiveGame.Playing + "CommandErrorEvent");
        }

        void Play(ClientCommand c)
        {
            bool seed = c.Type == "PlaySeedCmd";
            int i = seed ? -1 : Game.Players[human].Hand.FindIndex(x => x.Uid == c.CardId);
            if (i < 0 && !seed) { Refuse($"card {c.CardId} is not in hand"); return; }
            int before = Game.Outbox.Count;
            try
            {
                var action = seed ? GameAction.Plant(c.First == null ? Target.None : Target.At(new Cell(c.First.X, c.First.Y))) : ActionOf(Game, human, i, c.First, c.Second);
                // the client may play some minions without their optional second target
                Game.TargetOptional = action.Target.IsNone && !action.Cell.IsNone;
                Game.Act(action);
                Game.Outbox.Insert(before, (LiveGame.Playing + "PlayCardSuccessEvent", new Json()));
            }
            catch (IllegalPlayException e) { Refuse(e.Message); }
            finally { Game.TargetOptional = false; Game.Pointed = default; }
        }

        /// <summary>The client's one or two places as the simulator's cell and target.</summary>
        public static GameAction ActionOf(Game g, int human, int i, Place first, Place second)
        {
            var d = g.Players[human].Hand[i].Def;
            Cell at = default;
            int reveal = -1;
            var aim = first;
            if (d.IsMinion)
            {
                at = new Cell(first?.X ?? 0, first?.Y ?? 0);
                aim = second;
                if (d.Keywords.Contains("necro") && aim != null && aim.X == Sim.Game.DofusCol(human)) reveal = aim.Y;
            }
            if (second?.Kind == "CELL") g.Pointed = new Cell(second.X, second.Y);
            var legal = g.TargetsFor(human, d);
            Target target = default;
            if (aim != null && (aim.Kind == "CELL" || aim.Kind == "ROW" || aim.Kind == "COLUMN"))
            {
                int x = aim.X, y = aim.Kind == "ROW" ? aim.Row : aim.Y;
                var tries = new List<Target>();
                if (g.MinionAt(x, y) is Minion m) tries.Add(m);
                tries.Add(Target.At(new Cell(x, y)));
                tries.Add(Target.Row(y));
                for (int o = 0; o < 2; o++) if (x == Sim.Game.DofusCol(o)) tries.Add(Target.Dofus(o, y));
                target = tries.FirstOrDefault(legal.Contains);
                if (target.IsNone && d.AnyCell) target = tries[tries[0].Kind == 'c' ? 0 : 1];
                if (target.IsNone) target = legal.FirstOrDefault(t => t.Kind == 'c' && t.A == x);
                if (target.IsNone && aim.Kind == "COLUMN") target = legal.FirstOrDefault(t => t.Kind == 'm' && g.Minions.Any(m => m.Uid == t.A && m.Col == x));
                // what the bot is not offered because it is pointless, a player may do all the same
                if (target.IsNone && d.Aim > 1 && reveal < 0) target = tries.FirstOrDefault(t => (t.Kind == 'm' || t.Kind == 'd') && g.Aimed(human, d, d.Aim, t));
            }
            if (target.IsNone && !legal.Contains(Target.None) && (aim != null || !d.IsMinion))
                throw new IllegalPlayException($"{d.Name}: no legal target there");
            return GameAction.Play(i, at, target, reveal);
        }

        IEnumerable<bool> BotTurn() => Game.Phase == "play" && Game.Active == other ? Runner.Steps(Game, Diary, e => Note("bot: " + e)) : new bool[0];
    }
}
