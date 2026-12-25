// The KrosPlus settings, opened from the game's own menu (the gear at the top right): a KROSPLUS
// item under SETTINGS, a copy of that button, opens a window built like the match history, from
// the game's popup parts: its frame, fonts and blue and pink buttons. One row per feature, with
// an ON or OFF button; a click switches the feature and saves KrosPlus.json at once.

using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace KrosPlus
{
    public partial class ReplayUI
    {
        GameObject menuItem, settings;
        RectTransform settingsRows;
        float nextMenuCheck;

        // ---- the item in the game's menu --------------------------------------------------

        // The game's menu (GameMenuUI) lives in the top bar, made once for the whole session; its
        // buttons sit in a vertical layout that grows with them. The game only switches its own
        // buttons on and off by state (menu, match, tutorial), so the copy shows everywhere.
        void EnsureMenuItem()
        {
            if (menuItem != null || Time.unscaledTime < nextMenuCheck) return;
            nextMenuCheck = Time.unscaledTime + 1f;
            var top = UICreator.Instance != null ? UICreator.Instance.TopUI : null;
            var menu = top != null ? top.GameMenu : null;
            var options = menu != null ? typeof(GameMenuUI).GetField("m_optionButton", Field)?.GetValue(menu) as Button : null;
            if (options == null) return;
            gameMenu = menu;

            menuItem = Copy(options.gameObject, options.transform.parent);
            menuItem.name = "KrosPlus settings";
            menuItem.transform.SetSiblingIndex(options.transform.GetSiblingIndex() + 1);
            foreach (var t in menuItem.GetComponentsInChildren<Text>(true)) t.text = "KROSPLUS";
            var button = menuItem.GetComponent<Button>();
            button.onClick.AddListener(() => { CloseGameMenu(); OpenSettings(); });
            button.interactable = true;
            Debug.Log("[KrosPlus] settings item added to the game menu");
        }

        void CloseGameMenu()
        {
            try { typeof(GameMenuUI).GetProperty("IsOpen", Field)?.SetValue(gameMenu, false); }
            catch (Exception e) { Debug.LogWarning("[KrosPlus] game menu: " + e.Message); }
        }

        // ---- the window --------------------------------------------------------------------

        void OpenSettings()
        {
            nextLook = 0f;
            EnsureLook();
            EnsureCanvas();
            if (settings == null) MakeSettings();
            settings.SetActive(true);
            FillSettings();
        }

        void CloseSettings() { if (settings != null) settings.SetActive(false); }

        const float RowH = 88f, RowW = 1060f;

        void MakeSettings()
        {
            settings = Node("Settings", canvasRoot.transform);
            Stretch(settings);
            var dim = settings.AddComponent<Image>();
            dim.color = dimSource != null ? dimSource.color : new Color(0f, 0f, 0.05f, 0.72f);
            if (dim.color.a < 0.4f) dim.color = new Color(dim.color.r, dim.color.g, dim.color.b, 0.6f);
            var dimButton = settings.AddComponent<Button>();
            dimButton.transition = Selectable.Transition.None;
            dimButton.onClick.AddListener(CloseSettings);

            float rowsH = Settings.All.Count * RowH;
            float h = rowsH + 250f;
            var panel = Node("Panel", settings.transform);
            Place(panel, 0, 0, 1160, h);
            Frame(panel);
            panel.AddComponent<Button>().transition = Selectable.Transition.None;   // clicks on the panel stay on it

            Label(panel.transform, "KROSPLUS", 52, TextAnchor.MiddleCenter, titleColor, 0, h / 2f - 65f, 900, 70, title: true);
            var rows = Node("Rows", panel.transform);
            Place(rows, 0, h / 2f - 115f - rowsH / 2f, RowW, rowsH);
            settingsRows = rows.GetComponent<RectTransform>();
            Label(panel.transform, "Kept for your next games too. The krosplus installer switches the same features.", 18,
                  TextAnchor.MiddleCenter, new Color(0.6f, 0.64f, 0.78f), 0, -h / 2f + 112f, RowW, 28);
            Btn(panel.transform, "CLOSE", 0, -h / 2f + 58f, 200, 58, CloseSettings, 26, pink: true);
        }

        void FillSettings()
        {
            foreach (Transform t in settingsRows) Destroy(t.gameObject);
            for (int i = 0; i < Settings.All.Count; i++) MakeRow(Settings.All[i], i);
        }

        // A row like the game's options: the name on the left, the switch on the right, a light
        // background under the pointer.
        void MakeRow(Feature f, int i)
        {
            var row = Node("Row " + f.Key, settingsRows);
            var rt = row.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(RowW, RowH - 6f); rt.anchoredPosition = new Vector2(0, -i * RowH);
            var bg = row.AddComponent<Image>();
            row.AddComponent<Hover>().Image = bg;

            var white = new Color(0.95f, 0.96f, 1f);
            // The name, and below it the help on up to two lines.
            Label(row.transform, f.Title.ToUpperInvariant(), 28, TextAnchor.LowerLeft, white, -90, 21, RowW - 220, 34, title: true);
            Label(row.transform, f.Help, 19, TextAnchor.UpperLeft, new Color(0.7f, 0.76f, 0.94f), -90, -20, RowW - 220, 48)
                .verticalOverflow = VerticalWrapMode.Overflow;
            Switch(row.transform, f);
        }

        // ON is the game's blue button, OFF its pink one; a click rebuilds it with the other.
        void Switch(Transform row, Feature f)
        {
            var old = row.Find("KrosPlus ON") ?? row.Find("KrosPlus OFF");
            if (old != null) Destroy(old.gameObject);
            Btn(row, f.On ? "ON" : "OFF", RowW / 2f - 90f, 0, 140, 54, () =>
            {
                f.On = !f.On;
                Settings.Save();
                Debug.Log("[KrosPlus] settings: " + f.Key + "=" + f.On);
                Switch(row, f);
            }, 24, pink: !f.On);
        }

        // While a KrosPlus window is open, Esc closes it and nothing else: the game's shortcuts go
        // to the newest handler first, and one that answers true keeps the key (the game's own
        // dropdowns do the same), so the game's menu does not open behind the window.
        bool escapeClaimed;

        void ClaimEscape(bool open)
        {
            if (open == escapeClaimed) return;
            if (open) ShortcutManager.Register(Shortcut.Cancel, OnEscape);
            else ShortcutManager.Unregister(Shortcut.Cancel, OnEscape);
            escapeClaimed = open;
        }

        bool OnEscape(Shortcut _)
        {
            if (settings != null && settings.activeSelf) CloseSettings();
            else if (confirm != null) CloseConfirm();
            else if (EscapeFilters()) { }
            else if (table != null) table.SetActive(false);
            return true;
        }

        // OptionProperty's colours: no background, and a light blue one under the pointer.
        class Hover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            static readonly Color Off = new Color32(84, 104, 255, 0), On = new Color32(84, 104, 255, 38);
            public Image Image;
            void Start() { Image.color = Off; }
            void OnDisable() { if (Image != null) Image.color = Off; }
            public void OnPointerEnter(PointerEventData e) { Image.color = On; }
            public void OnPointerExit(PointerEventData e) { Image.color = Off; }
        }
    }
}
