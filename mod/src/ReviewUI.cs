// The controls of a replay and the match review (ReviewRunner.cs makes it): a small player under the game's own
// buttons, at the top right, with play, speed, the opponent's cards, the marks before and after, and leave; under
// them the match as a line of the chance to win. A card at the bottom right comes only when there is something to say.
//
// A click on a mark takes the replay there and stops before the play. The card has the choices with their chances,
// the reason and the luck. A click on the line just goes there.
// On the board: numbers where the plays of the choice under the mouse go, and the mark of a play just shown.

using System;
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
        bool help;
        long reviewFor;
        int dismissed, goingTo;                          // the decision whose card was closed; the turn on the way to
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
        GameObject coverStop;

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
            ShowCover(Replayer.Reopening || GoingToWatch || Replayer.Active && Replayer.Jumping);
            if (inReplay && reviewFor != Replayer.MatchId)
            {
                // The review starts with the replay, or comes from the history when the match was reviewed before.
                reviewFor = Replayer.MatchId;
                asked = null; dismissed = 0; help = false;
                ReviewRunner.Start(reviewFor);
                chartShown = momentShown = null;
            }
            if (!Replayer.Active && !Replayer.Reopening && !(MainStateMachine.Instance?.CurrentState is ReplayFightState)) { reviewFor = 0; asked = null; }
            bool show = inReplay && !Replayer.Jumping && !Replayer.Reopening;
            if (show && player == null) MakePlayer();
            bool room = show && !GameWindowOpen();
            if (player != null && player.activeSelf != room) player.SetActive(room);
            if (!show)
            {
                if (momentPanel != null) momentPanel.SetActive(false);
                momentShown = null;
                if (tip != null) tip.SetActive(false);
                ClearBadges(); MarkBoard(null);
                return;
            }
            if (asked != null && Replayer.Seq >= asked.End) asked = null;
            RefreshPlayer();
            DrawChart();
            DrawMoment();
            PointAtChart();
            var on = asked == null ? LastShown() : null;
            MarkBoard(on != null && on.Mark != "" && on.Mark != "=" ? on : null);
            if (badgesOf != null) PlaceBadges();
        }

        // The last decision that the replay has shown whole.
        // Null when there was none yet, or when it is not judged yet: LastSeen tells which it is then.
        static Moment LastShown()
        {
            var last = LastSeen();
            return last.Turn == 0 ? null : ReviewRunner.Moments.FirstOrDefault(m => m.Seq == last.Seq);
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
            backIcon = IconBtn(top, Icons.Back(), Put(36), y, 36, 38, () => { if (Mark(-1) is Moment m) GoTo(m); }, pink: false);
            nextIcon = IconBtn(top, Icons.Next(), Put(36), y, 36, 38, () => { if (Mark(1) is Moment m) GoTo(m); }, pink: false);
            Btn(top, "?", Put(34), y, 34, 38, () => { help = !help; }, 22);
            IconBtn(top, Icons.Cross(), Put(44), y, 44, 38, Leave);

            var area = Node("Chart", top);
            Place(area, 0, -h / 2f + 36f, w - 58, 46);
            chart = area.GetComponent<RectTransform>();
        }

        static void NextSpeed() => Replayer.SetSpeed(Replayer.Speeds[(Array.FindIndex(Replayer.Speeds, s => Math.Abs(s - Replayer.Speed) < 0.01f) + 1) % Replayer.Speeds.Length]);

        // The mark before (-1) or after (1) where the replay is.
        Moment Mark(int way)
        {
            var marks = ReviewRunner.Moments.Where(m => m.Bad || m.Good).OrderBy(m => m.Seq);
            if (way > 0) return marks.FirstOrDefault(m => asked != null ? m.Seq > asked.Seq : m.Seq > Replayer.Seq);
            return marks.LastOrDefault(m => asked != null ? m.Seq < asked.Seq : m.Seq <= Replayer.Seq);
        }

        void RefreshPlayer()
        {
            string note = !ReviewRunner.Working ? "" : ReviewRunner.Total == 0 ? "reading" : ReviewRunner.Finished + " of " + ReviewRunner.Total;
            string turn = "Turn " + Math.Max(Replayer.Turn, 0) + " / " + Replayer.LastTurn + (note == "" ? "" : "\n<size=13><color=#ffd959>" + note + "</color></size>");
            if (turnText.text != turn) turnText.text = turn;
            string speed = Replayer.Speed.ToString(CultureInfo.InvariantCulture) + "×";
            if (speedText.text != speed) speedText.text = speed;
            playIcon.sprite = Replayer.Paused ? Icons.Play() : Icons.Pause();
            eyeIcon.sprite = ReplayHidden.Shown ? Icons.Eye() : Icons.EyeShut();
            void Lit(Image i, bool on) { i.color = new Color(1f, 1f, 1f, on ? 1f : 0.3f); }
            Lit(backIcon, Mark(-1) != null); Lit(nextIcon, Mark(1) != null);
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
            if (chart == null || !chart.gameObject.activeInHierarchy || cover != null) return -1;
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
            asked = null; help = false;
            var d = ReviewRunner.Plan[i];
            goingTo = d.Turn;
            Replayer.JumpTo(d.Seq, Leave);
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
            tipText.text = "Turn " + d.Turn + (m == null ? "" : ": " + Pct(m.Yours) + (MarkName(m.Mark) == "" || m.Mark == "=" ? "" : ", " + MarkName(m.Mark).ToLowerInvariant()));
            float x = ChartX(ReviewRunner.Plan, d.Seq), y = -chart.sizeDelta.y / 2f - 42f;
            tip.transform.position = chart.TransformPoint(new Vector3(Mathf.Min(x, chart.sizeDelta.x / 2f - 80f), y, 0f));
            tip.transform.SetAsLastSibling();
        }

        // ---- the moment --------------------------------------------------------------------

        // Takes the replay to a moment, before its play.
        void GoTo(Moment m)
        {
            asked = m; help = false; dismissed = 0; goingTo = m.Turn;
            Replayer.JumpTo(m.Seq, Leave);
        }

        // Only as tall as what it has to say: the board is behind it. 0: nothing to say.
        void Tall(float h)
        {
            momentBody.sizeDelta = new Vector2(MomentW - 44, Mathf.Max(0f, h - 28f));
            momentPanel.GetComponent<RectTransform>().sizeDelta = new Vector2(MomentW, h);
            momentPanel.SetActive(h > 0f);
        }

        void DrawMoment()
        {
            var shown = asked ?? LastShown();
            string what = help ? "help" : shown != null && shown.Seq != dismissed && (shown.Bad || shown.Good) ? "tell" : "";
            string now = what + "|" + (shown?.Seq ?? -1) + "|" + (help && ReviewRunner.Result != null);
            if (now == momentShown) return;
            momentShown = now;
            ClearBadges();
            foreach (Transform t in momentBody) Destroy(t.gameObject);
            if (what == "") Tall(0f);
            else if (what == "help") { Tall(330f); Help(); }
            else Tell(shown);
            if (what != "") Close(shown);
        }

        // The small cross of the card.
        void Close(Moment shown)
        {
            var img = Node("Close", momentBody).AddComponent<Image>();
            img.sprite = Icons.Cross(); img.color = new Color(1f, 1f, 1f, 0.75f);
            Place(img.gameObject, Wide / 2f - 10f, Top - 14f, 24, 24);
            img.gameObject.AddComponent<Button>().onClick.AddListener(() =>
            {
                if (help) help = false;
                else dismissed = shown?.Seq ?? 0;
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

        void Help()
        {
            Title("ABOUT THE REVIEW", "");
            var r = ReviewRunner.Result;
            Label(momentBody, "The line is your chance to win: how often one bot would win against another from there, knowing only what you knew. Row 1 is the one at the top left of the board.\n\n"
                    + "Click a mark to go to that turn, or anywhere on the line to go there. The arrows go from mark to mark."
                    + (r == null ? "" : "\n\n<color=#a8b5db>Luck in this match, in points: draws " + Points(r.Draws) + ", your dice and effects " + Points(r.Plays) + ", enemy dice " + Points(r.EnemyDice) + ", dice at turn ends " + Points(r.TurnEnds) + "</color>"),
                17, TextAnchor.UpperLeft, Ink, 0, -20, Wide, Top * 2f - 44f);
        }

        static string Heading(Moment m) => "TURN " + m.Turn + (m.Parts > 1 && m.Part > 1 ? ", AFTER THE " + (m.Part == 2 ? "1ST" : m.Part == 3 ? "2ND" : m.Part == 4 ? "3RD" : (m.Part - 1) + "TH") + " SURPRISE" : "");

        // The best choices and the one played, best first, with their chances; the plays of the one under the mouse show on the board.
        void Rows(Moment m)
        {
            float y = Top - 40f - ChoiceH / 2f;
            var few = Few(m);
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
                OnPointer(row.gameObject, () => ShowBadges(o), ClearBadges);
                y -= ChoiceH;
            }
        }

        const float ChoiceH = 40f;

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

        static string Reason(Moment m)
        {
            var t = "";
            if (m.Mark == "??" || m.Mark == "?") t = MarkName(m.Mark) + ": your chance to win went from " + Pct(m.Best) + " to " + Pct(m.Yours) + ".";
            else if (m.Mark == "!!") t = "Brilliant: " + Pct(m.Yours) + ", where the bot found nothing better than " + Pct(m.BestOption?.Win ?? m.Best) + ".";
            else t = "Great: the only good play. " + Pct(m.Yours) + ", and no other idea comes near.";
            if (m.Checked) t += " The difference is " + Math.Round(100 * m.Gap) + " points, give or take " + Math.Round(200 * m.GapError) + ".";
            if (m.Why != "") t += "\n" + m.Why;
            if (m.Then == "missed") t += "\nThe enemy did not profit from it: by your next turn your chance was back.";
            else if (m.Then == "paid") t += "\nThe enemy profited: your chance had not come back by your next turn.";
            var luck = new List<string>();
            if (m.Drawn != "" && Math.Abs(m.DrawLuck) >= 0.005) luck.Add("drawing " + m.Drawn + " " + Points(m.DrawLuck));
            if (Math.Abs(m.PlayLuck) >= 0.005) luck.Add("the dice and cards of the play " + Points(m.PlayLuck));
            if (Math.Abs(m.CameLuck) >= 0.005) luck.Add(m.CameBy + " as the enemy's turn ended " + Points(m.CameLuck));
            if (Math.Abs(m.EndedLuck) >= 0.005) luck.Add(m.EndedBy + " as your turn ended " + Points(m.EndedLuck));
            if (luck.Count > 0) t += "\n<color=#a8b5db>Luck, in points: " + string.Join(", ", luck) + "</color>";
            return t;
        }

        // A marked play: the choices and the reason.
        void Tell(Moment m)
        {
            var label = Label(momentBody, Reason(m), 17, TextAnchor.UpperLeft, Ink, 0, 0, MomentW - 44f, 1000);
            float text = Mathf.Min(220f, label.preferredHeight + 6f);
            Tall(28f + 40f + ChoiceH * Few(m).Count + 8f + text);
            Place(label.gameObject, 0, -Top + text / 2f, Wide, text);
            label.resizeTextForBestFit = true; label.resizeTextMinSize = 12; label.resizeTextMaxSize = 17;
            Title(Heading(m) + ": " + MarkName(m.Mark).ToUpperInvariant(), m.Mark);
            Rows(m);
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
            for (int i = 0; i < o.Plays.Count; i++)
            {
                var m = o.Plays[i];
                if (m.X >= 0) badges.Add(BoardBadge((i + 1).ToString(), new Color(0.13f, 0.45f, 0.95f), m.X, m.Y));
                if (m.AtY >= 0) badges.Add(BoardBadge((i + 1).ToString(), new Color(0.85f, 0.2f, 0.5f), m.AtX >= 0 ? m.AtX : 4.5f, m.AtY));
            }
            // Two on one cell stand side by side.
            for (int i = 0; i < badges.Count; i++)
            {
                int before = 0;
                for (int k = 0; k < i; k++) if (badges[k].name == badges[i].name) before++;
                badges[i].transform.GetChild(0).localPosition = new Vector3(before * 34f, 0, 0);
            }
            PlaceBadges();
        }

        GameObject BoardBadge(string text, Color color, float x, float y)
        {
            var go = Node(x.ToString(CultureInfo.InvariantCulture) + ";" + y.ToString(CultureInfo.InvariantCulture), canvasRoot.transform);
            Place(go, 0, 0, 10, 10);
            Badge(go.transform, text, color, 0, 0, 40f);
            return go;
        }

        void PlaceBadges() { foreach (var b in badges) PlaceBadge(b); }

        static void PlaceBadge(GameObject b)
        {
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

        // The mark of a play that was just shown, where it was played.
        void MarkBoard(Moment m)
        {
            if (m != boardMarkOf)
            {
                boardMarkOf = m;
                if (boardMark != null) Destroy(boardMark);
                boardMark = null;
                var play = m?.YourOption?.Plays.LastOrDefault(x => x.X >= 0 || x.AtX >= 0);
                if (play != null) boardMark = BoardBadge(m.Mark, MarkColor(m.Mark), play.X >= 0 ? play.X : play.AtX, play.X >= 0 ? play.Y : play.AtY);
            }
            if (boardMark != null) PlaceBadge(boardMark);
        }

        // ---- on the way to a moment --------------------------------------------------------

        void ShowCover(bool on)
        {
            if (on && cover == null)
            {
                EnsureCanvas();
                if (!looked) return;
                cover = Node("On the way", canvasRoot.transform);
                Stretch(cover);
                cover.AddComponent<Image>().color = new Color(0.03f, 0.05f, 0.14f, 0.93f);
                Label(cover.transform, GoingToWatch ? "OPENING THE REPLAY" : "GOING TO TURN " + goingTo, 44, TextAnchor.MiddleCenter, titleColor, 0, 40, 900, 70, title: true);
                coverAt = Label(cover.transform, "", 24, TextAnchor.MiddleCenter, Ink, 0, -20, 900, 40);
                coverStop = Btn(cover.transform, "STOP HERE", 0, -90, 180, 46, () => { asked = null; Replayer.TogglePause(); }, 19).GetComponentInParent<Button>().gameObject;
            }
            else if (!on && cover != null) { Destroy(cover); cover = null; }
            if (cover != null)
            {
                cover.transform.SetAsLastSibling();
                bool there = Replayer.Active && Replayer.Jumping;
                coverAt.text = there ? "Now at turn " + Math.Max(Replayer.Turn, 0) : GoingToWatch ? "" : "The replay starts again";
                if (coverStop.activeSelf != there) coverStop.SetActive(there);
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
