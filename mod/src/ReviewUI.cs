// The controls of a replay and the match review (ReviewRunner.cs makes it): a small player under the game's own
// buttons, at the top right, with play, speed, the opponent's cards, the turns before and after, and leave; under
// them the match as a line of the chance to win. A card at the bottom right comes only when there is something to say, or for every turn (the ? button).
//
// A click on a mark takes the replay there: the board as it was, a moment later the play, and then the card, with the
// choices and their chances, the reason and the luck, while the bot's choice is marked on the board. A click on the line,
// and the arrows, just go there. On the way the picture of the board before stays, and fades into the new one.
// On the board: numbers where the plays of the choice under the mouse go, and the mark of a play just shown.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Assets.Code.Game.Main;
using KrosPlus.Sim.Review;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace KrosPlus
{
    public partial class ReplayUI
    {
        bool every;                                      // the ? button: a card for every turn, not only for marks
        long reviewFor;
        int dismissed, goingTo;                          // the decision whose card was closed; the turn on the way to
        int since;                                       // the last jump went to this message: what was played before it is not told
        bool leaving, played;                            // the picture is being taken; the asked play was started
        int leavingTo;
        bool goingToEnemy;                               // it goes to a turn of the opponent
        float thereSince = -1f, goingSince;
        Option hover;                                    // the choice under the mouse
        GameObject player, momentPanel, cover, tip;
        RectTransform chart, momentBody;
        Text turnText, speedText, tipText;
        Image chartNow, playIcon, eyeIcon, backIcon, nextIcon;
        string chartShown, momentShown;                  // what the two panels show, to draw them only when it changes
        Moment asked;                                    // the mark that was clicked, until its play is over
        readonly List<GameObject> badges = new List<GameObject>();
        Option badgesOf;
        GameObject boardMark;
        Moment boardMarkOf;
        bool quiet, wasMuted;
        Text coverAt;
        CanvasGroup coverFade;
        Texture2D picture;

        const float MomentW = 500f, MomentH = 372f, PlayerW = 446f, PlayerH = 122f;
        static readonly Color Ink = new Color(0.95f, 0.96f, 1f), Dim = new Color(0.66f, 0.71f, 0.86f), Gold = new Color(1f, 0.85f, 0.35f);

        static Color MarkColor(string mark) =>
            mark == "??" ? new Color(0.88f, 0.2f, 0.22f) : mark == "?" ? new Color(0.9f, 0.52f, 0.1f) : mark == "!!" ? new Color(0.05f, 0.68f, 0.68f) : mark == "!" ? new Color(0.24f, 0.5f, 0.92f) : new Color(0.4f, 0.45f, 0.6f);
        static string MarkName(string mark) => mark == "??" ? "Blunder" : mark == "?" ? "Mistake" : mark == "!!" ? "Brilliant" : mark == "!" ? "Great" : mark == "=" ? "Too close to call" : "";
        static string Pct(double x) => Math.Round(100 * x).ToString(CultureInfo.InvariantCulture) + "%";
        static string Points(double x) { int p = (int)Math.Round(100 * x); return p > 0 ? "+" + p : p < 0 ? "−" + -p : "0"; }

        void UpdateReview(bool inReplay)
        {
            ReviewRunner.Update();
            bool going = leaving || Replayer.Reopening || Replayer.Active && Replayer.Jumping;
            ShowCover(going || GoingToWatch);
            if (inReplay && reviewFor != Replayer.MatchId)
            {
                // The review starts with the replay, or comes from the history when the match was reviewed before.
                reviewFor = Replayer.MatchId;
                asked = null; dismissed = 0; since = 0;
                ReviewRunner.Start(reviewFor);
                chartShown = momentShown = null;
            }
            if (!Replayer.Active && !Replayer.Reopening && !(MainStateMachine.Instance?.CurrentState is ReplayFightState)) { reviewFor = 0; asked = null; }
            bool show = inReplay && !going;
            if (show && player == null) MakePlayer();
            // The player stays while the board changes: another click can follow at once.
            bool room = (show || going && reviewFor != 0) && !GameWindowOpen();
            if (player != null && player.activeSelf != room) player.SetActive(room);
            if (!show)
            {
                ClearBoard(keepCard: going && every);
                if (room && player != null) { RefreshPlayer(); DrawChart(); }
                return;
            }
            if (asked != null && Replayer.Seq > asked.End) asked = null;
            ShowAsked();
            RefreshPlayer();
            DrawChart();
            DrawMoment();
            PointAtChart();
            var on = ToTell();
            MarkBoard(on != null && on.Mark != "" && on.Mark != "=" && StillThere(on) ? on : null);
            // While the replay waits: the choice under the mouse, else the bot's, next to what was played.
            var choice = hover ?? (on != null && on.Bad && Replayer.Paused && Replayer.Seq == on.End && on.Seq != dismissed ? on.BestOption : null);
            if (choice != badgesOf) { ClearBadges(); if (choice != null) ShowBadges(choice); }
            if (badgesOf != null) PlaceBadges();
        }

        // The card and all that lies on the board.
        void ClearBoard(bool keepCard = false)
        {
            if (!keepCard)
            {
                if (momentPanel != null) momentPanel.SetActive(false);
                momentShown = null;
            }
            hover = null;
            if (tip != null) tip.SetActive(false);
            ClearBadges(); MarkBoard(null);
        }

        // At a mark that was asked for: first the board as the player saw it, then the play.
        void ShowAsked()
        {
            if (asked == null || played) return;
            if (!Replayer.Paused) { played = true; return; }         // the player went on by hand
            if (cover != null) { thereSince = Time.unscaledTime; return; }
            if (Time.unscaledTime - thereSince < BeforePlay) return;
            played = true;
            Replayer.PlayTo(asked.End);
        }
        const float BeforePlay = 1f;

        // The decision to tell about: the one asked for once it was played and the replay waits, else the last one shown,
        // unless the replay came here past it.
        Moment ToTell()
        {
            if (asked != null) return Replayer.Seq >= asked.End && Replayer.Paused ? asked : null;
            var last = LastShown();
            return last != null && last.End >= since ? last : null;
        }

        // The last decision that the replay has shown whole.
        // Null when there was none yet, or when it is not judged yet: LastSeen tells which it is then.
        static Moment LastShown()
        {
            var last = LastSeen();
            return last.Seq == 0 ? null : ReviewRunner.Moments.FirstOrDefault(m => m.Seq == last.Seq);
        }
        static (int Turn, int Seq, int End) LastSeen() => ReviewRunner.Plan.LastOrDefault(d => d.End <= Replayer.Seq);

        // ---- the panels --------------------------------------------------------------------

        GameObject Corner(string name, float w, float h, float up, float x, float y)
        {
            var go = Node(name, canvasRoot.transform);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, up);
            rt.sizeDelta = new Vector2(w, h); rt.anchoredPosition = new Vector2(x, y);
            Frame(go);
            return go;
        }

        // The game's own menu and its friends open where the player is.
        static readonly System.Reflection.FieldInfo chatOpen = typeof(Ankama.OMG.UI.Chat.ChatUI).GetField("m_opened", Field);
        Ankama.OMG.UI.Chat.ChatUI chat;
        float nextChatLook;

        bool GameWindowOpen()
        {
            if (gameMenu != null && menuOpen?.GetValue(gameMenu) is true) return true;
            if (chat == null && Time.unscaledTime > nextChatLook) { nextChatLook = Time.unscaledTime + 2f; chat = FindObjectOfType<Ankama.OMG.UI.Chat.ChatUI>(); }
            return chat != null && chatOpen?.GetValue(chat) is true;
        }

        void MakePlayer()
        {
            EnsureCanvas();
            chartShown = momentShown = null;
            chart = null;
            float w = PlayerW, h = PlayerH;
            player = Corner("Replay", w, h, 1f, -6f, -62f);
            var top = player.transform;
            momentPanel = Corner("Review moment", MomentW, MomentH, 0f, -16f, 216f);
            momentPanel.SetActive(false);
            momentBody = Node("Body", momentPanel.transform).GetComponent<RectTransform>();
            momentBody.anchorMin = momentBody.anchorMax = momentBody.pivot = new Vector2(0.5f, 1f);
            momentBody.anchoredPosition = new Vector2(0f, -14f);

            float y = h / 2f - 31f, x = -w / 2f + 14f;
            float Put(float width) { float at = x + width / 2f; x += width + 5f; return at; }
            playIcon = IconBtn(top, Icons.Pause(), Put(44), y, 44, 38, Replayer.TogglePause, pink: false);
            speedText = Btn(top, "", Put(50), y, 50, 38, NextSpeed, 20);
            eyeIcon = IconBtn(top, Icons.Eye(), Put(44), y, 44, 38, ReplayHidden.Toggle, pink: false);
            float words = w - 28f - 44 - 50 - 44 - 36 - 36 - 34 - 44 - 35f;
            turnText = Label(top, "", 17, TextAnchor.MiddleCenter, Color.white, Put(words), y, words, 40);
            turnText.verticalOverflow = VerticalWrapMode.Overflow; turnText.horizontalOverflow = HorizontalWrapMode.Overflow;
            backIcon = IconBtn(top, Icons.Back(), Put(36), y, 36, 38, () => GoToTurn(-1), pink: false);
            nextIcon = IconBtn(top, Icons.Next(), Put(36), y, 36, 38, () => GoToTurn(1), pink: false);
            Btn(top, "?", Put(34), y, 34, 38, () => { every = !every; dismissed = 0; }, 22);
            IconBtn(top, Icons.Cross(), Put(44), y, 44, 38, Leave);

            var area = Node("Chart", top);
            Place(area, 0, -h / 2f + 36f, w - 58, 46);
            chart = area.GetComponent<RectTransform>();
        }

        // Turn 0 is the mulligan.
        static string TurnName(int turn) => turn == 0 ? "Mulligan" : "Turn " + turn;

        static void NextSpeed() => Replayer.SetSpeed(Replayer.Speeds[(Array.FindIndex(Replayer.Speeds, s => Math.Abs(s - Replayer.Speed) < 0.01f) + 1) % Replayer.Speeds.Length]);

        void RefreshPlayer()
        {
            string note = !ReviewRunner.Working ? "" : ReviewRunner.Total == 0 ? "reading" : ReviewRunner.Finished + " of " + ReviewRunner.Total;
            int at = leaving || Replayer.Jumping || Replayer.Reopening ? goingTo : Math.Max(Replayer.Turn, 0);
            string turn = TurnName(at) + (at == 0 ? "" : " / " + Replayer.LastTurn) + (note == "" ? "" : "\n<size=13><color=#ffd959>" + note + "</color></size>");
            if (turnText.text != turn) turnText.text = turn;
            string speed = Replayer.Speed.ToString(CultureInfo.InvariantCulture) + "×";
            if (speedText.text != speed) speedText.text = speed;
            playIcon.sprite = Replayer.Paused ? Icons.Play() : Icons.Pause();
            eyeIcon.sprite = ReplayHidden.Shown ? Icons.Eye() : Icons.EyeShut();
            void Lit(Image i, bool on) { i.color = new Color(1f, 1f, 1f, on ? 1f : 0.3f); }
            Lit(backIcon, Replayer.TurnStart(-1).Seq > 0); Lit(nextIcon, Replayer.TurnStart(1).Seq > 0);
        }

        Image Box(Transform parent, Color color, float x, float y, float w, float h, Sprite sprite = null)
        {
            var img = Node("Box", parent).AddComponent<Image>();
            img.sprite = sprite; img.color = color; img.raycastTarget = false;
            Place(img.gameObject, x, y, w, h);
            return img;
        }

        GameObject Badge(Transform parent, string text, Color color, float x, float y, float size, bool rim = true)
        {
            var edge = Box(parent, rim ? Color.white : color, x, y, size, size, Icons.Dot());
            if (rim) Box(edge.transform, color, 0, 0, size - 4f, size - 4f, Icons.Dot());
            Label(edge.transform, text, Mathf.RoundToInt(size * 0.56f), TextAnchor.MiddleCenter, Color.white, 0, 0, size * 1.6f, size, title: true);
            return edge.gameObject;
        }

        // ---- the chart ---------------------------------------------------------------------

        void DrawChart()
        {
            if (chart == null) return;
            var moments = ReviewRunner.Moments;
            var plan = ReviewRunner.Plan;   // the whole match, so that the line grows into its place
            string now = moments.Count + "|" + ReviewRunner.Working + "|" + ReviewRunner.Error + "|" + (asked?.Seq ?? 0) + "|" + plan.Count;
            float w = chart.sizeDelta.x, h = chart.sizeDelta.y;
            if (now != chartShown)
            {
                chartShown = now;
                foreach (Transform t in chart) Destroy(t.gameObject);
                // Under all the rest, a little larger than the chart: a click on it goes there.
                var ground = Box(chart, new Color(0f, 0f, 0f, 0.25f), 0, 0, w + 24f, h + 8f);
                ground.raycastTarget = true;
                ground.gameObject.AddComponent<Button>().onClick.AddListener(GoToPoint);
                Box(chart, new Color(1f, 1f, 1f, 0.28f), 0, ChartY(0.5), w, 1.5f);
                for (int i = 1; i < moments.Count; i++)
                {
                    var a = new Vector2(ChartX(plan, moments[i - 1].Seq), ChartY(moments[i - 1].Yours)); var b = new Vector2(ChartX(plan, moments[i].Seq), ChartY(moments[i].Yours));
                    var line = Box(chart, new Color(0.62f, 0.8f, 1f), (a.x + b.x) / 2f, (a.y + b.y) / 2f, (b - a).magnitude + 2f, 3f);
                    line.rectTransform.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg);
                }
                chartNow = Box(chart, Gold, 0, 0, 2.5f, h + 8f);
                var first = ReviewRunner.Result?.First() ?? new List<Moment>();
                foreach (var m in moments)
                {
                    if (!m.Bad && !m.Good) continue;
                    var badge = Badge(chart, m.Mark, MarkColor(m.Mark), ChartX(plan, m.Seq), ChartY(m.Yours), asked == m ? 34f : first.Contains(m) ? 29f : 24f);
                    badge.GetComponent<Image>().raycastTarget = true;
                    badge.AddComponent<Button>().onClick.AddListener(() => GoTo(m));
                }
                if (ReviewRunner.Error != null) Label(chart, ReviewRunner.Error, 15, TextAnchor.MiddleCenter, Ink, 0, 0, w, h);
            }
            // Where the replay is: by decisions once they are known, by turns before.
            float share = 0f;
            if (plan.Count > 1) share = Math.Max(0, asked != null ? plan.FindIndex(d => d.Seq == asked.Seq) : plan.FindLastIndex(d => d.End <= Replayer.Seq)) / (float)(plan.Count - 1);
            else if (Replayer.LastTurn > 1) share = Mathf.Clamp01((Replayer.Turn - 1f) / (Replayer.LastTurn - 1f));
            chartNow.rectTransform.anchoredPosition = new Vector2(-w / 2f + w * share, 0f);
        }

        float ChartX(List<(int Turn, int Seq, int End)> plan, int seq) => plan.Count < 2 ? 0f : -chart.sizeDelta.x / 2f + chart.sizeDelta.x * plan.FindIndex(d => d.Seq == seq) / (plan.Count - 1);
        float ChartY(double v) => -chart.sizeDelta.y / 2f + chart.sizeDelta.y * (float)v;

        // The decision under the mouse in the chart, -1: none.
        int Pointed()
        {
            if (chart == null || !chart.gameObject.activeInHierarchy) return -1;
            int n = ReviewRunner.Plan.Count;
            float w = chart.sizeDelta.x, h = chart.sizeDelta.y;
            if (n < 2 || !RectTransformUtility.ScreenPointToLocalPointInRectangle(chart, Input.mousePosition, null, out var p)) return -1;
            if (Math.Abs(p.x) > w / 2f + 12f || Math.Abs(p.y) > h / 2f + 6f) return -1;
            return Mathf.Clamp(Mathf.RoundToInt((p.x + w / 2f) / w * (n - 1)), 0, n - 1);
        }

        void GoToPoint()
        {
            int i = Pointed();
            if (i < 0) return;
            var d = ReviewRunner.Plan[i];
            goingToEnemy = false;
            Go(null, d.Turn, d.Seq);
        }

        void GoToTurn(int way)
        {
            var t = Replayer.TurnStart(way);
            if (t.Seq == 0) return;
            goingToEnemy = t.Turn == 0 ? false : OmgMain.FightInfo != null ? t.Fighter != OmgMain.FightInfo.Allied.Index : goingToEnemy;
            Go(null, t.Turn, t.Seq);
        }

        // The turn under the mouse and its chance to win.
        void PointAtChart()
        {
            int i = Pointed();
            if (i < 0) { if (tip != null) tip.SetActive(false); return; }
            if (tip == null)
            {
                tip = Node("Tip", canvasRoot.transform);
                Frame(tip).raycastTarget = false;
                Place(tip, 0, 0, 190, 40);
                tipText = Label(tip.transform, "", 17, TextAnchor.MiddleCenter, Ink, 0, 0, 180, 30);
            }
            tip.SetActive(true);
            var d = ReviewRunner.Plan[i];
            var m = ReviewRunner.Moments.FirstOrDefault(x => x.Seq == d.Seq);
            tipText.text = TurnName(d.Turn) + (m == null ? "" : ": " + Pct(m.Yours) + (MarkName(m.Mark) == "" || m.Mark == "=" ? "" : ", " + MarkName(m.Mark).ToLowerInvariant()));
            float x = ChartX(ReviewRunner.Plan, d.Seq), y = -chart.sizeDelta.y / 2f - 42f;
            tip.transform.position = chart.TransformPoint(new Vector3(Mathf.Min(x, chart.sizeDelta.x / 2f - 80f), y, 0f));
            tip.transform.SetAsLastSibling();
        }

        // ---- the moment --------------------------------------------------------------------

        // Takes the replay to a mark: before its play, which follows.
        void GoTo(Moment m) { goingToEnemy = false; Go(m, m.Turn, m.Seq); }

        void Go(Moment mark, int turn, int seq)
        {
            (asked, goingTo, since, leavingTo) = (mark, turn, seq, seq);
            played = false; dismissed = 0;
            chartShown = null;
            if (leaving) return;
            if (Replayer.Jumping || Replayer.Reopening && cover != null) { Replayer.JumpTo(seq, Leave); return; }
            leaving = true;
            ClearBoard(keepCard: every);      // the card for every turn stays, and changes on arrival
            StartCoroutine(SetOff());
        }

        // The picture of the board, as soon as it is drawn without the card, then the jump behind it.
        IEnumerator SetOff()
        {
            yield return new WaitForEndOfFrame();
            try
            {
                if (picture != null) Destroy(picture);
                picture = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
                picture.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
                picture.Apply(false);
            }
            catch (Exception e) { Debug.LogWarning("[KrosPlus] replay picture: " + e.Message); picture = null; }
            if (cover != null) Destroy(cover);
            cover = null;
            goingSince = Time.unscaledTime;
            MakeCover();
            Replayer.JumpTo(leavingTo, Leave);
            leaving = false;
        }

        // Only as tall as what it has to say: the board is behind it. 0: nothing to say.
        void Tall(float h)
        {
            momentBody.sizeDelta = new Vector2(MomentW - 44, Mathf.Max(0f, h - 28f));
            var panel = momentPanel.GetComponent<RectTransform>();
            panel.sizeDelta = new Vector2(MomentW, h);
            // Above the own cards; at the mulligan there are none yet, and its three cards lie where the panel would be.
            panel.anchoredPosition = new Vector2(-16f, Replayer.Turn <= 0 ? 6f : 216f);
            momentPanel.SetActive(h > 0f);
        }

        void DrawMoment()
        {
            var shown = ToTell();
            int turn = -1;
            if (every) (turn, shown) = Current();
            string what = every ? shown != null ? "turn" : turn >= 0 ? "wait" : "help" : shown != null && shown.Seq != dismissed && (shown.Bad || shown.Good) ? "tell" : "";
            bool away = every && turn >= 0 && (turn != Replayer.Turn || turn > 0 && !MyTurn);
            string now = what + "|" + turn + "|" + Replayer.Turn + "|" + away + "|" + (shown?.Seq ?? -1) + "|" + shown?.Mark + "|" + ReviewRunner.Learned.Count + "|" + (shown != null && shown.Parts > 1 ? StepsOf(shown).Count(s => s.Of != null) : 0) + "|" + (every && ReviewRunner.Result != null)
                + "|" + (shown == null ? 0 : shown.DrawLuck + 2 * shown.PlayLuck + 3 * shown.CameLuck + 5 * shown.EndedLuck);       // the luck comes after the marks
            if (now == momentShown) return;
            momentShown = now;
            hover = null;
            foreach (Transform t in momentBody) Destroy(t.gameObject);
            if (what == "") Tall(0f);
            else if (what == "help") Only("ABOUT THE REVIEW", ReviewRunner.Error ?? "Your choices are judged one by one, and this card follows the replay: it comes with the first of them.");
            else if (what == "wait") Only(away ? NowHeading() : TurnName(turn).ToUpperInvariant(), ReviewRunner.Error ?? (turn == 0 ? "Your mulligan" : away ? "Your turn " + turn : "This turn") + " is not judged yet. It comes here as soon as it is.");
            else Tell(shown, away);
            if (what != "") Close(shown);
        }

        static bool MyTurn => OmgMain.FightInfo != null && OmgMain.FightInfo.IsMyTurn;

        // The same turn as the player bar says.
        static string NowHeading() => Replayer.Turn <= 0 ? "MULLIGAN" : "TURN " + Replayer.Turn + ": " + (MyTurn ? "YOUR TURN" : "THE ENEMY'S TURN");

        // The turn that the replay is in: the player's decision being played, or in the enemy's turn their last one.
        // Turn 0: the mulligan, -1: the player had none yet. No moment: it is not judged yet.
        (int Turn, Moment Of) Current()
        {
            if (asked != null) return (asked.Turn, asked);
            var plan = ReviewRunner.Plan;
            int i = plan.FindIndex(d => d.End >= Replayer.Seq);
            bool mine = MyTurn;
            if (i < 0 || Replayer.Seq != plan[i].End && (!mine || plan[i].Turn != Replayer.Turn)) i = plan.FindLastIndex(d => d.End <= Replayer.Seq);
            return i < 0 ? (-1, null) : (plan[i].Turn, ReviewRunner.Moments.FirstOrDefault(m => m.Seq == plan[i].Seq));
        }

        // The small cross of the card.
        void Close(Moment shown)
        {
            var img = Node("Close", momentBody).AddComponent<Image>();
            img.sprite = Icons.Cross(); img.color = new Color(1f, 1f, 1f, 0.75f);
            Place(img.gameObject, Wide / 2f - 10f, Top - 14f, 24, 24);
            img.gameObject.AddComponent<Button>().onClick.AddListener(() =>
            {
                every = false;
                dismissed = shown?.Seq ?? 0;
            });
        }

        float Top => momentBody.sizeDelta.y / 2f;
        float Wide => momentBody.sizeDelta.x;

        void Title(string text, string mark)
        {
            float x = 0f;
            if (MarkName(mark) != "" && mark != "=") { Badge(momentBody, mark, MarkColor(mark), -Wide / 2f + 18f, Top - 18f, 34f); x = 42f; }
            Label(momentBody, text, 23, TextAnchor.MiddleLeft, titleColor, x / 2f - 15f, Top - 18f, Wide - x - 30f, 34, title: true);
        }

        // A card with nothing but words.
        void Only(string title, string text)
        {
            var label = Label(momentBody, text + HowTo(), 17, TextAnchor.UpperLeft, Ink, 0, 0, MomentW - 44f, 1000);
            float h = label.preferredHeight + 6f;
            Tall(28f + 44f + h);
            Place(label.gameObject, 0, -Top + h / 2f, Wide, h);
            Title(title, "");
        }

        // Under the card that follows the turns.
        static string HowTo()
        {
            var r = ReviewRunner.Result;
            var luck = r == null ? new List<string>() : new[] { ("draws ", r.Draws), ("your dice and effects ", r.Plays), ("enemy dice ", r.EnemyDice), ("turn ends ", r.TurnEnds) }
                .Where(x => Math.Abs(x.Item2) >= 0.005).Select(x => x.Item1 + Points(x.Item2)).ToList();
            return "\n\n<size=14><color=#a8b5db>%: chance to win, bot against bot." + (Replayer.Turn <= 0 ? "" : " Blue: card played, pink: its target.")
                + (luck.Count == 0 ? "" : "\nLuck in the match: " + string.Join(", ", luck)) + "</color></size>";
        }

        // The best choices and the one played, best first, with their chances; the plays of the one under the mouse show on the board.
        void Rows(List<Option> few, float y)
        {
            y -= ChoiceH / 2f;
            foreach (var o in few)
            {
                bool best = o.Win >= few[0].Win - 1e-9;
                var row = Box(momentBody, best ? new Color(0.1f, 0.6f, 0.55f, 0.45f) : o.Yours ? new Color(1f, 0.85f, 0.35f, 0.22f) : new Color(1f, 1f, 1f, 0.09f), 0, y, Wide, ChoiceH - 4f);
                row.raycastTarget = true;
                float right = o.Yours ? 118f : 66f;
                var text = Label(row.transform, o.Text(ReviewRunner.Me), 17, TextAnchor.MiddleLeft, Ink, -right / 2f, 0, Wide - 20f - right, ChoiceH - 5f);
                text.resizeTextForBestFit = true; text.resizeTextMinSize = 11; text.resizeTextMaxSize = 17;
                Label(row.transform, Pct(o.Win), 22, TextAnchor.MiddleRight, best ? Color.white : Ink, Wide / 2f - 40f, 0, 60, 28, title: true);
                if (o.Yours) Label(row.transform, "played", 14, TextAnchor.MiddleRight, Gold, Wide / 2f - 92f, 0, 50, 20);
                OnPointer(row.gameObject, () => hover = o, () => { if (hover == o) hover = null; });
                y -= ChoiceH;
            }
        }

        const float ChoiceH = 40f;

        // ---- a turn in steps ---------------------------------------------------------------

        // A die, a drawn card or a shown Dofus cuts a turn in two: what was chosen before it was known, and after. The card
        // shows the turn from top to bottom: the choice, what it told, the next choice. The step that the replay is at has
        // all its choices, the others only what was played, and a click on them goes there.

        const float StepH = 28f, NewsH = 58f;

        static List<(int Seq, int End, Moment Of)> StepsOf(Moment m) =>
            ReviewRunner.Plan.Where(d => d.Turn == m.Turn).Select(d => (d.Seq, d.End, ReviewRunner.Moments.FirstOrDefault(x => x.Seq == d.Seq))).ToList();

        static List<Option> Three(Moment m)
        {
            var all = Few(m);
            var some = all.Where(o => !o.Yours).Take(3).ToList();
            return all.Where(o => o.Yours || some.Contains(o)).ToList();
        }

        static float StepsHeight(List<(int Seq, int End, Moment Of)> steps, Moment m) =>
            steps.Sum(s => StepH + (s.Of == m ? ChoiceH * Three(m).Count : ChoiceH)) + NewsH * (steps.Count - 1);

        void Steps(List<(int Seq, int End, Moment Of)> steps, Moment m, float y)
        {
            for (int i = 0; i < steps.Count; i++)
            {
                var s = steps[i];
                bool here = s.Of == m;
                var ink = here ? Color.white : Dim;
                Badge(momentBody, (i + 1).ToString(), here ? new Color(0.13f, 0.45f, 0.95f) : new Color(0.3f, 0.35f, 0.5f), -Wide / 2f + 12f, y - StepH / 2f, 24f);
                Label(momentBody, i == 0 ? "FIRST" : "THEN, KNOWING THAT", 16, TextAnchor.MiddleLeft, ink, 16f, y - StepH / 2f, Wide - 32f, StepH, title: true);
                if (s.Of != null && (s.Of.Bad || s.Of.Good)) Badge(momentBody, s.Of.Mark, MarkColor(s.Of.Mark), Wide / 2f - 14f, y - StepH / 2f, 26f);
                y -= StepH;
                if (here) { var few = Three(m); Rows(few, y); y -= ChoiceH * few.Count; }
                else
                {
                    var row = Box(momentBody, new Color(1f, 1f, 1f, 0.05f), 0, y - ChoiceH / 2f, Wide, ChoiceH - 4f);
                    var yours = s.Of?.YourOption;
                    var text = Label(row.transform, s.Of == null ? "Not judged yet" : yours?.Text(ReviewRunner.Me) ?? "", 17, TextAnchor.MiddleLeft, Dim, -59f, 0, Wide - 138f, ChoiceH - 5f);
                    text.resizeTextForBestFit = true; text.resizeTextMinSize = 11; text.resizeTextMaxSize = 17;
                    if (s.Of != null)
                    {
                        Label(row.transform, Pct(s.Of.Yours), 22, TextAnchor.MiddleRight, Dim, Wide / 2f - 40f, 0, 60, 28, title: true);
                        Label(row.transform, "played", 14, TextAnchor.MiddleRight, Dim, Wide / 2f - 92f, 0, 50, 20);
                        row.raycastTarget = true;
                        var to = s.Of;
                        var b = row.gameObject.AddComponent<Button>();
                        b.navigation = new Navigation { mode = Navigation.Mode.None };
                        b.onClick.AddListener(() => GoTo(to));
                    }
                    y -= ChoiceH;
                }
                if (i + 1 < steps.Count) { News(s, steps[i + 1].Seq, y - NewsH / 2f); y -= NewsH; }
            }
        }

        static readonly Dictionary<int, Sprite> arts = new Dictionary<int, Sprite>();

        // The picture of a card that is played. A Seed is planted without a card of the hand, but it has one.
        static Sprite Art(ToldPlay play)
        {
            if (play == null) return null;
            int id = play.Id > 0 ? play.Id : Sim.Registry.IdOf(play.Card);
            if (id <= 0) return null;
            if (arts.TryGetValue(id, out var art) && art != null) return art;
            try { art = Tracker.Card((uint)id)?.LoadIllustrationImmediate(); }
            catch (Exception e) { Debug.LogWarning("[KrosPlus] review picture: " + e.Message); }
            return arts[id] = art;
        }

        // Between two steps: the picture of the card, what it told, and what that was worth.
        void News((int Seq, int End, Moment Of) s, int next, float y)
        {
            var strip = Box(momentBody, new Color(0.16f, 0.2f, 0.42f, 0.9f), 0, y, Wide, NewsH - 8f);
            string said = Learned.Text(ReviewRunner.Learned.Where(l => l.Seq >= s.End && l.Seq < Math.Max(next, s.End + 1)), ReviewRunner.Me);
            var card = s.Of?.YourOption?.Plays.LastOrDefault();
            float left = 10f;
            var art = Art(card);
            if (art != null)
            {
                var img = Node("Card", strip.transform).AddComponent<Image>();
                img.sprite = art; img.preserveAspect = true; img.raycastTarget = false;
                Place(img.gameObject, -Wide / 2f + 32f, 0, 52f, NewsH - 14f);
                left = 66f;
            }
            if (said == "") said = "Luck decided how it went.";
            if (card != null && !said.StartsWith(card.Card)) said = card.Card + ": " + char.ToLowerInvariant(said[0]) + said.Substring(1);
            bool worth = s.Of != null && Math.Abs(s.Of.PlayLuck) >= 0.005;
            float right = worth ? 96f : 10f;
            var t = Label(strip.transform, said, 17, TextAnchor.MiddleLeft, Gold, (left - right) / 2f, 0, Wide - left - right, NewsH - 12f);
            t.resizeTextForBestFit = true; t.resizeTextMinSize = 12; t.resizeTextMaxSize = 17;
            if (!worth) return;
            Label(strip.transform, Points(s.Of.PlayLuck), 22, TextAnchor.MiddleRight, s.Of.PlayLuck > 0 ? new Color(0.45f, 0.95f, 0.7f) : new Color(1f, 0.55f, 0.5f), Wide / 2f - 46f, 7f, 72, 28, title: true);
            Label(strip.transform, "luck", 13, TextAnchor.MiddleRight, Dim, Wide / 2f - 46f, -13f, 72, 18);
        }

        static List<Option> Few(Moment m)
        {
            var all = m.Options.OrderByDescending(o => o.Win).ToList();
            var few = all.Where(o => !o.Yours).Take(4).Concat(all.Where(o => o.Yours)).ToList();
            return few.OrderByDescending(o => o.Win).ToList();
        }

        static void OnPointer(GameObject go, Action enter, Action exit)
        {
            var t = go.AddComponent<EventTrigger>();
            void On(EventTriggerType type, Action a) { var e = new EventTrigger.Entry { eventID = type }; e.callback.AddListener(_ => a()); t.triggers.Add(e); }
            On(EventTriggerType.PointerEnter, enter);
            On(EventTriggerType.PointerExit, exit);
        }

        // After a second look without a mark: a small difference that is real, or one that may be chance.
        static string TooClose(Moment m) => m.Gap > Sim.Planner.ERRORS * m.GapError ? ": too little to call it a mistake." : ", but a closer look did not confirm it.";

        // A turn without a mark.
        static string Plain(Moment m)
        {
            var bot = m.BestOption;
            int less = bot == null ? 0 : (int)Math.Round(100 * (bot.Win - m.Yours));
            if (m.Mulligan && bot != null && less <= 0) return "No other choice looks better than yours.";
            if (m.Mulligan && bot != null) return "The best choice looks " + less + (less == 1 ? " point" : " points") + " better" + (m.Mark == "=" ? TooClose(m) : ": too little to matter.");
            if (bot == null) return "The bot found nothing else to do.";
            if (less <= 0) return "The bot found nothing better than your play.";
            return "The bot's first choice looks " + less + (less == 1 ? " point" : " points") + " better" + (m.Mark == "=" ? TooClose(m) : ": too little to matter.");
        }

        // luckShown: the card says already what the dice and cards of the play were worth.
        static string Reason(Moment m, bool luckShown)
        {
            var t = "";
            if (m.Mark == "??" || m.Mark == "?") t = MarkName(m.Mark) + ": your chance to win went from " + Pct(m.Best) + " to " + Pct(m.Yours) + ".";
            else if (m.Mark == "!!") t = "Brilliant: " + Pct(m.Yours) + ", where the bot found nothing better than " + Pct(m.BestOption?.Win ?? m.Best) + ".";
            else if (m.Mark == "!") t = "Great: the only good play. " + Pct(m.Yours) + ", and no other idea comes near.";
            else t = Plain(m);
            if (m.Checked) t += " The difference is " + Math.Round(100 * m.Gap) + " points, give or take " + Math.Round(200 * m.GapError) + ".";
            if (m.Why != "") t += "\n" + m.Why;
            if (m.Then == "missed") t += "\nThe enemy did not profit from it: by your next turn your chance was back.";
            else if (m.Then == "paid") t += "\nThe enemy profited: your chance had not come back by your next turn.";
            var luck = new List<string>();
            if (m.Drawn != "" && Math.Abs(m.DrawLuck) >= 0.005) luck.Add("drawing " + m.Drawn + " " + Points(m.DrawLuck));
            if (!luckShown && Math.Abs(m.PlayLuck) >= 0.005) luck.Add("the dice and cards of the play " + Points(m.PlayLuck));
            if (Math.Abs(m.CameLuck) >= 0.005) luck.Add(m.CameBy + " as the enemy's turn ended " + Points(m.CameLuck));
            if (Math.Abs(m.EndedLuck) >= 0.005) luck.Add(m.EndedBy + " as your turn ended " + Points(m.EndedLuck));
            if (luck.Count > 0) t += "\n<color=#a8b5db>Luck, in points: " + string.Join(", ", luck) + "</color>";
            return t;
        }

        // A play: the choices and the reason.
        // away: the replay is in another turn by now, so the title says which, and a line whose play this is.
        void Tell(Moment m, bool away)
        {
            float under = away ? 28f : 0f;
            var steps = m.Parts > 1 ? StepsOf(m) : null;
            if (steps != null && (steps.Count < 2 || steps.All(s => s.Of != m))) steps = null;
            // A turn in steps is tall enough without the general words.
            var label = Label(momentBody, Reason(m, steps != null && steps[steps.Count - 1].Of != m) + (every && steps == null ? HowTo() : ""), 17, TextAnchor.UpperLeft, Ink, 0, 0, MomentW - 44f, 1000);
            float text = Mathf.Min(steps != null ? 170f : every ? 330f : 220f, label.preferredHeight + 6f);
            Tall(28f + 40f + under + (steps != null ? StepsHeight(steps, m) : ChoiceH * Few(m).Count) + 8f + text);
            Place(label.gameObject, 0, -Top + text / 2f, Wide, text);
            label.resizeTextForBestFit = true; label.resizeTextMinSize = 12; label.resizeTextMaxSize = 17;
            string verdict = m.Bad || m.Good ? MarkName(m.Mark) : Pct(m.Yours) + " to win";
            // Of a turn in steps: from the first choice to the last, and each step has its own mark.
            if (steps != null && !(away && (m.Bad || m.Good)))
            {
                var judged = steps.Where(s => s.Of != null).Select(s => Pct(s.Of.Yours)).ToList();
                verdict = (judged[0] == judged[judged.Count - 1] ? judged[0] : judged[0] + " → " + judged[judged.Count - 1]) + " to win";
            }
            if (away)
            {
                Title(NowHeading(), "");
                Label(momentBody, (m.Mulligan ? "Your mulligan" : (steps != null ? "Your last turn, turn " : "Your last play, in turn ") + m.Turn) + ": " + verdict.ToLowerInvariant(), 17, TextAnchor.MiddleLeft, Gold, 0, Top - 50f, Wide, 24);
            }
            else Title((m.Turn == Replayer.Turn ? "" : m.Mulligan ? "YOUR " : "YOUR LAST ") + TurnName(m.Turn).ToUpperInvariant() + ": " + verdict.ToUpperInvariant(), steps != null ? "" : m.Mark);
            if (steps != null) Steps(steps, m, Top - 40f - under); else Rows(Few(m), Top - 40f - under);
        }

        // ---- on the board ------------------------------------------------------------------

        static bool OnScreen(float x, float y, out Vector2 at)
        {
            at = default;
            var cam = Camera.main;
            if (cam == null || IsoWorld.instance == null) return false;
            var p = cam.WorldToScreenPoint(IsoWorld.IsoToWorld(new Vector3(x, y, 0f)));
            at = p;
            return true;
        }

        void ShowBadges(Option o)
        {
            ClearBadges();
            badgesOf = o;
            if (o.Swap) { ShowSwap(o); return; }
            for (int i = 0; i < o.Plays.Count; i++)
            {
                var m = o.Plays[i];
                if (m.X >= 0) badges.Add(BoardBadge((i + 1).ToString(), new Color(0.13f, 0.45f, 0.95f), m.X, m.Y, Art(m)));
                if (m.AtY >= 0) badges.Add(BoardBadge((i + 1).ToString(), m.Id == 0 ? new Color(0.13f, 0.45f, 0.95f) : new Color(0.85f, 0.2f, 0.5f), m.AtX >= 0 ? m.AtX : 4.5f, m.AtY, Art(m)));
            }
            // Two on one cell stand side by side.
            for (int i = 0; i < badges.Count; i++)
            {
                float before = 0;
                for (int k = 0; k < i; k++) if (badges[k].name == badges[i].name) before += badges[k].transform.Find("Picture") != null ? ArtSize + 4f : 42f;
                foreach (Transform part in badges[i].transform) part.localPosition += new Vector3(before, 0, 0);
            }
            PlaceBadges();
        }

        // The mulligan: a round arrow on each card that this choice replaces. Afterwards those cards are gone.
        void ShowSwap(Option o)
        {
            var cards = ReplayConnection.MulliganCards();
            foreach (var m in o.Plays)
            {
                if (m.X < 0 || m.X >= cards.Count) continue;
                var canvas = cards[m.X].GetComponentInParent<Canvas>();
                var cam = canvas == null || canvas.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.rootCanvas.worldCamera != null ? canvas.rootCanvas.worldCamera : Camera.main;
                var go = Node("Swap", canvasRoot.transform);
                Place(go, 0, 0, 10, 10);
                go.transform.position = (Vector3)RectTransformUtility.WorldToScreenPoint(cam, cards[m.X].transform.position);
                // under the game's own cross, which marks what was replaced
                Badge(go.transform, "", new Color(0.13f, 0.45f, 0.95f), 0, -90f, 74f);
                Box(go.transform, Color.white, 0, -90f, 48f, 48f, Icons.Replay());
                badges.Add(go);
            }
        }

        const float ArtSize = 64f;                       // as wide as half a cell: pictures on neighbours do not overlap

        // A number or a mark on a cell, over the picture of the card when there is one, framed in the same colour.
        GameObject BoardBadge(string text, Color color, float x, float y, Sprite art = null)
        {
            var go = Node(x.ToString(CultureInfo.InvariantCulture) + ";" + y.ToString(CultureInfo.InvariantCulture), canvasRoot.transform);
            Place(go, 0, 0, 10, 10);
            if (art != null)
            {
                var frame = Box(go.transform, color, 0, 0, ArtSize, ArtSize);
                frame.name = "Picture"; frame.raycastTarget = false;
                var window = Node("Window", frame.transform);
                Place(window, 0, 0, ArtSize - 6f, ArtSize - 6f);
                window.AddComponent<RectMask2D>();
                var img = Node("Card", window.transform).AddComponent<Image>();
                img.sprite = art; img.raycastTarget = false;
                // fills the frame, cut at its longer side
                float fit = (ArtSize - 6f) / Mathf.Min(art.rect.width, art.rect.height);
                Place(img.gameObject, 0, 0, art.rect.width * fit, art.rect.height * fit);
            }
            Badge(go.transform, text, color, 0, art != null ? -ArtSize / 2f + 6f : 0, art != null ? 30f : 40f);
            return go;
        }

        void PlaceBadges() { foreach (var b in badges) PlaceBadge(b); }

        static void PlaceBadge(GameObject b)
        {
            if (b.name == "Swap") return;                // the cards of the mulligan lie still
            var at = b.name.Split(';');
            bool ok = OnScreen(float.Parse(at[0], CultureInfo.InvariantCulture), float.Parse(at[1], CultureInfo.InvariantCulture), out var p);
            if (ok) b.transform.position = p;
        }

        void ClearBadges()
        {
            foreach (var b in badges) if (b != null) Destroy(b);
            badges.Clear();
            badgesOf = null;
        }

        // The mark goes when the turn is over: a moment later while the replay runs, so that it is seen after the last play too.
        bool StillThere(Moment m)
        {
            if (m != markOf) (markOf, markSince) = (m, Time.unscaledTime);
            if (m.Turn != Replayer.Turn) return false;
            return MyTurn || Replayer.Seq <= m.End || Time.unscaledTime - markSince < AfterPlay;
        }
        Moment markOf;
        float markSince;
        const float AfterPlay = 2.5f;

        // The mark of a play that was just shown, where it was played.
        void MarkBoard(Moment m)
        {
            if (m != boardMarkOf)
            {
                boardMarkOf = m;
                if (boardMark != null) Destroy(boardMark);
                boardMark = null;
                var play = m == null || m.Mulligan ? null : m.YourOption?.Plays.LastOrDefault(x => x.X >= 0 || x.AtX >= 0);
                if (play != null) boardMark = BoardBadge(m.Mark, MarkColor(m.Mark), play.X >= 0 ? play.X : play.AtX, play.X >= 0 ? play.Y : play.AtY);
            }
            if (boardMark != null) PlaceBadge(boardMark);
        }

        // ---- on the way to a moment --------------------------------------------------------

        // The picture taken when the replay set off, or a dark ground when there is none, with the turn it goes to.
        void MakeCover()
        {
            EnsureCanvas();
            cover = Node("On the way", canvasRoot.transform);
            Stretch(cover);
            coverFade = cover.AddComponent<CanvasGroup>();
            if (picture != null)
            {
                cover.AddComponent<RawImage>().texture = picture;
                var sign = Node("Sign", cover.transform);
                Frame(sign).raycastTarget = false;
                Place(sign, 0, 0, 230, 74);
                var rt = sign.GetComponent<RectTransform>();
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f); rt.anchoredPosition = new Vector2(0f, -120f);
                coverTitle = Label(sign.transform, "", 26, TextAnchor.MiddleCenter, titleColor, 0, 0, 210, 34, title: true);
                coverAt = Label(sign.transform, "", 14, TextAnchor.MiddleCenter, Ink, 0, -19, 210, 20);
            }
            else
            {
                cover.AddComponent<Image>().color = new Color(0.03f, 0.05f, 0.14f, 1f);
                coverTitle = Label(cover.transform, "", 44, TextAnchor.MiddleCenter, titleColor, 0, 20, 900, 70, title: true);
                coverAt = Label(cover.transform, "", 24, TextAnchor.MiddleCenter, Ink, 0, -40, 900, 40);
            }
        }
        Text coverTitle;

        void ShowCover(bool on)
        {
            if (on && cover == null && !leaving && looked) { goingSince = Time.unscaledTime; MakeCover(); }
            if (cover != null && on)
            {
                coverFade.alpha = 1f;
                coverFade.blocksRaycasts = true;
                cover.transform.SetAsLastSibling();
                if (player != null) player.transform.SetAsLastSibling();
                if (every && momentPanel != null) momentPanel.transform.SetAsLastSibling();
                bool opening = GoingToWatch;
                coverTitle.text = opening ? "OPENING THE REPLAY" : TurnName(goingTo).ToUpperInvariant();
                // Most ways are too short to read anything.
                bool slow = !opening && Time.unscaledTime - goingSince > 1.5f;
                coverAt.text = opening ? "" : !slow ? (goingTo == 0 ? "your starting cards" : goingToEnemy ? "the enemy's turn" : "your turn") : Replayer.Active && Replayer.Turn > 0 ? "now at turn " + Replayer.Turn : "from the start of the match";
                coverTitle.rectTransform.anchoredPosition = new Vector2(0f, picture == null ? 20f : 9f);
            }
            else if (cover != null && !leaving)
            {
                coverFade.blocksRaycasts = false;
                coverFade.alpha -= Time.unscaledDeltaTime / 0.35f;
                if (coverFade.alpha <= 0f)
                {
                    Destroy(cover); cover = null;
                    if (picture != null) Destroy(picture);
                    picture = null;
                }
            }
            // A turn a second would be noisy.
            if (on != quiet && OmgMain.AudioManager != null)
            {
                if (on) wasMuted = OmgMain.AudioManager.muted;
                OmgMain.AudioManager.muted = on || wasMuted;
                quiet = on;
            }
        }
    }
}
