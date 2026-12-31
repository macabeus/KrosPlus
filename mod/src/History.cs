// Match history: every match played with KrosPlus on is saved in a SQLite file on this computer,
// so it can be replayed in the game (Replay.cs) and read later by people or coding agents.
//
//   macOS:   ~/Library/Application Support/KrosPlus/matches.db
//   Windows: %APPDATA%\KrosPlus\matches.db
//
// Recording only listens: an extra message processor on the game's own connection that never
// claims a message, plus the event hook the overlay already uses. Nothing is sent anywhere.
// The tables are described in docs/match-history.md and in the file's own `meta` table.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using Ankama.OMG.Games.Common;
using Ankama.OMG.Games.Data.Events;
using Ankama.OMG.Games.GamesDraftPublicProtocol;
using Ankama.OMG.Games.GamesPlayingPublicProtocol;
using Ankama.OMG.Games.GamesPublicProtocol;
using Ankama.OMG.Network;
using Ankama.OMG.Player.PlayerPublicProtocol;
using Ankama.SpinConnection;
using Assets.Code.Game.Events;
using Assets.Code.Game.Main;
using com.ankama.omg.data;
using Google.Protobuf;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace KrosPlus
{
    public static class HistoryDb
    {
        public static string Home
        {
            get
            {
                var env = Environment.GetEnvironmentVariable("KROSPLUS_HOME");
                if (!string.IsNullOrWhiteSpace(env)) return env;
                if (Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor)
                    return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KrosPlus");
                var home = Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.Personal);
                return Path.Combine(home, "Library", "Application Support", "KrosPlus");
            }
        }

        public static string FilePath => Path.Combine(Home, "matches.db");

        static BlockingCollection<Action<Sqlite>> queue;
        static Thread thread;
        static bool failed;
        public static bool Failed => failed;

        // Runs an action on the writer thread, inside a transaction shared with the actions queued
        // at the same moment. The game's frame never waits for the disk.
        public static void Post(Action<Sqlite> action)
        {
            if (failed) return;
            if (thread == null)
            {
                queue = new BlockingCollection<Action<Sqlite>>();
                thread = new Thread(Run) { IsBackground = true, Name = "KrosPlus history" };
                thread.Start();
                Application.quitting += Flush;
            }
            try { queue.Add(action); } catch (InvalidOperationException) { }
        }

        public static void Flush()
        {
            if (thread == null) return;
            try { Recorder.Close(); } catch { }
            queue.CompleteAdding();
            thread.Join(3000);
        }

        static void Run()
        {
            Sqlite db;
            try { db = Open(); }
            catch (Exception e) { failed = true; Debug.LogWarning("[KrosPlus] history disabled: " + e.Message); return; }
            using (db)
            {
                try { FillRecords(db); } catch (Exception e) { Debug.LogWarning("[KrosPlus] history records: " + e.Message); }
                foreach (var first in queue.GetConsumingEnumerable())
                {
                    try
                    {
                        db.Exec("BEGIN");
                        Do(db, first);
                        while (queue.TryTake(out var next, 100)) Do(db, next);
                        db.Exec("COMMIT");
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("[KrosPlus] history: " + e.Message);
                        try { db.Exec("ROLLBACK"); } catch { }
                    }
                }
            }
        }

        // Matches saved before the wins and losses had columns: read from the match's own
        // GameStartedEvent, once (later starts find nothing left to fill).
        static void FillRecords(Sqlite db)
        {
            var rows = db.Query(@"SELECT m.id, m.my_index, s.data FROM matches m
                JOIN messages s ON s.match_id = m.id AND s.type LIKE '%.GameStartedEvent'
                WHERE m.my_wins IS NULL AND m.opponent_wins IS NULL ORDER BY m.id, s.seq");
            if (rows.Count == 0) return;
            var done = new HashSet<long>();
            db.Exec("BEGIN");
            try
            {
                foreach (var r in rows)
                {
                    long id = (long)r[0];
                    if (!done.Add(id) || !(r[2] is byte[] data)) continue;
                    var gs = GameStartedEvent.Parser.ParseFrom(data);
                    int mine = r[1] == null ? gs.MyIndex : Convert.ToInt32(r[1]);
                    var me = gs.Players.FirstOrDefault(p => p.Index == mine);
                    var opp = gs.Players.FirstOrDefault(p => p.Index != mine);
                    db.Run("UPDATE matches SET my_wins = ?, my_losses = ?, opponent_wins = ?, opponent_losses = ? WHERE id = ?",
                           me?.Profile?.VictoryCount, me?.Profile?.DefeatCount, opp?.Profile?.VictoryCount, opp?.Profile?.DefeatCount, id);
                }
                db.Exec("COMMIT");
            }
            catch { try { db.Exec("ROLLBACK"); } catch { } throw; }
            Debug.Log("[KrosPlus] history: wins and losses filled for " + done.Count + " earlier matches");
        }

        static void Do(Sqlite db, Action<Sqlite> a)
        {
            try { a(db); } catch (Exception e) { Debug.LogWarning("[KrosPlus] history write: " + e.Message); }
        }

        public static Sqlite Open(bool readOnly = false)
        {
            if (readOnly) return File.Exists(FilePath) ? new Sqlite(FilePath, readOnly: true) : null;
            Directory.CreateDirectory(Home);
            var db = new Sqlite(FilePath);
            db.Exec("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;");
            try { HistorySchema.Prepare(db); }
            catch { db.Dispose(); throw; }
            return db;
        }
    }

    // Collects one match at a time from the live connection.
    public static class Recorder
    {
        sealed class ByReference : IEqualityComparer<object>
        {
            public new bool Equals(object a, object b) => ReferenceEquals(a, b);
            public int GetHashCode(object o) => RuntimeHelpers.GetHashCode(o);
        }

        static OmgServerConnection hooked;
        static SpinConnection<MessageAndServiceId, IMessage>.MessageProcessor processor;
        // The connection puts back a message no frame took and offers it again on a later frame:
        // remember the objects already saved.
        static readonly HashSet<object> seen = new HashSet<object>(new ByReference());

        static long matchId;           // 0: no match being recorded
        static int myIndex = -1, msgSeq, evtSeq, turn, turnPlayer = -1;
        static readonly Stopwatch clock = new Stopwatch();
        static float closeAt;          // after GameFinishedEvent, keep the rank updates that follow
        static FightInfo eventsFight;
        static readonly Dictionary<int, uint> instances = new Dictionary<int, uint>();   // card instance -> card id, this match
        static string signature;

        public static bool Recording => matchId != 0;
        public static int Turn => turn;

        // Called every frame by the overlay.
        public static void Update()
        {
            var c = OmgMain.Connection;
            if (c != null && !(c is ReplayConnection) && !ReferenceEquals(c, hooked))
            {
                if (processor == null) processor = OnMessage;
                try { hooked?.Unregister(processor); } catch { }
                c.Register(processor);
                hooked = c;
                Tap(c);
                Debug.Log("[KrosPlus] recording on the game connection");
            }
            while (sent.TryDequeue(out var s))
                if (matchId != 0 && Settings.MatchHistory && !Replayer.Active) Save(s.Message, "client", s.T);
            if (!catalogued && Settings.MatchHistory) Catalogue();
            if (matchId != 0 && closeAt > 0 && Time.unscaledTime > closeAt) Close();
            if (matchId != 0 && closeAt == 0)
            {
                // Left without a GameFinishedEvent (stopped watching, gave up on a rejoin): once
                // back in the menus for a while, the match is over. A reconnection goes through
                // the login states instead, and keeps the match open.
                var state = MainStateMachine.Instance != null ? MainStateMachine.Instance.CurrentState : null;
                if (state is FightState) { sawFight = true; outSince = -1f; }
                else if (sawFight && (state is MainMenuState || state is MatchMakingState))
                {
                    if (outSince < 0f) outSince = Time.unscaledTime;
                    else if (Time.unscaledTime - outSince > 5f) Close();
                }
            }
        }

        // What the game sends goes through the connection's codec: wrapped, to keep the player's
        // mulligan choice (the server's MulliganDoneEvent says which cards went, not when).
        // The wrapper only looks; every message is encoded by the game's own codec.
        sealed class SendTap : IApplicationCodec<MessageAndServiceId, IMessage>
        {
            readonly IApplicationCodec<MessageAndServiceId, IMessage> inner;
            public SendTap(IApplicationCodec<MessageAndServiceId, IMessage> inner) { this.inner = inner; }

            public bool TrySerialize(MessageAndServiceId t, out byte[] result)
            {
                try
                {
                    var m = t?.message;
                    if (m != null && m.GetType().Name == "MulliganChoiceCmd")
                        sent.Enqueue(new Sent { Message = m, T = clock.ElapsedMilliseconds });
                }
                catch { }
                return inner.TrySerialize(t, out result);
            }

            public bool TryDeserialize(byte[] data, out IMessage result) => inner.TryDeserialize(data, out result);
        }

        struct Sent { public IMessage Message; public long T; }
        static readonly ConcurrentQueue<Sent> sent = new ConcurrentQueue<Sent>();

        static void Tap(OmgServerConnection c)
        {
            try
            {
                var f = typeof(SpinConnection<MessageAndServiceId, IMessage>).GetField("m_codec", BindingFlags.Instance | BindingFlags.NonPublic);
                if (f?.GetValue(c) is IApplicationCodec<MessageAndServiceId, IMessage> codec && !(codec is SendTap))
                    f.SetValue(c, new SendTap(codec));
            }
            catch (Exception e) { Debug.LogWarning("[KrosPlus] mulligan choice not recorded: " + e.Message); }
        }

        static bool sawFight;

        // Every card of the game, once per start, when the main menu shows (the cards and their
        // texts are loaded by then): what a script needs to read the history without the game.
        static bool catalogued;
        static void Catalogue()
        {
            try
            {
                var gs = GameSingleton.Instance;
                if (gs == null || !(MainStateMachine.Instance?.CurrentState is MainMenuState)) return;
                catalogued = true;
                var rows = new List<object[]>();
                foreach (var c in gs.AllTradingCards)
                {
                    var data = c?.CardData;
                    if (data == null) continue;
                    var summon = data as SummonCardData;
                    string text = null;
                    try { text = Plain(i18n.DisplayedDescription(c.CardDataAsset)); } catch { }
                    string families = summon == null ? null
                        : string.Join(",", summon.Families.Where(f => f != SummonFamily.None).Select(f => f.ToString()));
                    rows.Add(new object[]
                    {
                        (long)(uint)c.Id, (long)data.Id.Value, Tracker.Name(c), text, c.CardType.ToString(), data.CostAP,
                        summon?.Attack, summon?.Life, summon?.MovementPoint, Rarity(data.Rarity),
                        data.GodType == God.None ? null : data.GodType.ToString(), string.IsNullOrEmpty(families) ? null : families,
                        data.IsToken ? 1 : 0, c.IsVisibleInCollection ? 1 : 0
                    });
                }
                var gods = Enum.GetValues(typeof(God)).Cast<God>().Where(g => g != God.None).ToList();
                HistoryDb.Post(db =>
                {
                    foreach (var r in rows)
                        db.Run(@"INSERT OR REPLACE INTO cards(id, data_id, name, text, type, cost, attack, life, mp, rarity, god, families, token, collectible)
                                 VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?)", r);
                    foreach (var g in gods) db.Run("INSERT OR REPLACE INTO gods(id, name) VALUES (?,?)", (int)g, g.ToString());
                });
                Debug.Log("[KrosPlus] " + rows.Count + " cards saved in the history");
            }
            catch (Exception e) { Debug.LogWarning("[KrosPlus] cards: " + e.Message); }
        }

        static string Rarity(CardRarity r)
        {
            switch (r)
            {
                case CardRarity.Silver: return "uncommon";
                case CardRarity.Gold: return "rare";
                default: return r.ToString().ToLowerInvariant();
            }
        }

        // Card text without markup: "<b>@dice damage=1d6@</b>" becomes "1d6".
        static string Plain(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            text = System.Text.RegularExpressions.Regex.Replace(text, "</?[a-zA-Z][^>]*>", "");
            text = System.Text.RegularExpressions.Regex.Replace(text, "@[a-zA-Z_]+ [a-zA-Z_]+=([^@]+)@", "$1");
            text = text.Replace("\\_", " ").Replace("\\n", " ");
            return System.Text.RegularExpressions.Regex.Replace(text, "[\\s\u00a0]+", " ").Trim();   // newlines, \r, no-break spaces
        }
        static float outSince = -1f;

        static bool OnMessage(IMessage m)
        {
            try
            {
                if (m is DraftStateEvent draft) { Overlay.OnDraftState(draft); if (draft.Step == DraftStep.GodChoice) godChoice = draft; else lastDraft = draft; }
                if (m == null || !Settings.MatchHistory || Replayer.Active) return false;
                if (!seen.Add(m)) return false;
                if (seen.Count > 20000) { seen.Clear(); seen.Add(m); }
                Handle(m);
            }
            catch (Exception e) { Debug.LogWarning("[KrosPlus] record: " + e.Message); }
            return false;   // never takes a message away from the game
        }

        /// A message of an offline match, as the game took it: such a match is on no connection of the server.
        public static void TakeOffline(IMessage m, DeckCards deck)
        {
            if (!Settings.MatchHistory || Replayer.Active) return;
            offlineDeck = deck;
            try { Handle(m); }
            catch (Exception e) { Debug.LogWarning("[KrosPlus] record: " + e.Message); }
            finally { offlineDeck = null; }
        }
        static DeckCards offlineDeck;                    // set while a message of an offline match is saved

        /// What the player sent in an offline match: only the mulligan choice is kept, as in the others.
        public static void OfflineSent(IMessage m) { if (m?.GetType().Name == "MulliganChoiceCmd") sent.Enqueue(new Sent { Message = m, T = clock.ElapsedMilliseconds }); }

        /// The last match of the player's that came to its end since the game started, 0 if none did.
        public static long LastFinished { get; private set; }

        static void Handle(IMessage m)
        {
            switch (m)
            {
                case PlayerAccountLoadedEvent _:
                case PlayerGodStatisticsLoadedEvent _:
                case ListCollectionCardsEvent lc when !lc.Incremental:
                    Account(m);
                    break;
                case DraftStateEvent ds when ds.Step != DraftStep.GodChoice:
                    Draft(ds, 0);
                    break;
                case GameStartedEvent gs:
                    if (matchId != 0) Close();
                    Begin(gs, rejoined: false);
                    break;
                case ReconnectionGlobalInfoEvent re when re.InitialInfo != null:
                    if (matchId != 0 && Signature(re.InitialInfo) == signature)
                    {
                        var id = matchId;
                        HistoryDb.Post(db => db.Run("UPDATE matches SET rejoined = 1, replayable = 0 WHERE id = ?", id));
                    }
                    else
                    {
                        if (matchId != 0) Close();
                        Begin(re.InitialInfo, rejoined: true);
                    }
                    break;
            }
            if (matchId == 0) return;
            if (Offline.Active && offlineDeck == null) return;      // from the server, about something else

            if (Private(m)) return;
            if (m.GetType().Name == "SessionCreationResult") { m = Reconnected(m); if (m == null) return; }

            if (m is StartOfTurnEvent st) { turn = st.Turn; turnPlayer = st.PlayerIndex; if (turn <= 1 && st.PlayerIndex >= 0) First(st.PlayerIndex); }
            Save(m);

            switch (m)
            {
                case GameFinishedEvent gf: Finished(gf); break;
                case PlayerSeasonalRankUpdateEvent ru: Rank(ru); break;
            }
        }

        // Never written to the file: access tokens, and the connection's own login messages.
        static bool Private(IMessage m)
        {
            var t = m.GetType();
            if (t.Name.IndexOf("Token", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            var ns = t.Namespace ?? "";
            return ns.StartsWith("Ankama.Spin", StringComparison.Ordinal) && t.Name != "SessionCreationResult";
        }

        // The game lost the connection in the middle of the match and got it back (a soft
        // reconnection: the server goes on from the last event the game had, and sends again the
        // end of its last batch). Kept as a marker, without the session id.
        static IMessage Reconnected(IMessage m)
        {
            var fields = m.Descriptor.Fields;
            var reco = fields.InDeclarationOrder().FirstOrDefault(f => f.Name == "reconnection");
            if (reco == null || !(reco.Accessor.GetValue(m) is bool b) || !b) return null;
            var copy = m.Descriptor.Parser.ParseFrom(m.ToByteArray());
            foreach (var f in fields.InDeclarationOrder())
                if (f.Name == "session") f.Accessor.Clear(copy);
            return copy;
        }

        // The account as the last login gave it: decks, collection, god statistics.
        static void Account(IMessage m)
        {
            var type = m.GetType().Name; var json = MessageJson.Format(m);
            var at = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            HistoryDb.Post(db => db.Run("INSERT OR REPLACE INTO account(type, received_at, json) VALUES (?,?,?)", type, at, json));
        }

        // The card choices of a draft (DraftHistory.cs), and the match played with its deck, if any.
        static DraftStateEvent lastDraft, godChoice;   // godChoice: the last state of the god's choice, before the cards
        static void Draft(DraftStateEvent m, long match)
        {
            var deck = m.DeckTradingCards.ToList(); var offered = m.PendingCards.ToList();
            string god = ((God)m.CurrentGod.GetValueOrDefault()).ToString();
            // Null when the choice of the god was not seen; empty when the first one was kept.
            var gods = m.GodsRefused.Count > 0 ? m.GodsRefused : godChoice != null && godChoice.CurrentGod == m.CurrentGod ? godChoice.GodsRefused : null;
            string refused = gods == null ? null : string.Join(",", gods.Select(g => ((God)g).ToString()));
            var now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            long newId = NextId();
            HistoryDb.Post(db =>
            {
                long id = DraftHistory.Save(db, newId, now, god, refused, deck, offered);
                if (id != 0 && match != 0) db.Run("UPDATE matches SET draft_id = ? WHERE id = ?", id, match);
            });
        }

        static string Signature(GameStartedEvent gs) =>
            string.Join("/", gs.Players.OrderBy(p => p.Index).Select(p => p.GodId + ":" + p.BoardName)) + "/" + gs.BackgroundName + "/" + gs.MyIndex;

        static void Begin(GameStartedEvent gs, bool rejoined)
        {
            myIndex = gs.MyIndex;
            LastFinished = 0;
            msgSeq = evtSeq = 0; turn = 0; turnPlayer = -1; closeAt = 0; eventsFight = null; sawFight = false; outSince = -1f;
            signature = Signature(gs);
            instances.Clear();
            clock.Restart();
            seen.Clear();
            var me = gs.Players.FirstOrDefault(p => p.Index == gs.MyIndex);
            var opp = gs.Players.FirstOrDefault(p => p.Index != gs.MyIndex);
            bool watched = false, oppAi = false;
            try { watched = MainStateMachine.Instance.CurrentState is FightState fs && fs.IsSpectator; } catch { }
            string gameType = offlineDeck != null ? "Offline" : gs.GameType.ToString();       // it plays as a Training match
            oppAi = gameType == "Offline" || gameType == "VersusIa" || gameType == "DebugVsAi" || gameType == "IaVsIa" || gameType.EndsWith("HiddenAi", StringComparison.Ordinal)
                    || gameType.StartsWith("Unlock", StringComparison.Ordinal) || gameType.StartsWith("Tutorial", StringComparison.Ordinal);

            var deck = watched || me == null ? null : offlineDeck ?? Overlay.MatchDeck(gs.GameType, me.GodId);
            string deckName = null, deckJson = null, deckId = null;
            if (deck != null)
            {
                deckName = deck.Name;
                deckId = deck.Id;
                deckJson = DeckJson(deck);
            }
            string Nick(GameStartedEvent.Types.Player p) { try { var n = p?.Profile?.NickName; return n == null ? null : n.Nickname + "#" + n.Tag; } catch { return null; } }
            int? Level(GameStartedEvent.Types.Player p) { try { return p?.Profile?.Level; } catch { return null; } }
            int? Wins(GameStartedEvent.Types.Player p) { try { return p?.Profile?.VictoryCount; } catch { return null; } }
            int? Losses(GameStartedEvent.Types.Player p) { try { return p?.Profile?.DefeatCount; } catch { return null; } }

            var started = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            var args = new object[]
            {
                started, gameType, gs.MyIndex,
                me == null ? null : ((God)me.GodId).ToString(), opp == null ? null : ((God)opp.GodId).ToString(),
                Nick(opp), oppAi ? 1 : 0, Level(me), Level(opp), deckName, deckJson, deckId,
                gs.BackgroundName, watched ? 1 : 0, rejoined ? 1 : 0, rejoined ? 0 : 1,
                Application.version, typeof(Recorder).Assembly.GetName().Version.ToString(3),
                Wins(me), Losses(me), Wins(opp), Losses(opp)
            };
            // The id is chosen here so later rows can refer to it before the insert has run.
            matchId = NextId();
            var id = matchId;
            HistoryDb.Post(db => db.Run(@"INSERT INTO matches(id, started_at, game_type, my_index, my_god, opponent_god, opponent_name,
                opponent_is_ai, my_level, opponent_level, deck_name, deck_cards, deck_id, board, watched, rejoined, replayable, client_version, krosplus_version,
                my_wins, my_losses, opponent_wins, opponent_losses)
                VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)", new object[] { id }.Concat(args).ToArray()));
            if (gameType == "Draft" && deck != null && lastDraft != null) Draft(lastDraft, id);
            Debug.Log("[KrosPlus] recording match " + id + (rejoined ? " (rejoined)" : ""));
        }

        static long lastId;
        static long NextId()
        {
            long id = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            if (id <= lastId) id = lastId + 1;
            return lastId = id;
        }

        static string DeckJson(DeckCards deck)
        {
            var counts = new Dictionary<uint, int>();
            foreach (var id in deck.Cards)
            {
                counts.TryGetValue(id, out var n);
                counts[id] = n + 1;
            }
            var sb = new StringBuilder("[");
            foreach (var kv in counts.OrderBy(k => k.Key))
            {
                if (sb.Length > 1) sb.Append(',');
                sb.Append("{\"id\":").Append(kv.Key).Append(",\"name\":").Append(Json.Str(Tracker.Name(Tracker.Card(kv.Key))))
                  .Append(",\"count\":").Append(kv.Value).Append('}');
            }
            return sb.Append(']').ToString();
        }

        static void First(int playerIndex)
        {
            var id = matchId; var who = playerIndex == myIndex ? "me" : "opponent";
            HistoryDb.Post(db => db.Run("UPDATE matches SET first_player = ? WHERE id = ? AND first_player IS NULL", who, id));
        }

        static void Save(IMessage m, string dir = "server", long at = -1)
        {
            var id = matchId; int seq = msgSeq++; long t = at >= 0 ? at : clock.ElapsedMilliseconds; int tn = turn;
            var type = m.GetType().FullName; var data = m.ToByteArray(); var json = MessageJson.Format(m);
            HistoryDb.Post(db => db.Run("INSERT OR REPLACE INTO messages(match_id, seq, t_ms, turn, type, dir, data, json) VALUES (?,?,?,?,?,?,?,?)", id, seq, t, tn, type, dir, data, json));
        }

        static void Finished(GameFinishedEvent gf)
        {
            string result;
            switch (gf.Result)
            {
                case GameFinishedEvent.Types.Result.WinLose: result = gf.WinnerPlayer == myIndex ? "win" : "lose"; break;
                case GameFinishedEvent.Types.Result.Draw: result = "draw"; break;
                default: result = "cancelled"; break;
            }
            var id = matchId; var reason = gf.Reason.ToString(); int tn = turn;
            HistoryDb.Post(db => db.Run("UPDATE matches SET result = ?, end_reason = ?, turns = ? WHERE id = ?", result, reason, tn, id));
            Finish();
            closeAt = Time.unscaledTime + 10f;
            LastFinished = id;
        }

        static void Rank(PlayerSeasonalRankUpdateEvent ru)
        {
            var id = matchId;
            object L(PlayerRankInfo r) => r?.Level;
            object X(PlayerRankInfo r) => r?.Xp;
            object R(PlayerRankInfo r) => r?.Rank;
            var a = new[] { L(ru.PreviousRank), L(ru.NewRank), X(ru.PreviousRank), X(ru.NewRank), R(ru.PreviousRank), R(ru.NewRank) };
            HistoryDb.Post(db => db.Run(@"UPDATE matches SET rank_level_before = ?, rank_level_after = ?, rank_xp_before = ?, rank_xp_after = ?,
                ladder_before = ?, ladder_after = ? WHERE id = ?", a[0], a[1], a[2], a[3], a[4], a[5], id));
        }

        static void Finish()
        {
            var id = matchId; double secs = clock.Elapsed.TotalSeconds; int tn = turn;
            var ended = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            HistoryDb.Post(db => db.Run("UPDATE matches SET ended_at = ?, duration_s = ?, turns = MAX(COALESCE(turns, 0), ?) WHERE id = ?", ended, secs, tn, id));
        }

        // Ends the match being recorded (finished, or left for another one).
        public static void Close()
        {
            if (matchId == 0) return;
            if (closeAt == 0) Finish();
            Debug.Log("[KrosPlus] match " + matchId + " saved");
            matchId = 0; closeAt = 0; eventsFight = null;
            seen.Clear();
        }

        // ---- decoded game events, from the overlay's executor hook ----------------------------

        public static void OnGameEvent(GameEvent evt, GameEvent parent)
        {
            if (matchId == 0 || Replayer.Active || evt == null) return;
            var fight = OmgMain.FightInfo;
            if (fight == null) return;
            if (eventsFight == null) eventsFight = fight;
            else if (!ReferenceEquals(eventsFight, fight)) return;

            string actor = null, from = null, to = null;
            uint card = 0;
            int instance = 0, fighter = -1;
            var sb = new StringBuilder("{");
            foreach (var p in Props(evt.GetType()))
            {
                object v;
                try { v = p.GetValue(evt, null); } catch { continue; }
                if (sb.Length > 1) sb.Append(',');
                sb.Append(Json.Str(p.Name)).Append(':').Append(Json.Value(v));
                if (v is int iv && (p.Name == "Card" || p.Name == "CardInstanceId")) instance = iv;
                if (v is int fv && (p.Name == "ConcernedFighter" || p.Name == "OwnerFighter") && fighter < 0) fighter = fv;
                if (v != null && (p.Name == "TradingCard" || p.Name == "TradingCardId" || p.Name == "RelatedTradingCard"))
                {
                    uint cid = Convert.ToUInt32(v, CultureInfo.InvariantCulture);
                    if (cid != 0)
                    {
                        if (p.Name != "RelatedTradingCard" && card == 0) card = cid;
                        sb.Append(',').Append(Json.Str(p.Name + "Name")).Append(':').Append(Json.Str(Tracker.Name(Tracker.Card(cid))));
                    }
                }
            }
            // Events like CardPlayed only name the card instance: the card is the one last seen with it.
            if (instance != 0)
            {
                if (card != 0) instances[instance] = card;
                else if (instances.TryGetValue(instance, out var known))
                {
                    card = known;
                    sb.Append(",\"CardName\":").Append(Json.Str(Tracker.Name(Tracker.Card(known))));
                }
            }
            sb.Append('}');

            if (fighter >= 0)
                try { actor = fight.GetSide(fighter).IsMine() ? "me" : "opponent"; } catch { }
            if (evt is CardMovedEvent mv)
            {
                try
                {
                    from = CardMovedExecutor.RelativeToMe((CardLocation)mv.CardLocationFrom, mv.ConcernedFighter).ToString();
                    to = CardMovedExecutor.RelativeToMe((CardLocation)mv.CardLocationTo, mv.ConcernedFighter).ToString();
                }
                catch { }
            }
            string side = turnPlayer < 0 ? null : turnPlayer == myIndex ? "me" : "opponent";
            string type = evt.GetType().Name;
            if (type.EndsWith("Event", StringComparison.Ordinal) && type.Length > 5) type = type.Substring(0, type.Length - 5);
            string parentType = parent?.GetType().Name;
            object cardId = card == 0 ? null : (object)card, copy = instance == 0 ? null : (object)instance;
            string cardName = card == 0 ? null : Tracker.Name(Tracker.Card(card));
            var id = matchId; int seq = evtSeq++; long t = clock.ElapsedMilliseconds; int tn = turn; var data = sb.ToString();
            HistoryDb.Post(db => db.Run(@"INSERT OR REPLACE INTO events(match_id, seq, t_ms, turn, side, type, actor, card_id, card_name, instance, from_loc, to_loc, parent_type, data)
                VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?)", id, seq, t, tn, side, type, actor, cardId, cardName, copy, from, to, parentType, data));
        }

        static readonly Dictionary<Type, PropertyInfo[]> props = new Dictionary<Type, PropertyInfo[]>();
        static PropertyInfo[] Props(Type t)
        {
            if (props.TryGetValue(t, out var p)) return p;
            p = t.GetProperties(BindingFlags.Instance | BindingFlags.Public)
                 .Where(x => x.CanRead && x.GetIndexParameters().Length == 0 && Json.Simple(x.PropertyType))
                 .OrderBy(x => x.MetadataToken).ToArray();
            return props[t] = p;
        }

    }

    static class Json
    {
        public static bool Simple(Type t)
        {
            t = Nullable.GetUnderlyingType(t) ?? t;
            return t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal);
        }

        public static string Value(object v)
        {
            switch (v)
            {
                case null: return "null";
                case bool b: return b ? "true" : "false";
                case string s: return Str(s);
                case Enum e: return Str(e.ToString());
                case float f: return f.ToString("R", CultureInfo.InvariantCulture);
                case double d: return d.ToString("R", CultureInfo.InvariantCulture);
                case IFormattable n: return n.ToString(null, CultureInfo.InvariantCulture);
                default: return Str(v.ToString());
            }
        }

        public static string Str(string s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder(s.Length + 2).Append('"');
            foreach (var ch in s)
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4"));
                        else sb.Append(ch);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }
    }
}
