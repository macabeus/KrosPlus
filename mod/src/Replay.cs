// Replays a saved match inside the game, through the game's own spectator mode.
//
// The game reads all match messages from OmgMain.Connection. For a replay that connection is
// swapped for a ReplayConnection: an OmgServerConnection that never opens a socket. It hands the
// saved server messages to the game's frames one by one, and whatever the game writes back is
// kept in memory and dropped. The real connection stays open in the background (chat, friends),
// and is put back as soon as the replay ends. No server, no hosts file, nothing sent.
//
// Going to another moment (JumpTo) plays what lies between in the way the game catches up with a match after a lost
// connection: its scripts then only do what lasts (ReplayJump.cs). The game cannot take back what it has shown, so to
// go back the match starts again from its first message, without passing the menu.
//
// The player's own mulligan choice, saved as the command the game sent, is shown by marking the
// chosen cards in the mulligan screen before the server's answer replaces them.

using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Ankama.OMG.Games.GamesInitPublicProtocol;
using Ankama.OMG.Games.GamesPublicProtocol;
using Ankama.OMG.Games.GamesSpectatorPublicProtocol;
using Ankama.OMG.Network;
using Ankama.SpinConnection;
using Ankama.SpinConnection.Network.Layers;
using Assets.Code.Chat;
using Assets.Code.Core;
using Assets.Code.Game.Events;
using Assets.Code.Game.Main;
using Assets.Code.Game.Main.FightStates;
using Google.Protobuf;
using UnityEngine;

namespace KrosPlus
{
    public sealed class SavedMessage
    {
        public long T;           // ms since the match started
        public int Turn, Seq;    // Seq: its number in the saved match
        public IMessage Message;
        public bool Sent;        // sent by the game (the mulligan choice): shown, never delivered
    }

    public static partial class Replayer
    {
        public static bool Active { get; private set; }
        public static long MatchId { get; private set; }
        public static float Speed { get; private set; } = 1f;
        public static bool Paused { get; private set; }
        public static int Turn => conn != null ? conn.Turn : 0;
        /// The number of the last message given to the game.
        public static int Seq => conn != null ? conn.Seq : 0;
        public static int LastTurn { get; private set; }
        public static string Error { get; private set; }
        public static DeckCards Deck { get; private set; }   // the replayed match's deck, for the overlay

        static OmgServerConnection real;
        static ReplayConnection conn;
        static ChatOccupation occupation;
        static float startedAt;

        public static readonly float[] Speeds = { 1f, 2f, 4f };

        // Loads a saved match and starts it. Only from the main menu.
        public static bool Start(long matchId)
        {
            Error = null;
            if (Active) return false;
            try
            {
                if (!(MainStateMachine.Instance.CurrentState is MainMenuState)) { Error = "Open a replay from the main menu."; return false; }
                real = OmgMain.Connection;
                if (real == null || real.status != Status.Connected) { Error = "Not connected to the game server."; return false; }

                var messages = Load(matchId);
                if (messages.Count == 0 || !(messages[0].Message is GameStartedEvent)) { Error = "This match cannot be replayed."; return false; }
                LastTurn = messages.Max(m => m.Turn);
                Deck = SavedDeck(matchId);
                FindTurns(messages);

                occupation = MainStateMachine.Instance.CurrentState.ChatOccupation;
                if (MatchId != matchId) byHand = false;
                MatchId = matchId;
                SetSpeed(1f);
                FightObjectMovedExecutor.Instance.OnAfterMove += PutInPlace;
                Open(messages);
                Debug.Log("[KrosPlus] replaying match " + matchId + " (" + messages.Count + " messages)");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("[KrosPlus] replay: " + e);
                Error = "The replay could not start.";
                Finish();
                return false;
            }
        }

        // The match from its first message on.
        static void Open(List<SavedMessage> messages)
        {
            try { ReplayHidden.Load(MatchId, messages); }
            catch (Exception e) { ReplayHidden.Clear(); Debug.LogWarning("[KrosPlus] replay hidden cards: " + e.Message); }
            var go = new GameObject("KrosPlus replay connection");
            UnityEngine.Object.DontDestroyOnLoad(go);
            Drop(conn);
            conn = go.AddComponent<ReplayConnection>();
            conn.Init(messages);
            Active = true;
            Paused = false;
            startedAt = Time.unscaledTime;
            OmgMain.Connection = conn;      // the fight's frames are created on this connection
            var state = MainStateMachine.Instance.Goto<ReplayFightState>();
            state.gameObject.name = nameof(FightState);   // the music follows the state name
            conn.Play();
        }

        static void Drop(ReplayConnection old)
        {
            if (old == null) return;
            old.Stop();
            UnityEngine.Object.Destroy(old.gameObject, 10f);   // frames still unregister from it while the fight unloads
        }

        public static List<SavedMessage> Load(long matchId)
        {
            var list = new List<SavedMessage>();
            using (var db = HistoryDb.Open(readOnly: true))
            {
                if (db == null) return list;
                foreach (var row in db.Query("SELECT t_ms, turn, type, data, dir, seq FROM messages WHERE match_id = ? ORDER BY seq", matchId))
                {
                    var type = (string)row[2];
                    bool sent = (string)row[4] == "client";
                    if (sent ? !type.EndsWith(".MulliganChoiceCmd", StringComparison.Ordinal) : !Replayable(type)) continue;
                    var parser = Parser(type);
                    if (parser == null) continue;
                    IMessage m;
                    try { m = parser.ParseFrom((byte[])row[3]); } catch { continue; }
                    if (m is GameFinishedEvent gf) gf.ResultHandlers.Clear();   // a spectator gets no rewards screen
                    list.Add(new SavedMessage { T = (long)row[0], Turn = row[1] == null ? 0 : (int)(long)row[1], Message = m, Sent = sent, Seq = (int)(long)row[5] });
                }
            }
            return list;
        }

        // The deck saved with the match: deck_cards is [{"id":…,"name":…,"count":…}], my_god a God name.
        static DeckCards SavedDeck(long matchId)
        {
            try
            {
                using (var db = HistoryDb.Open(readOnly: true))
                {
                    var row = db?.Query("SELECT my_god, deck_cards FROM matches WHERE id = ?", matchId).FirstOrDefault();
                    if (row == null || !(row[1] is string json)) return null;
                    var deck = new DeckCards();
                    if (row[0] is string god && Enum.TryParse(god, out com.ankama.omg.data.God g)) deck.God = (int)g;
                    foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(json, "\\{\"id\":(\\d+),.*?\"count\":(\\d+)\\}"))
                        for (int i = int.Parse(m.Groups[2].Value); i > 0; i--) deck.Cards.Add(uint.Parse(m.Groups[1].Value));
                    return deck.Cards.Count > 0 ? deck : null;
                }
            }
            catch (Exception e) { Debug.LogWarning("[KrosPlus] replay deck: " + e.Message); return null; }
        }

        // Only the match itself: rank, quests, rewards and chat are not part of a replay.
        static bool Replayable(string type) =>
            matchProtocols.Any(p => type.StartsWith(p, StringComparison.Ordinal))
            && !type.EndsWith(".FastChatEvent", StringComparison.Ordinal)
            && !type.EndsWith(".DungeonRewardsEvent", StringComparison.Ordinal)
            && !type.Contains("Tutorial");

        // Only what the fight of a spectator takes: the replay waits half a minute for any other message. An emote is one
        // (spectators have no emote UI), and so are news of the shop, a draft or the next match that came in meanwhile.
        static readonly string[] matchProtocols =
        {
            "Ankama.OMG.Games.GamesPublicProtocol.", "Ankama.OMG.Games.GamesInitPublicProtocol.", "Ankama.OMG.Games.GamesPlayingPublicProtocol.",
        };

        static readonly Dictionary<string, MessageParser> parsers = new Dictionary<string, MessageParser>();
        static MessageParser Parser(string typeName)
        {
            if (parsers.TryGetValue(typeName, out var p)) return p;
            Type t = typeof(GameStartedEvent).Assembly.GetType(typeName);
            if (t == null)
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                    if ((t = a.GetType(typeName)) != null) break;
            p = t?.GetProperty("Parser", BindingFlags.Public | BindingFlags.Static)?.GetValue(null, null) as MessageParser;
            return parsers[typeName] = p;
        }

        public static void SetSpeed(float s)
        {
            Speed = s;
            if (Active) Time.timeScale = Paused ? 0f : Speed;
        }

        public static void TogglePause()
        {
            if (!Active) return;
            if (Jumping) { StopOnTheWay(); return; }
            stopAt = 0;
            Paused = !Paused;
            Time.timeScale = Paused ? 0f : Speed;
        }

        public static ChatOccupation Occupation => occupation ?? ChatOccupation.Idle;

        // The client asked to leave (the game menu's Stop watching) or the replay is over.
        internal static void OnClientWrite(IMessage m)
        {
            if (m is StopWatchingCmd) Finish();
        }

        // The fight ended on its own: back to the main menu.
        internal static void OnFightTerminated()
        {
            Finish();
            MainStateMachine.Instance.Goto<MainMenuState>();
        }

        // Puts the real connection back. Safe to call more than once.
        public static void Finish()
        {
            if (real != null && !ReferenceEquals(OmgMain.Connection, real)) OmgMain.Connection = real;
            Time.timeScale = 1f;
            Paused = false;
            EndJump();
            FightObjectMovedExecutor.Instance.OnAfterMove -= PutInPlace;
            if (Active) DropLoose();
            ReplayHidden.Clear();
            Drop(conn);
            conn = null;
            if (Active) Debug.Log("[KrosPlus] replay ended");
            Active = false;
        }

        // Called every frame by the overlay: leaves the replay if the game went somewhere else.
        public static void Update()
        {
            if (!Active) { OpenAgain(); return; }
            bool lost = real == null || real.status != Status.Connected;
            bool elsewhere = Time.unscaledTime - startedAt > 3f && !(MainStateMachine.Instance.CurrentState is ReplayFightState);
            if (lost || elsewhere)
            {
                Debug.Log("[KrosPlus] replay stopped: " + (lost ? "the game connection closed" : "left the match"));
                Finish();
            }
            else if (!Paused)
            {
                float speed = Jumping ? JumpSpeed() : Speed;
                if (Math.Abs(Time.timeScale - speed) > 0.01f) Time.timeScale = speed;
                if (Jumping) WatchJump();
            }
        }
    }

    // FightState as a spectator. It keeps the chat status as it was in the menu, so friends see
    // nothing, and returns to the main menu at the end.
    // An OmgServerConnection with no network: Unity calls these Awake/Start/Update instead of the
    // base ones, so it never registers itself as the game connection, creates no global frames
    // and sends no heartbeats.
    public class ReplayConnection : OmgServerConnection
    {
        static readonly Type Base = typeof(SpinConnection<MessageAndServiceId, IMessage>);
        static readonly BindingFlags Field = BindingFlags.Instance | BindingFlags.NonPublic;
        static readonly FieldInfo processorsField = Base.GetField("m_messageProcessors", Field);
        static readonly FieldInfo sequencerCurrent = typeof(Sequencer).GetField("m_currentAction", Field);
        static readonly FieldInfo sequencerQueue = typeof(Sequencer).GetField("m_actions", Field);
        static readonly FieldInfo sequencerPriority = typeof(Sequencer).GetField("m_priorityActions", Field);

        const float MaxPause = 1.2f;      // a long think in the original match is shortened to this
        const float ChoiceShown = 1.5f;   // the marked mulligan cards stay this long before the swap
        const float Patience = 30f;       // how long a message may wait for a frame to take it

        List<SavedMessage> messages;
        int next;
        bool playing;
        SavedMessage waiting;
        float waitingSince, readyAt = -1f;
        FightInfo fightBefore;
        public int Turn { get; private set; }
        public int Seq { get; private set; }
        /// The number of the next message, past the last one: int.MaxValue.
        public int NextSeq => waiting != null ? waiting.Seq : messages != null && next < messages.Count ? messages[next].Seq : int.MaxValue;
        /// When the last message was in the match, in ms.
        public long T => next > 0 ? messages[next - 1].T : 0;
        public bool Done => messages != null && next >= messages.Count && waiting == null;

        void Awake() { }
        new void Start() { }

        public void Init(List<SavedMessage> saved)
        {
            messages = saved;
            Base.GetField("m_codec", Field).SetValue(this, new CaptureCodec());
            var transportType = Base.GetField("m_spinTransportLayer", Field).FieldType;
            var transport = Activator.CreateInstance(transportType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                                                     null, new object[] { new NullLayer() }, null);
            Base.GetField("m_spinTransportLayer", Field).SetValue(this, transport);
            Base.GetField("m_gatherPingStatistics", Field).SetValue(this, false);
            Base.GetField("m_messagesFifo", Field).SetValue(this, new ConcurrentQueue<IMessage>());
            // Writes are only accepted while "connected"; they reach CaptureCodec and stop there.
            Base.GetField("m_status", Field).SetValue(this, Status.Connected);
        }

        public void Play() { playing = true; fightBefore = OmgMain.FightInfo; }
        public void Stop() { playing = false; }

        new void Update()
        {
            if (!playing || messages == null) return;
            try { Step(); }
            catch (Exception e) { Debug.LogWarning("[KrosPlus] replay step: " + e.Message); }
        }

        void Step()
        {
            if (waiting != null)
            {
                if (Handle(waiting)) { waiting = null; readyAt = -1f; }
                else if (Time.unscaledTime - waitingSince > Patience)
                {
                    Debug.LogWarning("[KrosPlus] replay skipped " + waiting.Message.GetType().Name);
                    waiting = null;
                }
                return;
            }
            if (next >= messages.Count) return;
            // The first message builds the fight; nothing else may arrive before the fight exists,
            // or the fight's still-closed frame would swallow it.
            // After a jump back the fight before is still there, then there is none for a moment.
            if (next == 1 && (OmgMain.FightInfo == null || ReferenceEquals(OmgMain.FightInfo, fightBefore))) return;
            if (Busy()) { readyAt = -1f; return; }
            var m = messages[next];
            if (Replayer.StopHere(m.Seq)) return;
            if (readyAt < 0f)
            {
                float gap = next == 0 ? 0f : Mathf.Clamp((m.T - messages[next - 1].T) / 1000f, 0f, MaxPause);
                if (next > 0 && messages[next - 1].Sent) gap = Mathf.Max(gap, ChoiceShown);
                if (Replayer.Jumping) gap = 0f;
                readyAt = Time.time + gap;      // scaled time: the speed setting shortens it too
            }
            if (Time.time < readyAt) return;
            next++;
            Turn = Math.Max(Turn, m.Turn);
            Seq = m.Seq;
            Replayer.BeforeMessage(m.Message);
            if (!Handle(m)) { waiting = m; waitingSince = Time.unscaledTime; }
            readyAt = -1f;
        }

        bool Handle(SavedMessage m) => m.Sent ? ShowMulliganChoice(m.Message as MulliganChoiceCmd) : Deliver(m.Message);

        static readonly FieldInfo mulliganCards = typeof(MulliganUI).GetField("m_cards", Field);
        static readonly FieldInfo removeMark = typeof(MulliganUI).GetField("m_removeMarkPrefab", Field);

        // Marks the cards the player chose to replace, as their clicks did. False while the
        // mulligan screen is still dealing the cards.
        static bool ShowMulliganChoice(MulliganChoiceCmd choice)
        {
            if (choice == null || choice.CardIds.Count == 0) return true;
            var dealt = Dealt();
            if (dealt == null) return false;
            var ui = MulliganScreen;
            var prefab = removeMark?.GetValue(ui) as GameObject;
            var chosen = new HashSet<int>(choice.CardIds);
            foreach (var (card, view, controller) in dealt)
            {
                if (!chosen.Contains(view.CardInstanceId.Value) || controller.Selected) continue;
                if (prefab != null) card.GetType().GetMethod("SetMark")?.Invoke(card, new object[] { UnityEngine.Object.Instantiate(prefab) });
                controller.Selected = true;
            }
            ui.CancelCardSound?.Invoke();
            return true;
        }

        static MulliganUI MulliganScreen => UICreator.Instance != null ? UICreator.Instance.GetUI<MulliganUI>(ResourcesLoader.UIMenu.MulliganUI) : null;

        // The cards of the mulligan screen, as they were dealt. Null: it is not there, or still dealing, or the choice was made.
        static List<(object Card, CardView View, MulliganCardViewController Controller)> Dealt()
        {
            var ui = MulliganScreen;
            if (ui == null || !(mulliganCards?.GetValue(ui) is IList cards) || cards.Count == 0) return null;
            var all = new List<(object, CardView, MulliganCardViewController)>();
            foreach (var card in cards)
            {
                var controller = card.GetType().GetProperty("Controller")?.GetValue(card) as MulliganCardViewController;
                var view = card.GetType().GetProperty("CardView")?.GetValue(card) as CardView;
                if (controller == null || view == null) return null;
                all.Add((card, view, controller));
            }
            return all;
        }

        /// The cards that wait for the choice of the mulligan, in the order they were dealt; empty when none do.
        public static List<CardView> MulliganCards() => Dealt()?.Select(c => c.View).ToList() ?? new List<CardView>();

        // Hands one message to the game's frames, like the real connection does.
        bool Deliver(IMessage m)
        {
            var list = processorsField.GetValue(this) as IList;
            if (list == null) return false;
            var copy = new List<MessageProcessor>(list.Count);
            foreach (var p in list) copy.Add((MessageProcessor)p);
            bool taken = false;
            for (int i = copy.Count - 1; i >= 0; i--) taken |= copy[i](m);
            return taken;
        }

        // The game is still animating what it received.
        static bool Busy()
        {
            if (GameEventLogicExecutor.executing) return true;
            var seq = GameSingleton.Instance != null ? GameSingleton.Instance.Sequencer : null;
            if (seq == null) return false;
            return ((ICollection)sequencerQueue.GetValue(seq)).Count > 0 || ((ICollection)sequencerPriority.GetValue(seq)).Count > 0;
        }

        sealed class CaptureCodec : IApplicationCodec<MessageAndServiceId, IMessage>
        {
            public bool TrySerialize(MessageAndServiceId t, out byte[] result)
            {
                result = new byte[] { 0 };
                try { Replayer.OnClientWrite(t?.message); } catch (Exception e) { Debug.LogWarning("[KrosPlus] replay write: " + e.Message); }
                return true;
            }

            public bool TryDeserialize(byte[] data, out IMessage result) { result = null; return false; }
        }

        sealed class NullLayer : INetworkLayer<byte[]>
        {
            public Action<byte[]> OnData { set { } }
            public Action OnConnectionClosed { set { } }
            public Task ConnectAsync(string host, int port, bool useSsl) => Task.FromResult(0);
            public bool Write(byte[] input) => true;
            public void CloseAbruptly() { }
            public void Dispose() { }
        }
    }
}
