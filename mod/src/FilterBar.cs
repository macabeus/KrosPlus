// The filters over a list: dropdowns, a search field and RESET. The match history and the deck
// browser each have one. They are the game's own: copies of the god dropdown and the search field
// of the card collection screen, taken from the bundle the game loads for that screen. KrosPlus
// only fills them. The choices are the values found in the list, so none leads to an empty table
// by itself; the filters stay as they were until the game closes.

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
        sealed class Filter
        {
            public string Title, All;                  // on the closed dropdown; the first line of its list
            public Func<object, string> Of;            // the entry's value; null: this one does not filter (an order)
            public Func<object, IEnumerable<string>> Many;   // for entries with several values
            public string[] Fixed;                     // the choices, when they are not read from the list
            public bool Gods;                          // with the god's picture
            public Func<string, string> Shown = v => v;
            public string Value, Default;              // null: everything
            public Text Label, Placeholder;
            public GameObject List, TextItem, ImageItem;

            public IEnumerable<string> Values(object e) => Many != null ? Many(e) : new[] { Of(e) };
            public bool Passes(object e) => Value == null || (Of == null && Many == null) || Values(e).Contains(Value);
        }

        const string CollectionBundle = "ui/menus/cardcollectionui", CollectionPrefab = "CardCollectionUI.prefab";
        const float FilterScale = 0.72f, FilterW = 205f, FilterH = 72f, SearchH = 70f, FilterGap = 10f;

        sealed class FilterBar
        {
            public List<Filter> Filters;
            public string Hint;                            // in the empty search field
            public Func<object, string> SearchIn;
            public float SearchWidth = 270f;
            public Action Changed;                         // fill the list again, from its top
            public ReplayUI UI;
            // A second field, for a filter the window keeps itself: its place, whether it filters
            // now, and what RESET does to it.
            public float MoreWidth;
            public Action<InputField> More;
            public Func<bool> MoreFiltering = () => false;
            public Action MoreReset = () => { };

            GameObject window, filterBar, blocker, resetButton;
            InputField search;
            Filter open;
            string searched = "";
            float searchDue, searchFocusedAt = -1f;
            bool filtersLoading;

            bool Filtering => searched.Length > 0 || MoreFiltering() || Filters.Any(f => f.Value != f.Default);

            // ---- making them -------------------------------------------------------------------

            // The bundle stays loaded once asked for (KrosPlus keeps its count on it), so the game
            // closing its collection does not take the pictures away.
            public IEnumerator Load(GameObject window)
            {
                this.window = window;
                if (filtersLoading) yield break;
                filtersLoading = true;
                var bundle = AssetBundleManager.LoadAssetBundle(CollectionBundle);
                while (bundle != null && !bundle.isDone) yield return null;
                var load = bundle != null ? AssetBundleManager.LoadAsset<GameObject>(CollectionBundle, CollectionPrefab) : null;
                while (load != null && !load.isDone) yield return null;
                try
                {
                    var prefab = load?.GetAsset<GameObject>();
                    var cards = prefab != null ? prefab.GetComponentInChildren<CardCollectionWindowUI>(true) : null;
                    T F<T>(string name) where T : Component => typeof(CardCollectionWindowUI).GetField(name, Field)?.GetValue(cards) as T;
                    var gods = cards != null ? F<DropDownGod>("m_godDropDown") : null;
                    var field = cards != null ? F<SearchField>("m_researchField") : null;
                    var deck = F<DeckWindow>("m_deckWindow");
                    UI.deckCard = deck != null ? typeof(DeckWindow).GetField("m_deckCardPrefab", Field)?.GetValue(deck) as DeckCard : null;
                    if (gods == null || field == null) Debug.LogWarning("[KrosPlus] filters: the game's dropdown or search field was not found");
                    else { Make(gods.gameObject, field.gameObject); Changed(); }
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[KrosPlus] filters: " + e);
                    if (filterBar != null) Destroy(filterBar);
                }
            }

            void Make(GameObject dropdown, GameObject field)
            {
                filterBar = Node("Filters", window.transform.Find("Panel"));
                Place(filterBar, 0, 303, 1240, 56);
                // Made out of sight: the game's scripts are taken off before they can wake up.
                var hidden = Node("Making", filterBar.transform);
                hidden.SetActive(false);

                float x = -620f;
                foreach (var f in Filters)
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

                search = MakeField(field, hidden.transform, Hint, searched, () => searchDue = Time.unscaledTime + 0.25f);   // once the typing pauses
                Seat(search.gameObject, x, SearchWidth, SearchH);
                x += SearchWidth + FilterGap;
                if (More != null)
                {
                    var more = MakeField(field, hidden.transform, "", "", () => { });
                    Seat(more.gameObject, x, MoreWidth, SearchH);
                    x += MoreWidth + FilterGap;
                    More(more);
                }

                var reset = UI.Btn(filterBar.transform, "RESET", (x + 620f) / 2f, 0, 620f - x, 48, Reset, 20, pink: true);
                resetButton = filterBar.transform.Find("KrosPlus RESET")?.gameObject ?? reset.gameObject;
                Destroy(hidden);
                Debug.Log("[KrosPlus] filters added: " + window.name);
            }

            // A copy of the game's search field, with its cross to empty it.
            static InputField MakeField(GameObject field, Transform parent, string hintText, string value, Action changed)
            {
                var s = Copy(field, parent);
                s.name = "KrosPlus filter name";
                var input = s.GetComponent<InputField>();
                input.text = value;
                if (input.placeholder is Text hint) { hint.text = hintText; FitText(hint); }
                var clear = s.transform.Find("ButtonReset")?.GetComponent<Button>();
                if (clear != null)
                {
                    clear.gameObject.SetActive(value.Length > 0);
                    clear.onClick.AddListener(() => { input.text = ""; });
                }
                s.transform.Find("SearchButton")?.GetComponent<Button>()?.onClick.AddListener(() => input.ActivateInputField());
                input.onValueChanged.AddListener(v =>
                {
                    if (clear != null) clear.gameObject.SetActive(v.Length > 0);
                    changed();
                });
                return input;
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
            public static void FitText(Text t)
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
                blocker = Node("Blocker", window.transform);
                Stretch(blocker);
                blocker.AddComponent<Image>().color = Color.clear;
                var b = blocker.AddComponent<Button>();
                b.transition = Selectable.Transition.None;
                b.onClick.AddListener(CloseList);
                f.List.transform.SetParent(window.transform, true);
                f.List.transform.SetAsLastSibling();
                f.List.SetActive(true);
                open = f;
            }

            public void CloseList()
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
                Changed();
            }

            void Reset()
            {
                foreach (var f in Filters) f.Value = f.Default;
                MoreReset();
                searched = ""; searchDue = 0f;
                if (search != null && search.text.Length > 0) { search.text = ""; searchDue = 0f; }
                Changed();
            }

            // The values found in the list, in each dropdown; a chosen value that is gone is dropped.
            public void Fill(IEnumerable<object> all)
            {
                foreach (var f in Filters)
                {
                    var values = f.Fixed?.ToList()
                        ?? all.SelectMany(f.Values).Where(v => !string.IsNullOrEmpty(v) && v != "?").Distinct().OrderBy(v => v, StringComparer.Ordinal).ToList();
                    if (f.Value != null && !values.Contains(f.Value)) f.Value = null;
                    if (filterBar == null) continue;

                    foreach (Transform t in f.List.transform)
                        if (t.gameObject != f.TextItem && t.gameObject != f.ImageItem) Destroy(t.gameObject);
                    if (f.All != null) Item(f, null, f.All, null);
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
            public static Sprite GodPicture(string name)
            {
                try
                {
                    return Enum.TryParse(name, out God god) && god != God.None
                        ? GameSingleton.Instance.GodUIAssetDictionnary.GetCommonAsset(god, GodCommonUIAssetType.DeckSelection) : null;
                }
                catch { return null; }
            }

            // ---- using them --------------------------------------------------------------------

            public bool Passes(object e) =>
                Filters.All(f => f.Passes(e))
                && (searched.Length == 0 || (SearchIn(e) ?? "").IndexOf(searched, StringComparison.OrdinalIgnoreCase) >= 0);

            public void Update()
            {
                if (window == null || !window.activeSelf) { CloseList(); return; }
                if (search != null && search.isFocused) searchFocusedAt = Time.unscaledTime;
                if (searchDue <= 0f || Time.unscaledTime < searchDue) return;
                searchDue = 0f;
                var now = search != null ? search.text.Trim() : "";
                if (now == searched) return;
                searched = now;
                Changed();
            }

            // Esc closes an open list, or leaves the search field, before it closes the window.
            public bool Escape()
            {
                if (open != null) { CloseList(); return true; }
                return searchFocusedAt >= 0f && Time.unscaledTime - searchFocusedAt < 0.2f;
            }
        }
    }
}
