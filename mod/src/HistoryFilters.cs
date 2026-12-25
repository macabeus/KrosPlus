// The filters of the match history: your god, the opponent's god, the result, the mode, and the
// opponent's name. They are the game's own: copies of the god dropdown and the search field of
// the card collection screen, taken from the bundle the game loads for that screen. KrosPlus only
// fills them. The choices are the values found in the history, so none leads to an empty table by
// itself; the filters stay as they were until the game closes.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using com.ankama.omg.bundle;
using com.ankama.omg.data;

namespace KrosPlus
{
    public partial class ReplayUI
    {
        // One saved match as the table shows it.
        sealed class Entry
        {
            public object[] Row;
            public string Mine, Theirs, Result, Mode, Opponent;
        }

        sealed class Filter
        {
            public string Title, All;                  // on the closed dropdown; the first line of its list
            public Func<Entry, string> Of;
            public bool Gods;                          // with the god's picture
            public Func<string, string> Shown = v => v;
            public string Value;                       // null: everything
            public Text Label, Placeholder;
            public GameObject List, TextItem, ImageItem;
        }

        readonly List<Filter> filters = new List<Filter>
        {
            new Filter { Title = "MY GOD", All = "All gods", Of = e => e.Mine, Gods = true },
            new Filter { Title = "THEIR GOD", All = "All gods", Of = e => e.Theirs, Gods = true },
            new Filter { Title = "RESULT", All = "All results", Of = e => e.Result, Shown = v => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(v.ToLowerInvariant()) },
            new Filter { Title = "MODE", All = "All modes", Of = e => e.Mode },
        };

        const string CollectionBundle = "ui/menus/cardcollectionui", CollectionPrefab = "CardCollectionUI.prefab";
        const float FilterScale = 0.72f, FilterW = 205f, FilterH = 72f, SearchW = 270f, SearchH = 70f, FilterGap = 10f;

        GameObject filterBar, blocker, resetButton;
        InputField search;
        Filter open;
        string searched = "";
        float searchDue, searchFocusedAt = -1f;
        bool filtersLoading;

        bool Filtering => searched.Length > 0 || filters.Any(f => f.Value != null);

        // ---- making them -------------------------------------------------------------------

        // The bundle stays loaded once asked for (KrosPlus keeps its count on it), so the game
        // closing its collection does not take the pictures away.
        IEnumerator LoadFilters()
        {
            if (filtersLoading) yield break;
            filtersLoading = true;
            var bundle = AssetBundleManager.LoadAssetBundle(CollectionBundle);
            while (bundle != null && !bundle.isDone) yield return null;
            var load = bundle != null ? AssetBundleManager.LoadAsset<GameObject>(CollectionBundle, CollectionPrefab) : null;
            while (load != null && !load.isDone) yield return null;
            try
            {
                var prefab = load?.GetAsset<GameObject>();
                var window = prefab != null ? prefab.GetComponentInChildren<CardCollectionWindowUI>(true) : null;
                T F<T>(string name) where T : Component => typeof(CardCollectionWindowUI).GetField(name, Field)?.GetValue(window) as T;
                var gods = window != null ? F<DropDownGod>("m_godDropDown") : null;
                var field = window != null ? F<SearchField>("m_researchField") : null;
                if (gods == null || field == null) Debug.LogWarning("[KrosPlus] history filters: the game's dropdown or search field was not found");
                else { MakeFilters(gods.gameObject, field.gameObject); Fill(); }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[KrosPlus] history filters: " + e);
                if (filterBar != null) Destroy(filterBar);
            }
        }

        void MakeFilters(GameObject dropdown, GameObject field)
        {
            filterBar = Node("Filters", table.transform.Find("Panel"));
            Place(filterBar, 0, 303, 1240, 56);
            // Made out of sight: the game's scripts are taken off before they can wake up.
            var hidden = Node("Making", filterBar.transform);
            hidden.SetActive(false);

            float x = -620f;
            foreach (var f in filters)
            {
                var go = Copy(dropdown, hidden.transform);
                go.name = "KrosPlus filter " + f.Title;
                f.Label = Part<Text>(go, "Content/Label");
                f.Placeholder = Part<Text>(go, "Content/PlaceholderLabel");
                f.List = go.transform.Find("GodDropDown").gameObject;
                f.TextItem = f.List.transform.Find("DropDownElement_TextButton").gameObject;
                f.ImageItem = f.List.transform.Find("DropDownElement_ImageButton").gameObject;
                f.TextItem.SetActive(false); f.ImageItem.SetActive(false); f.List.SetActive(false);
                f.Placeholder.text = f.Title;
                foreach (var t in new[] { f.Label, f.Placeholder }) FitText(t);
                var button = go.GetComponent<Button>();
                button.interactable = true;
                var it = f;
                button.onClick.AddListener(() => OpenList(it));
                Seat(go, x, FilterW, FilterH);
                x += FilterW + FilterGap;
            }

            var s = Copy(field, hidden.transform);
            s.name = "KrosPlus filter name";
            search = s.GetComponent<InputField>();
            search.text = searched;
            if (search.placeholder is Text hint) { hint.text = "Opponent name"; FitText(hint); }
            var clear = s.transform.Find("ButtonReset")?.GetComponent<Button>();
            if (clear != null)
            {
                clear.gameObject.SetActive(searched.Length > 0);
                clear.onClick.AddListener(() => { search.text = ""; });
            }
            s.transform.Find("SearchButton")?.GetComponent<Button>()?.onClick.AddListener(() => search.ActivateInputField());
            search.onValueChanged.AddListener(v =>
            {
                if (clear != null) clear.gameObject.SetActive(v.Length > 0);
                searchDue = Time.unscaledTime + 0.25f;   // once the typing pauses
            });
            Seat(s, x, SearchW, SearchH);
            x += SearchW + FilterGap;

            var reset = Btn(filterBar.transform, "RESET", (x + 620f) / 2f, 0, 620f - x, 48, ResetFilters, 20, pink: true);
            resetButton = filterBar.transform.Find("KrosPlus RESET")?.gameObject ?? reset.gameObject;
            Destroy(hidden);
            Debug.Log("[KrosPlus] history filters added");
        }

        // Puts a copy in the bar at its own proportions, scaled down to the table's size.
        void Seat(GameObject go, float left, float w, float h)
        {
            go.transform.SetParent(filterBar.transform, false);
            Place(go, left + w / 2f, 0, w / FilterScale, h);
            go.transform.localScale = new Vector3(FilterScale, FilterScale, 1f);
        }

        static T Part<T>(GameObject go, string path) where T : Component
        {
            var t = go.transform.Find(path);
            var c = t != null ? t.GetComponent<T>() : null;
            if (c == null) throw new InvalidOperationException("no " + path + " in " + go.name);
            return c;
        }

        // The game's size, smaller when the words are longer than their place.
        static void FitText(Text t)
        {
            t.resizeTextMaxSize = t.fontSize; t.resizeTextMinSize = 18; t.resizeTextForBestFit = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Truncate;
        }

        // ---- the lists ---------------------------------------------------------------------

        void OpenList(Filter f)
        {
            CloseList();
            // Over everything in the window, with a clear sheet below it that takes the click
            // outside, as the game's dropdowns do.
            blocker = Node("Blocker", table.transform);
            Stretch(blocker);
            blocker.AddComponent<Image>().color = Color.clear;
            var b = blocker.AddComponent<Button>();
            b.transition = Selectable.Transition.None;
            b.onClick.AddListener(CloseList);
            f.List.transform.SetParent(table.transform, true);
            f.List.transform.SetAsLastSibling();
            f.List.SetActive(true);
            open = f;
        }

        void CloseList()
        {
            if (blocker != null) Destroy(blocker);
            blocker = null;
            if (open == null) return;
            open.List.SetActive(false);
            open.List.transform.SetParent(open.Label.transform.parent.parent, true);
            open = null;
        }

        void Choose(Filter f, string value)
        {
            CloseList();
            if (f.Value == value) return;
            f.Value = value;
            Fill(fromTop: true);
        }

        void ResetFilters()
        {
            foreach (var f in filters) f.Value = null;
            searched = ""; searchDue = 0f;
            if (search != null && search.text.Length > 0) { search.text = ""; searchDue = 0f; }
            Fill(fromTop: true);
        }

        // The values found in the history, in each list; a chosen value that is gone is dropped.
        void FillFilters(List<Entry> all)
        {
            foreach (var f in filters)
            {
                var values = all.Select(f.Of).Where(v => !string.IsNullOrEmpty(v) && v != "?").Distinct().OrderBy(v => v, StringComparer.Ordinal).ToList();
                if (f.Value != null && !values.Contains(f.Value)) f.Value = null;
                if (filterBar == null) continue;

                foreach (Transform t in f.List.transform)
                    if (t.gameObject != f.TextItem && t.gameObject != f.ImageItem) Destroy(t.gameObject);
                Item(f, null, f.All, null);
                foreach (var v in values) Item(f, v, f.Shown(v), f.Gods ? GodPicture(v) : null);

                f.Label.gameObject.SetActive(f.Value != null);
                f.Placeholder.gameObject.SetActive(f.Value == null);
                if (f.Value != null) f.Label.text = f.Shown(f.Value);
            }
            if (resetButton != null) resetButton.SetActive(Filtering);
        }

        void Item(Filter f, string value, string text, Sprite picture)
        {
            var go = Instantiate(picture != null ? f.ImageItem : f.TextItem, f.List.transform, false);
            go.name = "KrosPlus " + text;
            Part<Text>(go, "Text").text = text;
            if (picture != null) Part<Image>(go, "Image").sprite = picture;
            go.GetComponent<Button>().onClick.AddListener(() => Choose(f, value));
            go.SetActive(true);
        }

        // The picture the game's own god list shows.
        static Sprite GodPicture(string name)
        {
            try
            {
                return Enum.TryParse(name, out God god) && god != God.None
                    ? GameSingleton.Instance.GodUIAssetDictionnary.GetCommonAsset(god, GodCommonUIAssetType.DeckSelection) : null;
            }
            catch { return null; }
        }

        // ---- using them --------------------------------------------------------------------

        bool Passes(Entry e) =>
            filters.All(f => f.Value == null || f.Of(e) == f.Value)
            && (searched.Length == 0 || (e.Opponent ?? "").IndexOf(searched, StringComparison.OrdinalIgnoreCase) >= 0);

        void UpdateFilters()
        {
            if (table == null || !table.activeSelf) { CloseList(); return; }
            if (search != null && search.isFocused) searchFocusedAt = Time.unscaledTime;
            if (searchDue <= 0f || Time.unscaledTime < searchDue) return;
            searchDue = 0f;
            var now = search != null ? search.text.Trim() : "";
            if (now == searched) return;
            searched = now;
            Fill(fromTop: true);
        }

        // Esc closes an open list, or leaves the name field, before it closes the window.
        bool EscapeFilters()
        {
            if (open != null) { CloseList(); return true; }
            return searchFocusedAt >= 0f && Time.unscaledTime - searchFocusedAt < 0.2f;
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
    }
}
