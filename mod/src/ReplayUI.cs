// The replay UI, built from the game's own parts so it looks like the rest of the game:
//
//  * a round-arrow button in the top bar, beside the game's settings button (a copy of it), shown
//    in the main menu;
//  * the match history table, framed like the game's menus, with Decks (MatchDecks.cs) and Replay
//    buttons on each match;
//  * during a replay, its controls and the match review (ReviewUI.cs);
//  * at the end of a match, its numbers and a button to replay it (MatchEnd.cs);
//  * the KrosPlus settings, from an item in the game's own menu (SettingsUI.cs).
//
// Copies keep the game's look (sprites, fonts, colours, hover and click animations) but lose the
// game's scripts, so they do nothing but what KrosPlus asks.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Assets.Code.Game.Main;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace KrosPlus
{
    public partial class ReplayUI : MonoBehaviour
    {
        static readonly BindingFlags Field = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        GameObject topButton, canvasRoot, table;
        RectTransform rowsContent;
        Text footer, message;
        GameMenuUI gameMenu;
        Font font;
        Sprite iconSprite;
        bool looked;
        float nextLook;

        // ---- every frame -------------------------------------------------------------------

        void Update()
        {
            try
            {
                EnsureMenuItem();
                UpdateVersus();
                historyFilters.Update();
                UpdateMatchDecks();
                UpdateBrowser();
                UpdateDeckView();
                var state = MainStateMachine.Instance != null ? MainStateMachine.Instance.CurrentState : null;
                bool inMenu = state is MainMenuState && !Replayer.Active && Settings.MatchHistory;
                if (inMenu || Replayer.Active) EnsureLook();

                if (inMenu && topButton == null) MakeTopButton();
                if (topButton != null && topButton.activeSelf != inMenu) topButton.SetActive(inMenu);
                if (!inMenu && table != null && table.activeSelf) CloseTable();

                bool showBar = Replayer.Active && OmgMain.FrontGameUI != null;
                UpdateReview(showBar);
                UpdateMatchEnd();

                ClaimEscape((settings != null && settings.activeSelf) || (table != null && table.activeSelf) || (browser != null && browser.activeSelf) || deckView != null);
                if (Replayer.Active && Input.GetKeyDown(KeyCode.Space)) Replayer.TogglePause();
            }
            catch (Exception e)
            {
                if (Time.unscaledTime > nextLook) { nextLook = Time.unscaledTime + 10f; Debug.LogWarning("[KrosPlus] replay ui: " + e); }
            }
        }

        // ---- the game's look ---------------------------------------------------------------

        // Parts of the game's own confirmation popup (PopupInfoUI): its framed window, its blue
        // and pink buttons and its fonts. The prefab is loaded from the game's resources, as the
        // game does, and only copied.
        Image frame, dimSource;
        Button blueButton, pinkButton;
        Font titleFont, bodyFont;
        Color titleColor = Color.white;

        void EnsureLook()
        {
            if (looked || Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + 1f;
            var top = UICreator.Instance != null ? UICreator.Instance.TopUI : null;
            if (top == null) return;
            gameMenu = top.GameMenu;

            PopupInfoUI popup = null;
            try { popup = ResourcesLoader.LoadUIMenu<PopupInfoUI>(nameof(PopupInfoUI), true); } catch { }
            if (popup != null)
            {
                T F<T>(string name) where T : class => typeof(PopupInfoUI).GetField(name, Field)?.GetValue(popup) as T;
                frame = F<Image>("m_background");
                dimSource = F<Image>("m_blackBackground");
                blueButton = F<Button>("m_buttonYes") ?? F<Button>("m_buttonOk");
                pinkButton = F<Button>("m_buttonNo") ?? blueButton;
                var title = F<Text>("m_titleText");
                var body = F<Text>("m_descriptionText");
                if (title != null) { titleFont = title.font; titleColor = title.color; }
                if (body != null) bodyFont = body.font;
                if (described.Add("popup")) Debug.Log("[KrosPlus] popup " + Describe(popup.transform, 0));
            }
            var fallback = top.GetComponentsInChildren<Text>(true).Select(t => t.font).FirstOrDefault(f => f != null)
                           ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (titleFont == null) titleFont = fallback;
            if (bodyFont == null) bodyFont = titleFont;
            font = titleFont;
            iconSprite = Icons.Replay();
            Debug.Log("[KrosPlus] replay ui look: popup=" + (popup != null) + " frame=" + Name(frame) + " blue=" + (blueButton != null)
                      + " fonts=" + titleFont.name + "/" + bodyFont.name);
            looked = true;
        }

        static string Name(Image i) => i != null && i.sprite != null ? i.sprite.name : "-";

        // A window framed like the game's popup.
        Image Frame(GameObject go)
        {
            var img = go.AddComponent<Image>();
            if (frame != null)
            {
                img.sprite = frame.sprite; img.type = frame.type; img.material = frame.material; img.color = frame.color;
                img.pixelsPerUnitMultiplier = frame.pixelsPerUnitMultiplier; img.fillCenter = frame.fillCenter;
            }
            else { img.sprite = Icons.Panel(); img.type = Image.Type.Sliced; }
            return img;
        }

        // The game's scripts that only draw text, animate and play sounds: kept on copies. The
        // text (BetterText) stays and its translator goes, or it would write the game's word back.
        static readonly HashSet<string> keep = new HashSet<string> { "BetterText", "AudioEventUIButton", "AudioEventUISelectable", "Highlightable", "BlinkAlphaImage", "InputFieldExtended" };
        static readonly HashSet<string> described = new HashSet<string>();

        // A copy of a game object without the game's other scripts, its click handlers switched off.
        internal static GameObject Copy(GameObject source, Transform parent)
        {
            var go = Instantiate(source, parent, false);
            var removed = new List<string>();
            // Last first: a script goes before the one it requires.
            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true).Reverse())
            {
                var type = mb.GetType();
                if ((type.Namespace ?? "").StartsWith("UnityEngine", StringComparison.Ordinal) || keep.Contains(type.Name)) continue;
                removed.Add(type.Name);
                DestroyImmediate(mb);
            }
            foreach (var b in go.GetComponentsInChildren<Button>(true))
                for (int i = 0; i < b.onClick.GetPersistentEventCount(); i++)
                    b.onClick.SetPersistentListenerState(i, UnityEngine.Events.UnityEventCallState.Off);
            if (described.Add(source.name)) Debug.Log("[KrosPlus] copied " + Describe(go.transform, 0) + " removed: " + string.Join(",", removed));
            go.SetActive(true);
            return go;
        }

        static string Describe(Transform t, int depth)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append('\n').Append(new string(' ', depth * 2)).Append(t.name).Append(t.gameObject.activeSelf ? "" : " (off)").Append(" [");
            foreach (var c in t.GetComponents<Component>())
            {
                if (c == null || c is Transform) continue;
                sb.Append(c.GetType().Name);
                if (c is Image img) sb.Append('(').Append(img.sprite != null ? img.sprite.name : "").Append(' ').Append(img.type).Append(' ').Append(ColorUtility.ToHtmlStringRGBA(img.color))
                                      .Append(img.material != null && img.material.name != "Default UI Material" ? " mat=" + img.material.name : "").Append(')');
                if (c is Text tx) sb.Append("('").Append(tx.text).Append("' ").Append(tx.font != null ? tx.font.name : "").Append(' ').Append(tx.fontSize).Append(' ').Append(ColorUtility.ToHtmlStringRGBA(tx.color)).Append(')');
                sb.Append(' ');
            }
            sb.Append(']');
            var rt = t as RectTransform;
            if (rt != null) sb.Append(' ').Append(rt.rect.width.ToString("0")).Append('x').Append(rt.rect.height.ToString("0"));
            if (depth < 5) foreach (Transform ch in t) sb.Append(Describe(ch, depth + 1));
            return sb.ToString();
        }

        // ---- the top bar button ------------------------------------------------------------

        void MakeTopButton()
        {
            if (!looked) return;
            var top = UICreator.Instance.TopUI;
            var source = typeof(TopUI).GetField("m_gameMenuButton", Field)?.GetValue(top) as Button;
            if (source == null) return;
            topButton = Copy(source.gameObject, source.transform.parent);
            topButton.name = "KrosPlus replays";
            topButton.transform.SetSiblingIndex(source.transform.GetSiblingIndex());
            var button = topButton.GetComponent<Button>();
            button.onClick.AddListener(OpenTable);
            button.interactable = true;
            // The gear is the picture called Picto; the other pictures are the button itself.
            var picto = topButton.GetComponentsInChildren<Image>(true).FirstOrDefault(i => i.name == "Picto")
                        ?? topButton.GetComponentsInChildren<Image>(true).Where(i => i.sprite != null).OrderBy(i => i.rectTransform.rect.width).FirstOrDefault();
            if (picto != null) { picto.sprite = iconSprite; picto.preserveAspect = true; }
            Debug.Log("[KrosPlus] replay button added");
        }

        // ---- the history table -------------------------------------------------------------

        void EnsureCanvas()
        {
            if (canvasRoot != null) return;
            canvasRoot = new GameObject("KrosPlus UI", typeof(RectTransform));
            DontDestroyOnLoad(canvasRoot);
            var canvas = canvasRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 400;
            var scaler = canvasRoot.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1f;
            canvasRoot.AddComponent<GraphicRaycaster>();
        }

        // One saved match as the table shows it.
        sealed class Entry
        {
            public object[] Row;
            public string Mine, Theirs, Result, Mode, Opponent;
        }

        readonly FilterBar historyFilters = new FilterBar
        {
            Hint = "Opponent name", SearchIn = e => ((Entry)e).Opponent,
            Filters = new List<Filter>
            {
                new Filter { Title = "MY GOD", All = "All gods", Of = e => ((Entry)e).Mine, Gods = true },
                new Filter { Title = "THEIR GOD", All = "All gods", Of = e => ((Entry)e).Theirs, Gods = true },
                new Filter { Title = "RESULT", All = "All results", Of = e => ((Entry)e).Result, Shown = v => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(v.ToLowerInvariant()) },
                new Filter { Title = "MODE", All = "All modes", Of = e => ((Entry)e).Mode },
            },
        };

        void OpenTable()
        {
            EnsureCanvas();
            if (table == null) MakeTable();
            CloseMatchDecks();
            CloseConfirm();
            historyFilters.UI = this;
            historyFilters.Changed = () => Fill(fromTop: true);
            historyFilters.CloseList();
            table.SetActive(true);
            Fill();
            StartCoroutine(historyFilters.Load(table));
        }

        void MakeTable()
        {
            var panel = Window("History", 1320, 880, CloseTable, out table);

            Label(panel.transform, "MATCH HISTORY", 52, TextAnchor.MiddleCenter, titleColor, 0, 375, 900, 70, title: true);
            Btn(panel.transform, "CLOSE", 0, -385, 200, 58, CloseTable, 26, pink: true);

            var cols = Columns();
            var header = Node("Header", panel.transform);
            Place(header, 0, 243, 1240, 40);
            foreach (var c in cols) Label(header.transform, c.Title, 24, c.Align, new Color(0.55f, 0.75f, 1f), c.X, 0, c.W, 40, title: true);

            rowsContent = ScrollList(panel.transform);

            message = Label(panel.transform, "", 26, TextAnchor.MiddleCenter, new Color(1f, 0.42f, 0.5f), 0, -52, 1100, 60);
            footer = Label(panel.transform, "", 16, TextAnchor.MiddleCenter, new Color(0.6f, 0.64f, 0.78f), 0, -337, 1240, 30);
        }

        struct Col { public string Title; public float X, W; public TextAnchor Align; }

        static List<Col> Columns()
        {
            var list = new List<Col>();
            float x = -620f;
            void Add(string t, float w, TextAnchor a = TextAnchor.MiddleLeft) { list.Add(new Col { Title = t, X = x + w / 2f, W = w, Align = a }); x += w; }
            Add("DATE", 160); Add("MODE", 150); Add("YOU", 115); Add("OPPONENT", 240); Add("RESULT", 140, TextAnchor.MiddleCenter);
            Add("TURNS", 75, TextAnchor.MiddleCenter); Add("LENGTH", 80, TextAnchor.MiddleCenter); Add("", 280, TextAnchor.MiddleCenter);
            return list;
        }

        const int MaxRows = 300;

        void Fill(bool fromTop = false)
        {
            foreach (Transform t in rowsContent) Destroy(t.gameObject);
            message.text = Replayer.Error ?? "";
            var all = new List<Entry>();
            try
            {
                using (var db = HistoryDb.Open(readOnly: true))
                    if (db != null && Convert.ToInt64(db.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='matches'")) > 0)
                    {
                        foreach (var r in db.Query(@"SELECT id, started_at, game_type, my_god, opponent_god, opponent_name, opponent_is_ai,
                                          result, turns, duration_s, replayable, watched FROM matches ORDER BY started_at DESC, id DESC"))
                            all.Add(new Entry
                            {
                                Row = r, Mine = r[3] as string, Theirs = r[4] as string, Result = ResultText(r[7] as string),
                                Mode = Mode(r[2] as string, Convert.ToInt64(r[11] ?? 0L) == 1),
                                Opponent = Nick(r[5] as string, Convert.ToInt64(r[6] ?? 0L) == 1),
                            });
                    }
            }
            catch (Exception e) { message.text = "The match history could not be read."; Debug.LogWarning("[KrosPlus] history read: " + e.Message); }

            historyFilters.Fill(all);
            var found = all.Where(historyFilters.Passes).ToList();
            var rows = found.Take(MaxRows).ToList();
            if (rows.Count == 0 && string.IsNullOrEmpty(message.text))
                message.text = all.Count == 0 ? "No history yet. Play a match first." : "No match fits these filters.";
            footer.text = Summary(found, all.Count) + (found.Count > MaxRows ? " · the newest " + MaxRows + " are listed" : "") + " · " + ShortPath(HistoryDb.FilePath);

            var cols = Columns();
            const float rowH = 58f;
            rowsContent.sizeDelta = new Vector2(0, rows.Count * rowH);
            if (fromTop) rowsContent.anchoredPosition = Vector2.zero;
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i].Row;
                var row = Row(rowsContent, i, rowH);

                long id = (long)r[0];
                string result = r[7] as string;
                bool ai = Convert.ToInt64(r[6] ?? 0L) == 1;
                bool replayable = Convert.ToInt64(r[10] ?? 0L) == 1 && result != null;
                string opp = rows[i].Opponent;
                var white = new Color(0.95f, 0.96f, 1f);
                var cells = new[]
                {
                    When(r[1] as string), rows[i].Mode, (r[3] as string) ?? "?",
                    ((r[4] as string) ?? "?") + "  <color=#9aa6c8>" + opp + "</color>", ResultText(result),
                    r[8] == null ? "–" : Convert.ToString(r[8], CultureInfo.InvariantCulture), Length(r[9]),
                };
                for (int c = 0; c < cells.Length; c++)
                    Label(row.transform, cells[c], c == 4 ? 26 : 21, cols[c].Align, c == 4 ? ResultColor(result) : white, cols[c].X, 0, cols[c].W - 10, rowH, title: c == 4);
                var entry = rows[i];
                Btn(row.transform, "DECKS", cols[7].X - 82f, 0, 100, 46, () => OpenMatchDecks(entry, MatchPage.Theirs), 19);
                if (replayable) Btn(row.transform, "REPLAY", cols[7].X + 28f, 0, 108, 46, () => Watch(id), 19);
                string what = cells[0] + " · " + cells[1] + " · " + cells[2] + " vs " + ((r[4] as string) ?? "?");
                IconBtn(row.transform, Icons.Bin(), cols[7].X + 112f, 0, 48, 46, () => ConfirmDelete(id, what));
            }
        }

        // "84 of 136 matches · 45 wins, 39 losses (54%)"
        static string Summary(List<Entry> shown, int total)
        {
            int wins = shown.Count(e => (e.Row[7] as string) == "win"), losses = shown.Count(e => (e.Row[7] as string) == "lose");
            string text = (shown.Count == total ? "" : shown.Count + " of ") + total + (total == 1 ? " match" : " matches");
            if (wins + losses == 0) return text;
            return text + " · " + wins + (wins == 1 ? " win, " : " wins, ") + losses + (losses == 1 ? " loss (" : " losses (")
                   + Mathf.RoundToInt(100f * wins / (wins + losses)) + "%)";
        }

        static string ShortPath(string path)
        {
            var home = Environment.GetEnvironmentVariable("HOME");
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (Application.platform == RuntimePlatform.WindowsPlayer && !string.IsNullOrEmpty(appData) && path.StartsWith(appData, StringComparison.OrdinalIgnoreCase))
                return "%APPDATA%" + path.Substring(appData.Length);
            if (!string.IsNullOrEmpty(home) && path.StartsWith(home, StringComparison.Ordinal)) return "~" + path.Substring(home.Length);
            return path;
        }

        // ---- asking first -------------------------------------------------------------------

        GameObject confirm;

        // Asks before something that cannot be undone, in a window like the game's confirmation
        // popup, over the open one. (The game's own popup would open under KrosPlus' window.)
        // The pink button is the one that leaves, or the one that destroys something.
        void Ask(GameObject over, string title, string body, string yes, Action go, bool destroys = false)
        {
            CloseConfirm();
            confirm = Node("Confirm", over.transform);
            Stretch(confirm);
            confirm.AddComponent<Image>().color = new Color(0f, 0f, 0.05f, 0.55f);
            var blocker = confirm.AddComponent<Button>();
            blocker.transition = Selectable.Transition.None;
            blocker.onClick.AddListener(CloseConfirm);

            var panel = Node("Panel", confirm.transform);
            Place(panel, 0, 0, 780, 360);
            Frame(panel);
            panel.AddComponent<Button>().transition = Selectable.Transition.None;
            Label(panel.transform, title, 44, TextAnchor.MiddleCenter, titleColor, 0, 110, 700, 60, title: true);
            Label(panel.transform, body, 24,
                  TextAnchor.MiddleCenter, new Color(0.95f, 0.96f, 1f), 0, 15, 700, 100);
            Btn(panel.transform, yes, -120, -110, 200, 58, () => { CloseConfirm(); go(); }, 26, pink: destroys);
            Btn(panel.transform, "CANCEL", 120, -110, 200, 58, CloseConfirm, 26, pink: !destroys);
        }

        void CloseConfirm() { if (confirm != null) { Destroy(confirm); confirm = null; } }

        // ---- deleting a match ---------------------------------------------------------------

        void ConfirmDelete(long id, string what) =>
            Ask(table, "DELETE THIS MATCH?", what + "\n<color=#9aa6c8>Its replay goes with it. This cannot be undone.</color>", "DELETE", () => Delete(id), destroys: true);

        // The match row, its saved messages and its events, in one transaction.
        void Delete(long id)
        {
            try
            {
                using (var db = HistoryDb.Open())
                {
                    db.Exec("BEGIN");
                    try
                    {
                        db.Run("DELETE FROM events WHERE match_id = ?", id);
                        db.Run("DELETE FROM messages WHERE match_id = ?", id);
                        db.Run("DELETE FROM reviews WHERE match_id = ?", id);
                        db.Run("DELETE FROM matches WHERE id = ?", id);
                        db.Exec("COMMIT");
                    }
                    catch { db.Exec("ROLLBACK"); throw; }
                }
                Debug.Log("[KrosPlus] deleted match " + id);
                Fill();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[KrosPlus] delete match " + id + ": " + e.Message);
                Fill();
                message.text = "The match could not be deleted.";
            }
        }

        // A button with a picture instead of a word: a copy of the game popup's button.
        Image IconBtn(Transform parent, Sprite icon, float x, float y, float w, float h, Action onClick, bool pink = true)
        {
            var text = Btn(parent, "", x, y, w, h, onClick, 10, pink);
            var img = Node("Icon", text.transform.parent).AddComponent<Image>();
            img.sprite = icon; img.preserveAspect = true; img.raycastTarget = false;
            Place(img.gameObject, 0, 1, h - 14f, h - 14f);
            return img;
        }

        void Watch(long id)
        {
            if (Replayer.Start(id)) CloseTable();
            else message.text = Replayer.Error ?? "The replay could not start.";
        }

        static string Nick(string full, bool ai)
        {
            if (ai) return "AI";
            if (string.IsNullOrEmpty(full)) return "";
            int hash = full.IndexOf('#');
            return hash > 0 ? full.Substring(0, hash) : full;
        }

        static string When(string iso)
        {
            if (DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t))
            {
                var local = t.ToLocalTime();
                return local.Date == DateTime.Now.Date ? "Today " + local.ToString("HH:mm") : local.ToString("dd MMM HH:mm", CultureInfo.InvariantCulture);
            }
            return iso ?? "";
        }

        static string Mode(string type, bool watched)
        {
            string m;
            switch (type)
            {
                case null: m = "?"; break;
                case "VersusIa": m = "Training"; break;
                case "RandomRanked": case "RandomRankedVsHiddenAi": m = "Ranked"; break;
                case "RandomUnranked": case "RandomUnrankedVsHiddenAi": m = "Casual"; break;
                case "DungeonRoom": m = "Dungeon"; break;
                default:
                    m = type.StartsWith("Unlock", StringComparison.Ordinal) ? "God unlock"
                      : type.StartsWith("Tutorial", StringComparison.Ordinal) ? "Tutorial" : type;
                    break;
            }
            return watched ? m + " (watched)" : m;
        }

        static string ResultText(string r) =>
            r == "win" ? "VICTORY" : r == "lose" ? "DEFEAT" : r == "draw" ? "DRAW" : r == "cancelled" ? "CANCELLED" : "UNFINISHED";

        static Color ResultColor(string r) =>
            r == "win" ? new Color(0.55f, 0.95f, 0.45f) : r == "lose" ? new Color(1f, 0.45f, 0.42f) : new Color(0.75f, 0.78f, 0.85f);

        static string Length(object secs)
        {
            if (secs == null) return "–";
            var s = (int)Convert.ToDouble(secs, CultureInfo.InvariantCulture);
            return (s / 60) + ":" + (s % 60).ToString("00");
        }

        // The same as the game menu's "Stop watching".
        void Leave()
        {
            var stop = gameMenu != null ? gameMenu.OnStopWatching : null;
            if (stop != null) stop();
            else { Replayer.Finish(); MainStateMachine.Instance.Goto<MainMenuState>(); }
        }

        // ---- building blocks ---------------------------------------------------------------

        // A window over the whole screen, framed like the game's popup. A click outside closes it.
        GameObject Window(string name, float w, float h, Action close, out GameObject window)
        {
            window = Node(name, canvasRoot.transform);
            Stretch(window);
            var dim = window.AddComponent<Image>();
            dim.color = dimSource != null ? dimSource.color : new Color(0f, 0f, 0.05f, 0.72f);
            if (dim.color.a < 0.4f) dim.color = new Color(dim.color.r, dim.color.g, dim.color.b, 0.6f);
            var dimButton = window.AddComponent<Button>();
            dimButton.transition = Selectable.Transition.None;
            dimButton.onClick.AddListener(() => close());

            var panel = Node("Panel", window.transform);
            Place(panel, 0, 0, w, h);
            Frame(panel);
            panel.AddComponent<Button>().transition = Selectable.Transition.None;   // clicks on the panel stay on it
            return panel;
        }

        // The scrolling area of a list window; returns the content the rows go in.
        static RectTransform ScrollList(Transform panel, float y = -52f, float x = 0f, float w = 1240f, float h = 540f)
        {
            var view = Node("View", panel);
            Place(view, x, y, w, h);
            view.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.3f);
            view.AddComponent<RectMask2D>();
            var content = Node("Rows", view.transform).GetComponent<RectTransform>();
            content.anchorMin = new Vector2(0, 1); content.anchorMax = new Vector2(1, 1); content.pivot = new Vector2(0.5f, 1);
            content.anchoredPosition = Vector2.zero; content.sizeDelta = Vector2.zero;
            var scroll = view.AddComponent<ScrollRect>();
            scroll.content = content; scroll.horizontal = false; scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40f; scroll.viewport = view.GetComponent<RectTransform>();
            return content;
        }

        // A row of a list window.
        static GameObject Row(RectTransform content, int i, float height)
        {
            var row = Node("Row", content);
            var rt = row.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 1);
            rt.sizeDelta = new Vector2(1240, height); rt.anchoredPosition = new Vector2(0, -i * height);
            row.AddComponent<Image>().color = i % 2 == 0 ? new Color(1f, 1f, 1f, 0.05f) : new Color(1f, 1f, 1f, 0f);
            return row;
        }

        static GameObject Node(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go;
        }

        static void Stretch(GameObject go)
        {
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        static void Place(GameObject go, float x, float y, float w, float h)
        {
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(w, h); rt.anchoredPosition = new Vector2(x, y);
        }

        Text Label(Transform parent, string s, int size, TextAnchor align, Color color, float x, float y, float w, float h, bool outline = false, bool title = false)
        {
            var go = Node("Text", parent);
            Place(go, x, y, w, h);
            var t = go.AddComponent<Text>();
            t.font = title ? titleFont : bodyFont; t.fontSize = size; t.alignment = align; t.color = color; t.text = s;
            t.supportRichText = true; t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Truncate;
            if (outline) { var o = go.AddComponent<Outline>(); o.effectColor = new Color(0.05f, 0.08f, 0.25f, 0.9f); o.effectDistance = new Vector2(2, -2); }
            return t;
        }

        // A button: a copy of the game popup's blue (or pink) button.
        Text Btn(Transform parent, string label, float x, float y, float w, float h, Action onClick, int size, bool pink = false)
        {
            GameObject go;
            Text text;
            var template = pink ? pinkButton : blueButton;
            if (template != null)
            {
                go = Copy(template.gameObject, parent);
                foreach (var le in go.GetComponents<LayoutElement>()) Destroy(le);
                text = go.GetComponentsInChildren<Text>(true).OrderByDescending(t => t.rectTransform.rect.width).FirstOrDefault();
                foreach (var extra in go.GetComponentsInChildren<Text>(true)) if (extra != text) extra.gameObject.SetActive(false);
            }
            else
            {
                go = Node("Button", parent);
                var img = go.AddComponent<Image>();
                img.sprite = Icons.Panel(); img.type = Image.Type.Sliced;
                go.AddComponent<Button>();
                text = null;
            }
            go.name = "KrosPlus " + label;
            Place(go, x, y, w, h);
            var b = go.GetComponent<Button>();
            b.onClick.AddListener(() => onClick());
            b.interactable = true;
            // Not selected by a click: it would stay lit, and Space, the pause key, would press it again.
            b.navigation = new Navigation { mode = Navigation.Mode.None };
            // A paused replay stops the game's time, and the light of a button with it.
            foreach (var a in go.GetComponentsInChildren<Animator>(true)) a.updateMode = AnimatorUpdateMode.UnscaledTime;
            if (text == null) text = Label(go.transform, label, size, TextAnchor.MiddleCenter, Color.white, 0, 0, w, h, title: true);
            else
            {
                text.text = label; text.fontSize = size; text.resizeTextForBestFit = false; text.alignment = TextAnchor.MiddleCenter;
                text.horizontalOverflow = HorizontalWrapMode.Overflow; text.verticalOverflow = VerticalWrapMode.Overflow;
                var trt = text.rectTransform; trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one; trt.offsetMin = trt.offsetMax = Vector2.zero;
            }
            return text;
        }
    }

    // Pictures KrosPlus draws itself, in the game's icon style: white with a dark blue edge.
    static class Icons
    {
        static Sprite replay, bin, star, panel, dot;

        /// A plain white circle, to be tinted.
        public static Sprite Dot()
        {
            if (dot != null) return dot;
            const int N = 64;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var px = new Color[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                    px[y * N + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(31.5f - new Vector2(x + 0.5f - N / 2f, y + 0.5f - N / 2f).magnitude));
            tex.SetPixels(px);
            tex.Apply();
            return dot = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
        }

        public static Sprite Replay() => replay != null ? replay : replay = Draw(Shape);

        public static Sprite Star() => star != null ? star : star = Draw(StarShape);

        public static Sprite Bin() => bin != null ? bin : bin = Draw(BinShape);

        static readonly Dictionary<string, Sprite> others = new Dictionary<string, Sprite>();
        static Sprite Kept(string name, Func<Vector2, float> shape) => others.TryGetValue(name, out var s) && s != null ? s : others[name] = Draw(shape);

        public static Sprite Play() => Kept("play", p => Triangle(p, new Vector2(38, 24), new Vector2(38, 104), new Vector2(104, 64)) - 3f);
        public static Sprite Pause() => Kept("pause", p => Mathf.Min(Box(p, new Vector2(43, 64), new Vector2(12, 38), 4f), Box(p, new Vector2(85, 64), new Vector2(12, 38), 4f)));
        public static Sprite Cross() => Kept("cross", p => Mathf.Min(Line(p, new Vector2(32, 32), new Vector2(96, 96)), Line(p, new Vector2(32, 96), new Vector2(96, 32))) - 10f);
        public static Sprite Back() => Kept("back", p => Chevron(new Vector2(128 - p.x, p.y)));
        public static Sprite Next() => Kept("next", Chevron);
        public static Sprite Eye() => Kept("eye", EyeShape);
        public static Sprite EyeShut() => Kept("shut", p =>
        {
            float bar = Line(p, new Vector2(26, 24), new Vector2(102, 104));
            return Mathf.Min(Mathf.Max(EyeShape(p), 13f - bar), bar - 6f);
        });

        static float Chevron(Vector2 p) => Mathf.Min(Line(p, new Vector2(48, 28), new Vector2(84, 64)), Line(p, new Vector2(48, 100), new Vector2(84, 64))) - 10f;

        // The outline of an eye (where two circles meet) and its pupil.
        static float EyeShape(Vector2 p)
        {
            float lens = Mathf.Max((p - new Vector2(64, 24)).magnitude, (p - new Vector2(64, 104)).magnitude) - 67f;
            return Mathf.Min(Mathf.Abs(lens + 5f) - 5f, (p - new Vector2(64, 64)).magnitude - 13f);
        }

        static float Line(Vector2 p, Vector2 a, Vector2 b) => (p - a - (b - a) * Mathf.Clamp01(Vector2.Dot(p - a, b - a) / (b - a).sqrMagnitude)).magnitude;

        // White with a dark blue edge, from a distance function (negative inside).
        static Sprite Draw(Func<Vector2, float> shape)
        {
            const int N = 128;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var edge = new Color(0.07f, 0.2f, 0.45f);
            var px = new Color[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float d = shape(new Vector2(x + 0.5f, y + 0.5f));
                    float fill = Mathf.Clamp01(0.5f - d);
                    float outer = Mathf.Clamp01(0.5f - (d - 5f));
                    var c = Color.Lerp(edge, Color.white, fill);
                    c.a = outer;
                    px[y * N + x] = c;
                }
            tex.SetPixels(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
        }

        // A five-pointed star: folded onto one half point, then the distance to that point's edge.
        static float StarShape(Vector2 p)
        {
            p -= new Vector2(64, 60);
            const float outer = 56f, inner = 27f, step = Mathf.PI / 5f;
            float a = Mathf.Abs(Mathf.Repeat(Mathf.Atan2(p.x, p.y) + step, 2f * step) - step);
            var q = p.magnitude * new Vector2(Mathf.Sin(a), Mathf.Cos(a));
            Vector2 tip = new Vector2(0, outer), notch = inner * new Vector2(Mathf.Sin(step), Mathf.Cos(step)), edge = (notch - tip).normalized;
            return (q.x - tip.x) * -edge.y + (q.y - tip.y) * edge.x;
        }

        // A bin: lid with a handle, and a body with three slits.
        static float BinShape(Vector2 p)
        {
            float lid = Box(p, new Vector2(64, 92), new Vector2(34, 6), 3f);
            float handle = Box(p, new Vector2(64, 101), new Vector2(11, 6), 3f);
            // The body narrows a little towards the bottom.
            float t = Mathf.Clamp01((84f - p.y) / 60f);
            float body = Box(p, new Vector2(64, 54), new Vector2(27f - 4f * t, 30), 5f);
            float slits = Mathf.Min(Box(p, new Vector2(50, 54), new Vector2(2.5f, 19), 2f),
                          Mathf.Min(Box(p, new Vector2(64, 54), new Vector2(2.5f, 19), 2f), Box(p, new Vector2(78, 54), new Vector2(2.5f, 19), 2f)));
            return Mathf.Min(Mathf.Min(lid, handle), Mathf.Max(body, -slits));
        }

        // Distance to a rounded box (centre, half size, corner radius).
        static float Box(Vector2 p, Vector2 c, Vector2 half, float r)
        {
            var q = new Vector2(Mathf.Abs(p.x - c.x), Mathf.Abs(p.y - c.y)) - half + new Vector2(r, r);
            return new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - r;
        }

        // Distance to a circular arrow around a play triangle (negative inside).
        static float Shape(Vector2 p)
        {
            var c = new Vector2(64, 64);
            var q = p - c;
            const float r = 44f, w = 6.5f;
            float a = Mathf.Atan2(q.y, q.x) * Mathf.Rad2Deg;      // -180..180, 0 = right, 90 = up
            // The ring is open between 95° and 150° (upper left).
            float ring;
            if (a > 95f && a < 150f)
            {
                var e1 = c + Dir(95f) * r; var e2 = c + Dir(150f) * r;
                ring = Mathf.Min((p - e1).magnitude, (p - e2).magnitude) - w;
            }
            else ring = Mathf.Abs(q.magnitude - r) - w;
            // Counter-clockwise, like the game's history icon: the head ends the ring at 95°.
            var tip = c + Dir(95f) * r;
            var head = Triangle(p, tip + Dir(95f) * 17f, tip - Dir(95f) * 17f, tip + Dir(185f) * 19f);
            var play = Triangle(p, new Vector2(52, 44), new Vector2(52, 84), new Vector2(86, 64));
            return Mathf.Min(ring, Mathf.Min(head, play));
        }

        static Vector2 Dir(float deg) => new Vector2(Mathf.Cos(deg * Mathf.Deg2Rad), Mathf.Sin(deg * Mathf.Deg2Rad));

        static float Triangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float Seg(Vector2 x, Vector2 y)
            {
                var pa = p - x; var ba = y - x;
                float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Vector2.Dot(ba, ba));
                return (pa - ba * h).magnitude;
            }
            float d = Mathf.Min(Seg(a, b), Mathf.Min(Seg(b, c), Seg(c, a)));
            float s1 = Cross(b - a, p - a), s2 = Cross(c - b, p - b), s3 = Cross(a - c, p - c);
            bool inside = (s1 >= 0 && s2 >= 0 && s3 >= 0) || (s1 <= 0 && s2 <= 0 && s3 <= 0);
            return inside ? -d : d;
        }

        static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        // A dark blue rounded frame with a light edge, used when the game's own frame is not found.
        public static Sprite Panel()
        {
            if (panel != null) return panel;
            const int N = 64; const float R = 18f;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var px = new Color[N * N];
            var fill = new Color(0.07f, 0.09f, 0.22f, 0.97f);
            var rim = new Color(0.42f, 0.66f, 1f);
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float dx = Mathf.Max(R - (x + 0.5f), (x + 0.5f) - (N - R), 0f);
                    float dy = Mathf.Max(R - (y + 0.5f), (y + 0.5f) - (N - R), 0f);
                    float d = Mathf.Sqrt(dx * dx + dy * dy) - R;     // < 0 inside
                    float a = Mathf.Clamp01(0.5f - d);
                    var c = d > -3f ? rim : fill;
                    c.a *= a;
                    px[y * N + x] = c;
                }
            tex.SetPixels(px);
            tex.Apply();
            return panel = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(24, 24, 24, 24));
        }
    }
}
