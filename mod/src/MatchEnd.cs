// The end of a match, on the game's own result screen (VictoryDefeatUI): a small window with the
// numbers of the match, and a button to watch it again. The same after every kind of match.
//
// The numbers are counted by sim/Review/MatchStats from the match as it was just saved. The screen
// goes on as usual: REPLAY presses its CONTINUE, so rewards and quests still show, and the
// replay opens once the game is back in its menus.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Assets.Code.Game.Main;
using KrosPlus.Sim.Review;
using UnityEngine;
using UnityEngine.UI;

namespace KrosPlus
{
    public partial class ReplayUI
    {
        sealed class Ended
        {
            public MatchStats Stats;
            public int Me;
            public string Mode;
            public double Seconds;
            public bool Replayable, Rejoined;
        }

        long endFor;                                     // the match whose result is on the screen
        volatile Ended ended;                            // its numbers, once they are read
        VictoryDefeatUI endScreen;
        GameObject endPanel;
        CanvasGroup endFade, endScreenFade;
        float endLook;
        long watchNext;                                  // the match to replay once the game is in its menus
        float menuSince = -1f, watchSince;

        static readonly System.Reflection.FieldInfo menuOpen = typeof(GameMenuUI).GetField("m_open", Field);

        void UpdateMatchEnd()
        {
            WatchNext();
            if (endScreen == null)
            {
                if (endPanel != null) { Destroy(endPanel); endPanel = null; }
                if (Recorder.LastFinished == 0 || Recorder.LastFinished == endFor || !Settings.MatchHistory || Replayer.Active) return;
                if (Time.unscaledTime < endLook) return;
                endLook = Time.unscaledTime + 0.2f;
                endScreen = FindObjectOfType<VictoryDefeatUI>();
                if (endScreen == null) return;
                endFor = Recorder.LastFinished;
                ended = null;
                endScreenFade = endScreen.GetComponent<CanvasGroup>();
                bool tutorial = false;
                try { tutorial = OmgMain.FightInfo.FightConfig.IsTuto; } catch { }
                if (!tutorial) ReadEnded(endFor);
                return;
            }
            EnsureLook();
            if (endPanel == null) { if (looked && ended != null) MakeEndPanel(ended); return; }
            // It comes and goes with the screen, and makes room for the game's menu under the gear.
            bool hidden = endScreen.CurrentState == AnimatedMenu.State.CLOSING || gameMenu != null && menuOpen?.GetValue(gameMenu) is bool open && open;
            float goal = hidden ? 0f : endScreenFade != null ? endScreenFade.alpha : 1f;
            endFade.alpha = Mathf.MoveTowards(endFade.alpha, goal, Time.unscaledDeltaTime * 4f);
            endFade.blocksRaycasts = !hidden;
        }

        // The writer thread may still be saving the last messages: read again until the result is there.
        void ReadEnded(long match)
        {
            new Thread(() =>
            {
                for (int i = 0; i < 40 && endFor == match; i++, Thread.Sleep(150))
                    try
                    {
                        using (var db = HistoryDb.Open(readOnly: true))
                        {
                            var row = db?.Query("SELECT my_index, game_type, duration_s, replayable, rejoined FROM matches WHERE id = ? AND result IS NOT NULL AND duration_s IS NOT NULL AND watched = 0", match).FirstOrDefault();
                            if (row == null) continue;
                            var stats = MatchStats.Of(db.Query("SELECT COALESCE(turn, 0), json FROM messages WHERE match_id = ? AND json IS NOT NULL ORDER BY seq", match).Select(m => (Convert.ToInt32(m[0]), (string)m[1])));
                            if (endFor != match) return;
                            ended = new Ended
                            {
                                Stats = stats, Me = Convert.ToInt32(row[0] ?? 0L), Mode = Mode(row[1] as string, false), Seconds = Convert.ToDouble(row[2]),
                                Replayable = Convert.ToInt64(row[3] ?? 0L) == 1, Rejoined = Convert.ToInt64(row[4] ?? 0L) == 1,
                            };
                            return;
                        }
                    }
                    catch (Exception e) { Debug.LogWarning("[KrosPlus] match stats: " + e.Message); return; }
            }, 4 * 1024 * 1024) { IsBackground = true, Name = "KrosPlus match stats" }.Start();
        }

        static readonly Color Allied = new Color(0.45f, 0.78f, 1f), Enemy = new Color(1f, 0.45f, 0.62f);

        void MakeEndPanel(Ended e)
        {
            EnsureCanvas();
            const float w = 372f, h = 428f, rowH = 38f;
            endPanel = Corner("Match stats", w, h, 1f, -22f, 0f);
            // At the top right, under the game's own buttons: the banner fills the lower half.
            var rt = endPanel.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-22f, -92f);
            endPanel.transform.SetAsFirstSibling();                  // under KrosPlus' other windows
            endFade = endPanel.AddComponent<CanvasGroup>();
            endFade.alpha = 0f;

            var t = endPanel.transform;
            float inner = w - 44f, y = h / 2f - 36f;
            Label(t, "MATCH STATS", 28, TextAnchor.MiddleCenter, titleColor, 0, y, inner, 36, title: true);
            var time = TimeSpan.FromSeconds(e.Seconds);
            Label(t, e.Mode + "  ·  " + e.Stats.Turns + (e.Stats.Turns == 1 ? " turn" : " turns") + "  ·  " + (int)time.TotalMinutes + ":" + time.Seconds.ToString("00"),
                  17, TextAnchor.MiddleCenter, Dim, 0, y -= 28f, inner, 24);
            y -= 30f;
            Label(t, "YOU", 18, TextAnchor.MiddleCenter, Allied, -inner / 2f + 34f, y, 68, 26, title: true);
            Label(t, "ENEMY", 18, TextAnchor.MiddleCenter, Enemy, inner / 2f - 34f, y, 68, 26, title: true);
            y -= 31f;

            var me = e.Stats.Sides[e.Me]; var foe = e.Stats.Sides[1 - e.Me];
            int i = 0;
            void Line(string what, int mine, int theirs, bool fewer = false)
            {
                int ahead = (mine > theirs ? 1 : mine < theirs ? -1 : 0) * (fewer ? -1 : 1);       // the better number is gold
                var row = Box(t, new Color(1f, 1f, 1f, i++ % 2 == 0 ? 0.07f : 0f), 0, y, inner, rowH);
                Label(row.transform, mine.ToString(), 24, TextAnchor.MiddleCenter, ahead > 0 ? Gold : Color.white, -inner / 2f + 34f, 0, 68, rowH, title: true);
                Label(row.transform, what, 18, TextAnchor.MiddleCenter, Ink, 0, 0, inner - 136f, rowH);
                Label(row.transform, theirs.ToString(), 24, TextAnchor.MiddleCenter, ahead < 0 ? Gold : Color.white, inner / 2f - 34f, 0, 68, rowH, title: true);
                y -= rowH;
            }
            Line("Damage to Dofus", me.DofusDamage, foe.DofusDamage);
            Line("Dofus destroyed", me.DofusDestroyed, foe.DofusDestroyed);
            Line("Minions lost", me.Lost, foe.Lost, fewer: true);
            Line("Cards played", me.Cards, foe.Cards);
            Line("AP spent", me.Ap, foe.Ap);

            string line = e.Rejoined ? "Counted from when you came back: such a match has no replay."
                        : me.Best != null ? "Best attacker: <color=#ffd959>" + me.Best + "</color>, " + me.BestDamage + " damage" : "";
            var last = Label(t, line, 17, TextAnchor.MiddleCenter, Ink, 0, y - 4f, inner, 42);
            last.resizeTextForBestFit = true; last.resizeTextMinSize = 12; last.resizeTextMaxSize = 17;
            if (!e.Replayable) return;
            Text button = null;
            button = Btn(t, "REPLAY", 0, -h / 2f + 40f, 190, 50, () =>
            {
                if (watchNext != 0 || endScreen == null) return;
                watchNext = endFor;
                menuSince = -1f;
                button.text = "OPENING…";
                (typeof(VictoryDefeatUI).GetField("m_continueButton", Field)?.GetValue(endScreen) as Button)?.onClick.Invoke();
            }, 24);
        }

        // After REPLAY: the rewards first, then the main menu, where replays start.
        void WatchNext()
        {
            if (watchNext == 0) return;
            var state = MainStateMachine.Instance != null ? MainStateMachine.Instance.CurrentState : null;
            if (Replayer.Active) { watchNext = 0; return; }
            if (state == null || state is FightState) { menuSince = -1f; watchSince = Time.unscaledTime; return; }
            // Something else came up (the connection was lost, say), or the player started another match.
            if (Time.unscaledTime - watchSince > 20f) { watchNext = 0; return; }
            if (menuSince < 0f) menuSince = Time.unscaledTime;
            if (Time.unscaledTime - menuSince < 1f) return;
            if (!(state is MainMenuState))
            {
                if (state is MatchMakingState || state is DraftState || state is DungeonState) MainStateMachine.Instance.Goto<MainMenuState>();
                menuSince = -1f;
                return;
            }
            long id = watchNext;
            watchNext = 0;
            if (!Replayer.Start(id)) OpenTable();            // it says why
        }

        // The menus that pass by on the way.
        bool GoingToWatch => watchNext != 0 && MainStateMachine.Instance != null && !(MainStateMachine.Instance.CurrentState is FightState) && !Replayer.Active;
    }
}
