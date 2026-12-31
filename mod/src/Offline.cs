#nullable disable
// A match against the simulator's bot (sim/), inside the game and with no server.
//
// Like a replay, the match runs on a connection that has no socket (ReplayConnection's base set-up):
// what the game writes goes to a LiveMatch, which plays it in a thread of its own, and the match's
// messages are handed to the game's frames. The real connection is set aside, never written to by
// the match, and put back at the end. The match history does not listen to a ReplayConnection: it is
// handed each message of the match as the game takes it, and saves it as game type "Offline".

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using Ankama.Framework.i18n;
using Ankama.OMG.Games.CommonMessages;
using Ankama.OMG.Games.GamesPlayingPublicProtocol;
using Ankama.OMG.Games.GamesPublicProtocol;
using Ankama.OMG.Network;
using Ankama.SpinConnection;
using Assets.Code.Chat;
using Assets.Code.Core;
using Assets.Code.Game.Events;
using Assets.Code.Game.Main;
using Assets.Code.Game.Main.FightStates;
using Google.Protobuf;
using KrosPlus.Sim.Live;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace KrosPlus
{
    public static class Offline
    {
        public static bool Active { get; private set; }
        public static string Error { get; private set; }
        /// The built-in deck the opponent plays, shown under its name. Null for another deck, and for a random opponent, which stays a surprise.
        public static Sim.Deck Opponent;
        /// The deck the player plays it with, for the match history.
        internal static DeckCards Deck { get; private set; }
        static OmgServerConnection real;
        static OfflineConnection conn;
        static ChatOccupation occupation;
        static float startedAt;

        public static ChatOccupation Occupation => occupation ?? ChatOccupation.Idle;

        // Starts the match that the player set up on the two pages of OfflineMenu.cs.
        public static bool Start(LiveOptions options, DeckCards deck)
        {
            Error = null;
            if (Active || Replayer.Active) return false;
            try
            {
                real = OmgMain.Connection;
                if (real == null || real.status != Status.Connected) { Error = "Not connected to the game server."; return false; }

                var go = new GameObject("KrosPlus offline connection");
                UnityEngine.Object.DontDestroyOnLoad(go);
                conn = go.AddComponent<OfflineConnection>();
                // The player's own name and level.
                var me = OmgMain.PlayerProfile;
                if (me?.NickNameWithTag != null) options.HumanName = me.NickNameWithTag.Nickname;
                if (me?.PlayerRank != null) options.HumanLevel = me.PlayerRank.Level;
                Deck = deck;
                conn.Launch(options);
                NameOpponent(options.BotName);

                occupation = MainStateMachine.Instance.CurrentState.ChatOccupation;
                Active = true;
                startedAt = Time.unscaledTime;
                OmgMain.Connection = conn;      // the fight's frames are created on this connection
                var state = MainStateMachine.Instance.Goto<OfflineFightState>();
                state.gameObject.name = nameof(FightState);   // the music follows the state name
                conn.Play();
                Debug.Log("[KrosPlus] offline match started");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("[KrosPlus] offline: " + e);
                Error = "The offline match could not start: " + e.Message;
                Finish();
                return false;
            }
        }

        internal static void OnFightTerminated()
        {
            Finish();
            MainStateMachine.Instance.Goto<MatchMakingState>();      // where the game goes after a match of its own
        }

        // Against the computer the game never shows the name in the match's messages: the versus screen, the box in the
        // match and the result all show one text of the game's language. It is ours until the match ends (null: put back).
        static LanguageData renamed;
        static string usualName;

        static void NameOpponent(string name)
        {
            const string key = nameof(i18nTextKey.FIGHT_IA_NICKNAME);
            if (renamed != null) renamed.SetEntryText(key, usualName);
            renamed = name == null ? null : GameSingleton.Instance.Language;
            if (renamed == null) return;
            usualName = renamed.GetText(key);
            renamed.SetEntryText(key, name);
        }

        // Puts the real connection back. Safe to call more than once.
        public static void Finish()
        {
            NameOpponent(null);
            if (real != null && conn != null && ReferenceEquals(OmgMain.Connection, conn)) OmgMain.Connection = real;
            if (conn != null)
            {
                conn.End();
                UnityEngine.Object.Destroy(conn.gameObject, 10f);   // frames still unregister from it while the fight unloads
                conn = null;
            }
            if (Active) Debug.Log("[KrosPlus] offline match ended");
            Active = false;
        }

        public static void Update()
        {
            if (!Active) return;
            bool lost = real == null || real.status != Status.Connected;
            bool elsewhere = Time.unscaledTime - startedAt > 3f && !(MainStateMachine.Instance.CurrentState is OfflineFightState);
            bool dead = conn != null && conn.Dead && !conn.Pending && !(conn.Finished);
            if (!lost && !elsewhere && !dead) return;
            Debug.Log("[KrosPlus] offline match stopped: " + (lost ? "the game connection closed" : dead ? "the simulator stopped" : "left the match"));
            Finish();
            if (dead && !elsewhere) MainStateMachine.Instance.Goto<MainMenuState>();
        }
    }

    // The game's own fight, with the chat status of the menu and the Play screen at the end.
    public class OfflineFightState : FightState
    {
        public override ChatOccupation ChatOccupation => Offline.Occupation;

        protected override FightStateMachine SetupFightStateMachine()
        {
            var machine = base.SetupFightStateMachine();
            machine.OnTerminated = Offline.OnFightTerminated;
            return machine;
        }
    }

    public class OfflineConnection : ReplayConnection
    {
        static readonly Type Base = typeof(SpinConnection<MessageAndServiceId, IMessage>);
        static readonly BindingFlags Field = BindingFlags.Instance | BindingFlags.NonPublic;
        static readonly MethodInfo deliver = typeof(ReplayConnection).GetMethod("Deliver", Field);
        static readonly MethodInfo busy = typeof(ReplayConnection).GetMethod("Busy", BindingFlags.Static | BindingFlags.NonPublic);
        const float Patience = 30f;

        static readonly HashSet<string> commands = new HashSet<string>
            { "MulliganChoiceCmd", "PlayerReadyCmd", "PlayCardCmd", "PlaySeedCmd", "UseAPReserveCmd", "EndOfTurnCmd", "ResignCmd" };

        readonly BlockingCollection<ClientCommand> asked = new BlockingCollection<ClientCommand>();
        readonly ConcurrentQueue<IMessage> answers = new ConcurrentQueue<IMessage>();
        readonly Queue<IMessage> queue = new Queue<IMessage>();
        Thread thread;
        volatile bool stopped;
        FightInfo before;
        bool playing;
        int delivered;
        float waitingSince = -1f;
        public bool Finished { get; private set; }
        public bool Dead => thread == null || !thread.IsAlive;
        public bool Pending => queue.Count > 0 || !answers.IsEmpty;

        void Awake() { }
        new void Start() { }

        public void Launch(LiveOptions options)
        {
            Init(new List<SavedMessage>());
            Base.GetField("m_codec", Field).SetValue(this, new CommandCodec(this));
            thread = new Thread(() => Serve(options)) { IsBackground = true, Name = "KrosPlus offline match", Priority = System.Threading.ThreadPriority.BelowNormal };
            thread.Start();
        }

        // The match, in its own thread: the bot's look-ahead must not hold the game's frames.
        void Serve(LiveOptions options)
        {
            LiveMatch match = null;
            try
            {
                Debug.Log("[KrosPlus] offline match: seed " + options.Seed + ", the player is number " + options.Human + ", deck " + string.Join(",", options.HumanDeck)
                          + " against " + string.Join(", ", options.BotDeck.GroupBy(n => n).Select(g => g.Count() + " " + g.Key)));
                Debug.Log("[KrosPlus] offline match: KrosPlus " + typeof(Offline).Assembly.GetName().Version.ToString(3) + " build " + typeof(Offline).Module.ModuleVersionId.ToString("N").Substring(0, 8)
                          + ", gods " + options.HumanGod + " against " + options.BotGod + ", the bot's deck " + (options.BotDeckName ?? "?"));
                match = new LiveMatch(options) { Note = n => Debug.Log("[KrosPlus] offline: " + n) };
                Answer(match);
                foreach (var command in asked.GetConsumingEnumerable())
                {
                    try
                    {
                        foreach (var _ in match.Run(command)) { if (stopped) break; Answer(match); }
                    }
                    catch (Exception e) when (!stopped) { Debug.LogError("[KrosPlus] offline: " + e); Answer(match); }
                    if (stopped) break;
                }
            }
            catch (Exception e) { Debug.LogError("[KrosPlus] offline: " + e); }
            if (match == null) return;
            Debug.Log("[KrosPlus] offline match, as the player saw it:\n" + match.Game.LogText(options.Human));
            Debug.Log("[KrosPlus] offline match, as the bot thought:\n" + match.Diary.Text());
        }

        void Answer(LiveMatch match)
        {
            foreach (var (type, body) in match.Take())
            {
                var m = JsonMessage.Parse(type, JObject.FromObject(body));
                if (m is CommandErrorEvent error) error.Error = new Uuid();   // the game only turns it into a text
                answers.Enqueue(m);
            }
            if (match.Game.Started) foreach (var p in match.Game.ClientProblems()) Debug.LogWarning("[KrosPlus] offline, the client's picture differs: " + p);
        }

        public new void Play() { before = OmgMain.FightInfo; playing = true; }

        public void End()
        {
            playing = false;
            stopped = true;
            asked.CompleteAdding();
        }

        void OnDestroy() { if (!stopped) End(); }

        internal void OnClientWrite(IMessage m)
        {
            if (m == null || !playing || !commands.Contains(m.GetType().Name)) return;       // chat, emotes, pings: dropped
            string json = MessageJson.Format(m);
            Recorder.OfflineSent(m);
            Debug.Log("[KrosPlus] offline > " + m.GetType().Name + " " + json);
            asked.Add(Command(m.GetType().Name, JObject.Parse(json)));
        }

        static ClientCommand Command(string type, JObject o) => new ClientCommand
        {
            Type = type, CardIds = o["cardIds"]?.Select(c => (int)c).ToList() ?? new List<int>(), CardId = (int?)o["cardId"] ?? 0,
            First = PlaceOf(o["location"]), Second = PlaceOf(o["secondaryLocation"])
        };

        static Place PlaceOf(JToken l) => l == null || l.Type != JTokenType.Object ? null : new Place
        {
            Kind = (string)l["locType"], X = (int?)l["cell"]?["x"] ?? (int?)l["columnIndex"] ?? 0, Y = (int?)l["cell"]?["y"] ?? 0, Row = (int?)l["rowIndex"] ?? 0
        };

        new void Update()
        {
            if (!playing) return;
            try { Step(); }
            catch (Exception e) { Debug.LogError("[KrosPlus] offline step: " + e); }
        }

        void Step()
        {
            while (answers.TryDequeue(out var answered)) queue.Enqueue(answered);
            if (queue.Count == 0) return;
            // The first message builds the fight; nothing else may arrive before the fight exists.
            if (delivered == 1 && ReferenceEquals(OmgMain.FightInfo, before)) return;
            var next = queue.Peek();
            bool answer = next is PlayCardSuccessEvent || next is CommandErrorEvent;
            if (!answer && (bool)busy.Invoke(null, null)) { waitingSince = -1f; return; }
            if ((bool)deliver.Invoke(this, new object[] { next })) { Taken(next); return; }
            if (waitingSince < 0f) waitingSince = Time.unscaledTime;
            else if (Time.unscaledTime - waitingSince > Patience)
            {
                Debug.LogWarning("[KrosPlus] offline: nobody took " + next.GetType().Name);
                Taken(next);
            }
        }

        void Taken(IMessage m)
        {
            Recorder.TakeOffline(m, Offline.Deck);
            queue.Dequeue();
            delivered++;
            waitingSince = -1f;
            if (m is GameFinishedEvent) Finished = true;
        }

        sealed class CommandCodec : IApplicationCodec<MessageAndServiceId, IMessage>
        {
            readonly OfflineConnection owner;
            public CommandCodec(OfflineConnection owner) { this.owner = owner; }

            public bool TrySerialize(MessageAndServiceId t, out byte[] result)
            {
                result = new byte[] { 0 };          // for the NullLayer under it, which drops it
                try { owner.OnClientWrite(t?.message); } catch (Exception e) { Debug.LogWarning("[KrosPlus] offline write: " + e.Message); }
                return true;
            }

            public bool TryDeserialize(byte[] data, out IMessage result) { result = null; return false; }
        }
    }
}
