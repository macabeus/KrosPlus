// How a replay goes to another moment of the match.
//
// ScriptManager.Reconnection is the game's own switch for catching up with a match after a lost connection: its scripts
// then leave out what only shows (attacks, hits, waits) and keep what lasts (minions, marks, trophies). Two kinds of
// script were never meant to run that way, because after a lost connection the server sends minions where they are:
// a move, which PutInPlace does here, and a blocked row, whose message is played as usual.
//
// On arrival the board and the hands are compared with the game's own books (BoardSynchronizedState, Fighter), which
// do not depend on scripts. If they differ, the way is played once more with every animation, only fast.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Ankama.OMG.Games.Common;
using Ankama.OMG.Games.Data.Events;
using Ankama.OMG.Games.Events;
using Ankama.OMG.Games.GamesInitPublicProtocol;
using Ankama.OMG.Games.GamesPlayingPublicProtocol;
using Assets.Code.Core;
using Assets.Code.Game.Events;
using Assets.Code.Game.Main;
using Google.Protobuf;
using UnityEngine;
using UnityEngine.Rendering;
using com.ankama.omg.data;

namespace KrosPlus
{
    public static partial class Replayer
    {
        static int stopAt;               // the replay stops in front of the first message with this number or a higher one, 0: it does not
        static bool fast;                // it is a jump
        static bool byHand;              // this match is played with all its animations on the way: the short way went wrong
        static Action leaveMatch;
        static float jumpSince, movedSince, arrived = -1f;
        static int movedAt, jumpFrom;
        static long again;               // the match to open again from the menu, if it cannot start again at once
        static int againAt;
        static float againSince;
        static int oldVSync, oldFrameRate, firstFrame;
        static float oldLongest;
        static float loadedIn;           // how long the match took to start again

        const float Settle = 0.2f;       // cards and lights on their way get this long before time stops
        const int StepsPerPicture = 10;  // the game takes its steps between pictures, and drawing one takes longer than a step
        const float LongestStep = 4f;    // seconds of the game's time that one frame may take
        const float Stuck = 25f;         // no message in this long: something went wrong

        /// On its way to a moment of the match.
        public static bool Jumping => fast && stopAt > 0;
        /// On its way, and not there yet: nothing on the board is worth drawing.
        public static bool OnTheWay => Jumping && arrived < 0f;
        /// On its way without the animations.
        internal static bool ShortWay => Jumping && !byHand;
        /// The replay is closed and will open again: something should cover the menu.
        public static bool Reopening => again != 0;
        static bool FightRuns => conn != null && conn.Turn > 0;

        // ---- the turns -----------------------------------------------------------------------

        // Where each player's turn starts: the first message after the one that starts it, so its card is drawn. Both
        // players' turns have the same number. Turn 0 is the mulligan: the message with the choice, else the one with its result.
        static readonly List<(int Turn, int Seq, int Fighter)> turns = new List<(int, int, int)>();
        static readonly List<(int Seq, long T, float Seconds)> clocks = new List<(int, long, float)>();

        static void FindTurns(List<SavedMessage> messages)
        {
            turns.Clear(); clocks.Clear();
            int dealt = messages.FindIndex(m => m.Message is MulliganStartEvent), choice = messages.FindIndex(m => m.Message is MulliganChoiceCmd);
            if (choice < 0) choice = messages.FindIndex(m => m.Message is MulliganDoneEvent);
            if (dealt >= 0 && choice > dealt) turns.Add((0, messages[choice].Seq, -1));
            for (int i = 0; i + 1 < messages.Count; i++)
            {
                var start = (messages[i].Message as GameEventsEvent)?.Events.FirstOrDefault(e => e.EventType == GameEventData.Types.EventType.TurnStarted);
                if (start == null) continue;
                if (!(start.ToGameEvent() is TurnStartedEvent t)) continue;
                turns.Add((messages[i].Turn, messages[i + 1].Seq, t.ConcernedFighter));
                clocks.Add((messages[i].Seq, messages[i].T, t.TurnDurationMs / 1000f));
            }
        }

        /// The start of a turn before (-1) or after (1) where the replay is, or is going. In the middle of a turn, before is
        /// the start of that turn. Seq 0: there is none.
        public static (int Turn, int Seq, int Fighter) TurnStart(int way)
        {
            if (conn == null) return default;
            int at = Jumping ? stopAt : conn.NextSeq;
            return way > 0 ? turns.FirstOrDefault(t => t.Seq > at) : turns.LastOrDefault(t => t.Seq < at);
        }

        // ---- the way -------------------------------------------------------------------------

        /// Takes the replay to just before a message and pauses there. leave closes the match, if it must open again.
        public static void JumpTo(int seq, Action leave)
        {
            if (!Active && again != 0) againAt = seq;       // on the way through the menu
            if (!Active || seq <= 0) return;
            leaveMatch = leave;
            bool jumping = Jumping, back = conn.Seq >= seq;
            if (!jumping)
            {
                (oldVSync, oldFrameRate) = (QualitySettings.vSyncCount, Application.targetFrameRate);
                (QualitySettings.vSyncCount, Application.targetFrameRate) = (0, -1);
                oldLongest = Time.maximumDeltaTime;
                MemoryManager.Pause();   // it cleans up after every turn otherwise, and loads the same pictures again
            }
            (jumpSince, jumpFrom, movedAt, movedSince, arrived) = (Time.unscaledTime, conn.Seq, -1, Time.unscaledTime, -1f);
            (stopAt, fast, Paused) = (seq, true, false);
            (firstFrame, loadedIn) = (Time.frameCount, 0f);
            Time.timeScale = JumpSpeed();
            OnDemandRendering.renderFrameInterval = StepsPerPicture;
            if (back) StartOver();
        }

        /// Plays on, at the speed that is set, and pauses when a message and all it does was shown.
        public static void PlayTo(int seq)
        {
            if (!Active || Jumping) return;
            (stopAt, Paused) = (seq + 1, false);
        }

        static void StartOver()
        {
            loadedIn = -1f;
            try
            {
                var messages = Load(MatchId);
                if (!byHand) ReplayRestart.Begin();
                Open(messages);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[KrosPlus] replay: could not start over: " + e);
                ByTheMenu();
            }
        }

        // The long way: close the match and open it from the menu.
        static void ByTheMenu()
        {
            (again, againAt, againSince) = (MatchId, stopAt, Time.unscaledTime);
            EndJump();
            leaveMatch();
        }

        static void OpenAgain()
        {
            if (again == 0) return;
            if (Time.unscaledTime - againSince > 30f) { again = 0; return; }
            if (!(MainStateMachine.Instance.CurrentState is MainMenuState) || Time.unscaledTime - againSince < 1f) return;
            long id = again;
            again = 0;
            if (Start(id)) JumpTo(againAt, leaveMatch);
        }

        // The pause button on the way: stop at the next message.
        static void StopOnTheWay() { if (FightRuns) stopAt = 1; }

        // Loading has animations that wait for each other: a little slower.
        static float JumpSpeed() => FightRuns && !byHand ? 100f : 30f;

        static void WatchJump()
        {
            float now = Time.unscaledTime;
            if (loadedIn < 0f && FightRuns) loadedIn = now - jumpSince;
            if (conn.Seq != movedAt) (movedAt, movedSince) = (conn.Seq, now);
            // The game gives an effect 8 seconds of its fast time. Loading a picture for it takes real time. One slow frame
            // must not use them up either: at 100 times the speed a tenth of a second would, and the minion stay away.
            Time.maximumDeltaTime = LongestStep / JumpSpeed();
            if (now - movedSince < 10f) GameEventLogicExecutor.Current?.ResetExecutionTimeout();
            if (now - movedSince < Stuck) return;
            Debug.LogWarning("[KrosPlus] replay: stuck after message " + conn.Seq + " on the way to " + stopAt + (byHand ? "" : ", trying with all animations"));
            movedSince = now;
            if (byHand) { EndJump(); Paused = true; Time.timeScale = 0f; return; }
            byHand = true;
            ByTheMenu();
        }

        static void EndJump()
        {
            if (fast) (QualitySettings.vSyncCount, Application.targetFrameRate, Time.maximumDeltaTime) = (oldVSync, oldFrameRate, oldLongest);
            if (fast) { OnDemandRendering.renderFrameInterval = 1; MemoryManager.Resume(); ReplayRestart.End(); }
            (stopAt, fast, arrived) = (0, false, -1f);
            ScriptManager.Reconnection = false;
        }

        internal static void BeforeMessage(IMessage m)
        {
            bool rows = m is GameEventsEvent g && g.Events.Any(e => e.EventType == GameEventData.Types.EventType.BlockedRow || e.EventType == GameEventData.Types.EventType.UnblockedRow);
            ScriptManager.Reconnection = Jumping && !byHand && !rows;
        }

        // The next message is the one to stop in front of, and the game has shown all before it.
        internal static bool StopHere(int seq)
        {
            if (stopAt == 0 || seq < stopAt) return false;
            // At the mulligan: once all cards lie there. The hands are empty then, and the board too.
            bool mulligan = conn.Turn == 0;
            if (mulligan && seq == turns.FirstOrDefault().Seq && ReplayConnection.MulliganCards().Count == 0) return true;
            if (fast)
            {
                if (arrived < 0f) { arrived = Time.unscaledTime; OnDemandRendering.renderFrameInterval = 1; }
                if (Time.unscaledTime - arrived < Settle) return true;
                List<string> wrong;
                try { wrong = Check(mulligan); }
                catch (Exception e) { Debug.LogWarning("[KrosPlus] replay: board check: " + e); wrong = new List<string>(); }
                if (wrong.Count > 0 && !byHand)
                {
                    Debug.LogWarning("[KrosPlus] replay: the board is not right at message " + seq + " (" + string.Join("; ", wrong) + "), once more with all animations");
                    byHand = true;
                    (arrived, movedSince) = (-1f, Time.unscaledTime);
                    OnDemandRendering.renderFrameInterval = StepsPerPicture;
                    StartOver();
                    return true;
                }
                Debug.Log("[KrosPlus] replay: from message " + jumpFrom + " to " + seq + " in " + Seconds(Time.unscaledTime - jumpSince) + " s, " + (Time.frameCount - firstFrame) + " steps"
                          + (loadedIn > 0f ? ", " + Seconds(loadedIn) + " s of it to start again" : "")
                          + (byHand ? ", with all animations" : "") + (wrong.Count > 0 ? "; not right: " + string.Join("; ", wrong) : ""));
                SetClock();
            }
            EndJump();
            Paused = true;
            Time.timeScale = 0f;
            return true;
        }

        static string Seconds(float s) => s.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

        // The turn's clock ran at the speed of the jump.
        static void SetClock()
        {
            var turn = clocks.LastOrDefault(c => c.Seq <= conn.Seq);
            if (turn.Seconds <= 0f || OmgMain.FrontGameUI == null || OmgMain.FightInfo == null || OmgMain.FightInfo.TurnState == FightInfo.FightTurnState.None) return;
            OmgMain.FrontGameUI.ChangeTimer(Mathf.Clamp(turn.Seconds - (conn.T - turn.T) / 1000f, 6f, turn.Seconds), turn.Seconds);
        }

        // ---- the board -----------------------------------------------------------------------

        static IEnumerator Nothing() { yield break; }

        // Hooked to the end of a move: the move script did nothing on the short way.
        static IEnumerator PutInPlace(FightObjectMovedEvent e)
        {
            if (ScriptManager.Reconnection && OmgMain.Playground != null && OmgMain.Playground.Board.GetFightObject(e.ConcernedFightObject) is BoardObject o) Put(o, e.To);
            return Nothing();
        }

        // As the game's own teleport does.
        static void Put(BoardObject o, Coords to)
        {
            var board = OmgMain.Playground.Board;
            var summon = o as SummonController;
            var trap = o as AoeController;
            if (trap != null && !trap.Is(AoeType.Trap)) trap = null;
            int front = BoardHelper.GetInFrontOfDofusColumn(o.IsMine);
            if (summon != null && o.Parent != null && o.Coords.x == front) board.HideDofusAttacker(o.Parent);
            if (trap != null && o.Parent != null) board.HideTrap(o.Parent);
            o.LocalIsoPosition = to.ToVector();
            board.UpdateContainerCell(o);
            if (summon != null && to.x == front) board.ShowDofusAttacker(o.Parent);
            if (trap != null) board.ShowTrap(o.Parent);
        }

        static readonly BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        static readonly FieldInfo bookObjects = typeof(BoardSynchronizedState).GetField("m_fightObjects", Hidden), boardObjects = typeof(Board).GetField("m_fightObjects", Hidden);

        // The game makes a piece loose in the scene and puts it on the board once its picture is loaded. If its script was
        // stopped before that, it stays when the board goes: numbers without a body. Not while the game still acts.
        internal static void DropLoose()
        {
            foreach (var o in UnityEngine.Object.FindObjectsOfType<BoardObject>())
            {
                if (o.Parent != null) continue;
                Debug.Log("[KrosPlus] replay: piece " + o.Id + " was never put on the board, removed");
                UnityEngine.Object.Destroy(o.gameObject);
            }
        }

        static readonly FieldInfo bodyAlpha = typeof(SummonController).GetField("m_movieClipAlpha", Hidden);
        static readonly MethodInfo setBodyAlpha = typeof(SummonController).GetMethod("OnFadeInUpdate", Hidden);

        // A body is invisible until the end of the script that brings the minion.
        static void ShowBody(SummonController s)
        {
            if (!s.IsInitialized || (float)bodyAlpha.GetValue(s) >= 1f) return;
            Debug.Log("[KrosPlus] replay: the body of minion " + s.Id + " was not shown yet");
            setBodyAlpha.Invoke(s, new object[] { 1f });
            s.StartIdle();
        }

        // What the screen shows against the game's books. What can be put right is; the rest is told.
        static List<string> Check(bool mulligan)
        {
            var wrong = new List<string>();
            var board = OmgMain.Playground != null ? OmgMain.Playground.Board : null;
            int below = board == null ? 0 : ReplayTiles.Below(board);
            if (below > 0) wrong.Add(below + " tiles are below the board");
            if (mulligan) return wrong;
            var fight = OmgMain.FightInfo;
            if (board == null || fight == null || OmgMain.FrontGameUI == null || OmgMain.BoardSynchronizedState == null) return wrong;
            var books = (Dictionary<int, FightObjectSynchronizedState>)bookObjects.GetValue(OmgMain.BoardSynchronizedState);
            var shown = (Dictionary<int, FightObject>)boardObjects.GetValue(board);
            foreach (var b in books.Values.Where(b => !b.isRemoved).ToList())
            {
                if (!shown.TryGetValue(b.id, out var o) || o == null) { wrong.Add("card " + b.tradingCardId + " is missing"); continue; }
                if (b is DofusSynchronizedState || !(o is BoardObject piece) || o.Coords == b.coords) continue;
                Debug.LogWarning("[KrosPlus] replay: card " + b.tradingCardId + " stood at " + o.Coords.x + "," + o.Coords.y + " instead of " + b.coords.x + "," + b.coords.y);
                Put(piece, b.coords);
            }
            foreach (var o in shown.Values)
                if (!(o is DofusView) && (!books.TryGetValue(o.Id, out var b) || b.isRemoved)) wrong.Add("object " + o.Id + " should be gone");
            foreach (var s in board.GetComponentsInChildren<SummonController>())
            {
                if (s.Parent == null || shown.ContainsKey(s.Id)) continue;
                Debug.LogWarning("[KrosPlus] replay: minion " + s.Id + " was still drawn");
                UnityEngine.Object.Destroy(s.gameObject);
            }
            DropLoose();
            foreach (var s in shown.Values.OfType<SummonController>()) ShowBody(s);
            foreach (var side in new[] { FightSide.Allied, FightSide.Opponent })
            {
                var hand = OmgMain.GetHandView(side);
                int cards = fight.GetFighter(side).handCardCount;
                if (hand != null && hand.CardCount != cards) wrong.Add(side + " hand shows " + hand.CardCount + " of " + cards + " cards");
            }
            return wrong;
        }
    }
}
