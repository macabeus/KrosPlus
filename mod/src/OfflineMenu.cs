#nullable disable
// The way into an offline match, made of the game's own Play screen.
//
// Page 1 is the Play screen itself with a third kind of match: OFFLINE, above TRAINING. The game's
// animator still has the state for a button there (GameTypeButton_LeftTop, state LeftTopSelected),
// only the button is gone from the screen, so a copy of TRAINING under that name lights up and
// slides like the other two. Page 2 is the same screen again, filled with the opponent's gods and
// decks (OfflineOpponentState).
//
// While OFFLINE is chosen the PLAY button's action is replaced, not added to: the game's own would
// ask the server for a match.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Ankama.Core;
using Ankama.OMG.Games.Common;
using Assets.Code.Chat;
using Assets.Code.Game.Main;
using Assets.Code.Game.Tournament;
using KrosPlus.Sim;
using KrosPlus.Sim.Live;
using UnityEngine;
using UnityEngine.UI;
using com.ankama.omg.data;

namespace KrosPlus
{
    // What the player chose last, on this computer only.
    static class OfflineChoice
    {
        const string On = "KrosPlus.offline", GodKey = "KrosPlus.offline.god", RandomKey = "KrosPlus.offline.random", DeckKey = "KrosPlus.offline.deck.";
        public static Deck MyDeck;

        public static bool Selected
        {
            get => PlayerPrefs.GetInt(On, 0) == 1;
            set => PlayerPrefs.SetInt(On, value ? 1 : 0);
        }

        public static God Opponent
        {
            get => (God)PlayerPrefs.GetInt(GodKey, (int)God.Iop);
            set => PlayerPrefs.SetInt(GodKey, (int)value);
        }

        /// The opponent is drawn when the match starts, instead of the god above.
        public static bool Random
        {
            get => PlayerPrefs.GetInt(RandomKey, 0) == 1;
            set => PlayerPrefs.SetInt(RandomKey, value ? 1 : 0);
        }

        public static string DeckOf(God god) => PlayerPrefs.GetString(DeckKey + (int)god, "");
        public static void Remember(Deck deck) { if (deck != null) PlayerPrefs.SetString(DeckKey + (int)deck.God, deck.Id.Value.ToString()); }
    }

    // The simulator's opponent decks as decks of the game.
    static class OfflineCatalog
    {
        static readonly Dictionary<Guid, Sim.Deck> sims = new Dictionary<Guid, Sim.Deck>();
        static readonly List<Deck> decks = new List<Deck>();
        static bool loaded;

        static void Load()
        {
            if (loaded) return;
            loaded = true;
            foreach (var d in Sim.Deck.BuiltIn)
            {
                // The game draws a deck with the picture of its last card.
                var cards = d.Cards.OrderBy(n => n == d.Face).ThenBy(n => n, StringComparer.Ordinal).Select(n => new TradingCardId((uint)Registry.IdOf(n))).ToList();
                if (cards.Any(c => GameSingleton.Instance.GetTradingCard(c) == null)) { Debug.LogWarning("[KrosPlus] offline deck " + d.Key + ": the game does not know all its cards"); continue; }
                // The same id each time, so that the last choice is found again.
                Guid id;
                using (var md5 = System.Security.Cryptography.MD5.Create()) id = new Guid(md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes("KrosPlus offline " + d.Key)));
                sims[id] = d;
                decks.Add(Deck.Custom(new DeckPresetId(id), (God)Enum.Parse(typeof(God), d.God), d.God + ": " + char.ToLowerInvariant(d.Name[0]) + d.Name.Substring(1), cards));
            }
        }

        public static IEnumerable<Deck> Decks { get { Load(); return decks; } }
        /// Every built-in deck is as likely as another.
        public static Deck Any(System.Random random) { Load(); return decks.Count == 0 ? null : decks[random.Next(decks.Count)]; }
        /// The simulator's deck behind a deck of the page, or null for the player's own and the starter.
        public static Sim.Deck Of(Deck deck) { Load(); return sims.TryGetValue(deck.Id.Value, out var d) ? d : null; }

        public static List<string> WithoutEffect(params Deck[] of) =>
            of.SelectMany(d => d.CardGuids).Select(c => (int)c.Value).Where(c => !LiveMatch.PlaysInFull(c)).Select(c => Registry.Trading(c)?.Name ?? "#" + c).Distinct().OrderBy(n => n).ToList();
    }

    // The decks the opponent can play, one kind at a time: the simulator's, with the game's Starter Deck
    // in front, or the player's own.
    class OpponentDeckProvider : IPlayerDeckProvider
    {
        public bool Mine;                               // the tab that is open
        public Func<God> Shown = () => God.None;

        public bool DisplayBaseDeck => !Mine;
        // As many of the game's places as there are decks: an empty one offers to make a deck, which is
        // not done here. The page fills the rest with plain squares.
        public int NumCustomDecks => GetCustomDecksFor(Shown()).Count();
        const int Places = 7;
        public bool EnableDeckCreation => false;
        public bool CanUsePresetDecks => !Mine;
        public TournamentId? TournamentId => null;
        public int GetMaxDeckCount() => 0;
        public int GetCustomDeckCountFor(God god) => GetCustomDecksFor(god).Count();
        public IEnumerable<Deck> GetCustomDecksFor(God god) => GetCustomDecks().Where(d => d.God == god).Take(Places);
        public IEnumerable<Deck> GetCustomDecks() => Mine ? OmgMain.PlayerProfile.DeckProvider.GetCustomDecks() : OfflineCatalog.Decks;
        public void SetCustomDecks(List<Deck> newCustoms) { }
        public void AddCustomDeck(Deck deck) { }
        public void RemoveCustomDeck(DeckPresetId deckId) { }
        public bool IsGodAvailable(God god) => true;
        public bool IsGodUnlockable(God god) => false;
    }

    // Page 2: who to play against.
    public class OfflineOpponentState : MainStateBehaviour, IDeckSelectionState
    {
        const BindingFlags Field = BindingFlags.Instance | BindingFlags.NonPublic;
        readonly MatchmakingUIHelper pages = new MatchmakingUIHelper();
        readonly WaitVersusUIHelper versus = new WaitVersusUIHelper();
        readonly OpponentDeckProvider provider = new OpponentDeckProvider();
        readonly Dictionary<(God, bool), Deck> left = new Dictionary<(God, bool), Deck>();     // the deck chosen on a tab when it was closed
        GameObject builtInTab, mineTab, nothing, view;
        Text style, difficulty;                         // of the chosen deck, on both sides of VIEW DECK
        Deck told;
        readonly List<GameObject> squares = new List<GameObject>();     // the places without a deck
        bool starting;
        GodButton randomCell;                           // among the gods
        RandomStage stage;                              // in the place of the god and the decks
        bool random, randomReady;

        public IPlayerDeckProvider DeckProvider => provider;
        public override ChatOccupation ChatOccupation => ChatOccupation.Idle;

        public override IEnumerator Enter()
        {
            provider.Shown = () => pages.UI != null ? pages.UI.God : God.None;
            yield return pages.CreateUI(this);
            yield return versus.Create();
        }

        protected override IEnumerator Terminate(bool transition, Option<MainStateBehaviour> nextState)
        {
            yield return pages.Terminate(transition && !versus.WaitOpponent);
            if (!nextState.HasValue || !(nextState.Value is FightState)) yield return CloseUI(versus.ui, transition);   // the fight goes on with it
        }

        public void Initialize(MatchmakingUI ui)
        {
            ui.IsMatchmaking = true;
            ui.TitleText = "OFFLINE";
            ui.DescriptionText = "Choose your opponent";
            ui.PlayButtonText = GameSingleton.GetText(Ankama.Framework.i18n.i18nTextKey.MATCHMAKING_PLAY);
            ui.AllowDeckEdit = false;
            ui.AllowDeckUnlock = false;
            ui.setGameType(GameType.Friendly);          // the one that shows PLAY alone
            foreach (var cell in ui.GetComponentsInChildren<GodButton>(true)) Redden(cell);
            MakeTabs(ui);
            stage = RandomStage.Make(ui, Glow(ui), nothing.GetComponent<Text>(), OfflineCatalog.Decks.Select(d => d.God).Distinct());
            Show(ui, OfflineChoice.Opponent);
        }

        // The chosen god's cell is red here: this is the opponent, not you. This page has cells of its own,
        // and the game's animations only fade this picture.
        static void Redden(GodButton cell)
        {
            foreach (var image in cell.GetComponentsInChildren<Image>(true))
                if (image.name == "Blue") image.color = new Color(0.50f, 0.07f, 0.09f, image.color.a);
        }

        // Opens the page on the last opponent. Said through the game's own god button; when its
        // listener is not there yet, the page is told directly.
        void Show(MatchmakingUI ui, God god)
        {
            var gods = typeof(MatchmakingUI).GetField("m_godSelection", Field).GetValue(ui) as GodSelection;
            bool told = false;
            Action<God> heard = g => told = true;
            ui.OnGodSelection += heard;
            gods.setSelectedGod(god);
            if (!told) typeof(MatchmakingUI).GetMethod("OnGodSelected", Field).Invoke(ui, new object[] { god });
            ui.OnGodSelection -= heard;
            GodShown(god);
        }

        void GodShown(God god)
        {
            var ui = pages.UI;
            if (ui == null) return;
            // Dressing the god up is for the player's own page.
            (typeof(MatchmakingUI).GetField("m_custoButton", Field).GetValue(ui) as Button)?.gameObject.SetActive(false);
            // The deck last played against that god, when it is on the open tab. The page opens on the
            // built-in decks.
            string last = OfflineChoice.DeckOf(god);
            var deck = provider.GetCustomDecksFor(god).FirstOrDefault(d => d.Id.Value.ToString() == last)
                       ?? (!provider.Mine && OmgMain.DeckConfiguration.GetDeckPreset(god) is Deck starter && starter.Id.Value.ToString() == last ? starter : null);
            if (deck != null) ui.DeckSelectionUI.setSelectedDeck(deck);
            ShowTab();
        }

        // ---- the tabs over the decks: the built-in ones, or the player's own -------------------

        // They stand where the page names the god, which its cell and its portrait show already. They
        // look like the TRAINING button, whose glow marks the open one.
        void MakeTabs(MatchmakingUI ui)
        {
            var name = typeof(DeckSelection).GetField("m_godNameText", Field).GetValue(ui.DeckSelectionUI) as Text;
            var types = typeof(MatchmakingUI).GetField("m_gameTypeSelection", Field).GetValue(ui);
            var look = typeof(GameTypeSelection).GetField("m_leftButton", Field).GetValue(types) as Button;
            builtInTab = Tab(look, name, "BUILT-IN DECKS", -128f, () => OpenTab(false));
            mineTab = Tab(look, name, "MY DECKS", 128f, () => OpenTab(true));

            nothing = Instantiate(name.gameObject, name.transform.parent, false);
            nothing.name = "KrosPlus no deck";
            var text = nothing.GetComponent<Text>();
            text.text = "You have no deck for this god";
            text.fontSize = 36;
            ((RectTransform)nothing.transform).anchoredPosition = new Vector2(0f, -84f);         // the middle of the squares
            name.gameObject.SetActive(false);

            // Two full rows, as the gods have theirs: a place without a deck is an empty square, the one
            // behind each god. VIEW DECK stands under them.
            var list = DeckList(ui);
            var gods = typeof(MatchmakingUI).GetField("m_godSelection", Field).GetValue(ui) as GodSelection;
            var behind = gods.GetComponentsInChildren<Image>(true).First(i => i.name == "Background" && i.transform.parent.name == "Backgrounds");
            squares.Clear();
            for (int i = 0; i < Squares; i++)
            {
                var square = ReplayUI.Copy(behind.gameObject, list);
                square.name = "KrosPlus empty";
                square.transform.localScale = Vector3.one;
                var image = square.GetComponent<Image>();
                image.color = Color.white;                  // the page may be fading in
                image.raycastTarget = false;
                squares.Add(square);
            }
            var duplicate = typeof(DeckSelection).GetField("m_cloneButton", Field).GetValue(ui.DeckSelectionUI) as Button;
            view = ReplayUI.Copy(duplicate.gameObject, list.parent);
            view.name = "KrosPlus view deck";
            var at = (RectTransform)view.transform;
            at.anchorMin = at.anchorMax = at.pivot = new Vector2(0.5f, 0.5f);
            at.sizeDelta = new Vector2(226f, 106f);             // the game's size for it
            at.anchoredPosition = new Vector2(0f, -249f);
            foreach (var t in view.GetComponentsInChildren<Text>(true)) t.text = "VIEW DECK";
            foreach (var b in view.GetComponentsInChildren<Button>(true)) { b.interactable = true; b.onClick.AddListener(View); }
            Text Beside(string label, float x)
            {
                var note = Instantiate(nothing, list.parent, false);
                note.name = "KrosPlus " + label;
                note.SetActive(true);
                var t = note.GetComponent<Text>();
                (t.text, t.fontSize, t.alignment, t.supportRichText) = ("", 24, TextAnchor.MiddleCenter, true);
                (t.horizontalOverflow, t.verticalOverflow) = (HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow);
                var place = (RectTransform)note.transform;
                place.anchorMin = place.anchorMax = place.pivot = new Vector2(0.5f, 0.5f);
                place.sizeDelta = new Vector2(170f, 70f);
                place.anchoredPosition = new Vector2(x, -249f);
                return t;
            }
            style = Beside("style", -198f);
            difficulty = Beside("difficulty", 198f);
            ShowTab();
        }

        // ---- the random opponent: a cell among the gods ----------------------------------------

        // The game's grid has more cells than gods, and draws the rest as a locked stone. The first of
        // those is unlocked, so it lights up and is chosen like a god. Only what the choice does is ours:
        // the game would look up a god behind it.
        void KeepRandomCell(MatchmakingUI ui)
        {
            if (randomCell == null)
            {
                var gods = typeof(MatchmakingUI).GetField("m_godSelection", Field).GetValue(ui) as GodSelection;
                var cells = typeof(GodSelection).GetField("m_godButtons", Field).GetValue(gods) as GodButton[];
                var free = cells.FirstOrDefault(c => c.CurrentState == GodButton.State.LOCKED);
                if (free == null || free.OnValueChanged == null) return;       // the grid has not started yet
                randomCell = free;
                free.OnValueChanged = RandomChosen;
                var picto = typeof(GodButton).GetField("m_godPicto", Field);
                var rim = cells.First(c => c.God == God.Ecaflip);          // purple already
                RandomCell.Dress((Image)picto.GetValue(free), ((Image)picto.GetValue(rim)).sprite, Glow(ui), nothing.GetComponent<Text>());
            }
            // The game locks it again when it fills the grid again.
            if (randomCell.CurrentState != GodButton.State.PLAYABLE) randomCell.setState(GodButton.State.PLAYABLE);
            if (!randomReady) { randomReady = true; if (OfflineChoice.Random) randomCell.Selected = true; }
            if (!random) return;
            if (ui.DeckSelectionUI.gameObject.activeSelf) ui.DeckSelectionUI.gameObject.SetActive(false);
            if (!starting && ui.hasFinishedOpening) ui.ButtonPlayInteractable(true);        // also when the last god had no deck
        }

        static GodPreview Preview(MatchmakingUI ui) => typeof(MatchmakingUI).GetField("m_godPreview", Field).GetValue(ui) as GodPreview;
        static Sprite Glow(MatchmakingUI ui) => (typeof(GodPreview).GetField("m_godGlow", Field).GetValue(Preview(ui)) as SpriteRenderer)?.sprite;

        // Another god turns this cell off before the game shows that god, so its pictures are back in time.
        void RandomChosen(bool on)
        {
            var ui = pages.UI;
            random = on;
            if (ui == null) return;
            stage.gameObject.SetActive(on);
            ui.DeckSelectionUI.gameObject.SetActive(!on);
            ui.GodCustoPreview.gameObject.SetActive(!on);
            var preview = Preview(ui);
            preview.gameObject.SetActive(!on);
            // The sky keeps the last god's colour otherwise.
            if (on) (typeof(GodPreview).GetField("m_backgroundSprite", Field).GetValue(preview) as SpriteRenderer)?.material.SetFloat("_TintFactor", 0f);
        }

        // How the chosen deck plays, for a built-in one.
        void Update()
        {
            if (pages.UI != null && nothing != null) KeepRandomCell(pages.UI);
            var deck = pages.UI != null ? pages.UI.Deck : null;
            if (style == null || ReferenceEquals(deck, told)) return;
            told = deck;
            var how = deck == null || provider.Mine ? null : DeckStyle.Of(OfflineCatalog.Of(deck));
            string Note(string title, string value) => "<size=17><color=#99A3C7>" + title + "</color></size>\n" + value;
            style.text = how == null ? "" : Note("STYLE", how.Name);
            difficulty.text = how == null ? "" : Note("DIFFICULTY", how.Difficulty + " of 5");
        }

        const int Squares = 8;                              // two rows of four
        static RectTransform DeckList(MatchmakingUI ui) => (RectTransform)ui.DeckSelectionUI.CustomSlots[0].transform.parent;

        // The chosen deck's cards, in the window that shows the decks of a saved match.
        void View()
        {
            var deck = pages.UI != null ? pages.UI.Deck : null;
            if (deck == null || starting) return;
            var sim = OfflineCatalog.Of(deck);
            string whose = provider.Mine ? "your deck" : sim == null ? "starter deck" : "by " + sim.Author + " · krosmaga.tools";
            FindObjectOfType<ReplayUI>().OpenDeckView(deck.Name, deck.God + " · " + whose, deck.CardGuids.Select(c => c.Value), sim?.Page, DeckStyle.Of(sim));
        }

        static GameObject Tab(Button look, Text place, string label, float x, Action open)
        {
            var tab = ReplayUI.Copy(look.gameObject, place.transform.parent);
            tab.name = "KrosPlus " + label;
            // The page has faded the original out, and its animator would go on doing so.
            foreach (var h in tab.GetComponentsInChildren<Highlightable>(true)) DestroyImmediate(h);      // it needs the animator
            foreach (var a in tab.GetComponentsInChildren<Animator>(true)) DestroyImmediate(a);
            foreach (var g in tab.GetComponentsInChildren<CanvasGroup>(true)) { g.alpha = 1f; g.interactable = g.blocksRaycasts = true; }
            foreach (var g in tab.GetComponentsInChildren<Graphic>(true)) { var c = g.color; c.a = 1f; g.color = c; }
            foreach (var t in tab.GetComponentsInChildren<Text>(true))
            {
                t.text = label;
                t.resizeTextMinSize = 14; t.resizeTextMaxSize = t.fontSize; t.resizeTextForBestFit = true;
            }
            var rect = (RectTransform)tab.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.localScale = Vector3.one * 0.9f;
            rect.anchoredPosition = new Vector2(x, 158f);
            var button = tab.GetComponent<Button>();
            button.interactable = true;
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() => open());
            return tab;
        }

        void OpenTab(bool mine)
        {
            var ui = pages.UI;
            if (ui == null || starting || mine == provider.Mine) return;
            left[(ui.God, provider.Mine)] = ui.Deck;
            Fill(ui, mine);
            if (left.TryGetValue((ui.God, mine), out var deck) && deck != null) ui.DeckSelectionUI.setSelectedDeck(deck);
            ShowTab();
        }

        // The game fills the page again, and chooses the first deck of the tab.
        void Fill(MatchmakingUI ui, bool mine)
        {
            provider.Mine = mine;
            typeof(MatchmakingUI).GetMethod("updateDeckList", Field).Invoke(ui, new object[] { ui.God });
        }

        void ShowTab()
        {
            foreach (var (tab, open) in new[] { (builtInTab, !provider.Mine), (mineTab, provider.Mine) })
            {
                var glow = tab.transform.Find("Highlight");
                if (glow != null) glow.gameObject.SetActive(open);
                foreach (var t in tab.GetComponentsInChildren<Text>(true)) { var c = t.color; c.a = open ? 1f : 0.6f; t.color = c; }
            }
            int decks = provider.NumCustomDecks + (provider.DisplayBaseDeck ? 1 : 0);
            nothing.SetActive(decks == 0);
            view.SetActive(decks > 0);
            for (int i = 0; i < squares.Count; i++) squares[i].SetActive(i < Squares - decks);
        }

        public void RegisterMatchmakingUIEvent(MatchmakingUI ui)
        {
            ui.OnPlayClick += Play;
            ui.OnReturnClick += Back;
            ui.OnGodSelection += GodShown;
        }

        public void UnregisterMatchmakingUIEvent(MatchmakingUI ui)
        {
            ui.OnPlayClick -= Play;
            ui.OnReturnClick -= Back;
            ui.OnGodSelection -= GodShown;
        }

        public IEnumerator CloseUI(MatchmakingUI ui, bool transition) => CloseUI((AnimatedMenu)ui, transition);
        public void GotoDeckBuildingState() { }
        public void UnlockGod(Deck deck) { }

        void Remember()
        {
            OfflineChoice.Random = random;
            if (!random)
            {
                OfflineChoice.Opponent = pages.UI.God;
                OfflineChoice.Remember(pages.UI.Deck);
            }
            PlayerPrefs.Save();
        }

        void Back()
        {
            if (starting) return;
            Remember();
            Goto<MatchMakingState>();
        }

        void Play()
        {
            var mine = OfflineChoice.MyDeck;
            var theirs = random ? OfflineCatalog.Any(new System.Random()) : pages.UI.Deck;
            if (starting || mine == null || theirs == null) return;
            Remember();
            var lost = OfflineCatalog.WithoutEffect(mine, theirs);
            if (lost.Count == 0) { StartCoroutine(StartMatch(mine, theirs)); return; }
            var popup = PopupInfoUI.DisplayWarning("OFFLINE", "These cards are played offline without their effect:",
                string.Join(", ", lost.Take(8)) + (lost.Count > 8 ? " and " + (lost.Count - 8) + " more" : ""), "PLAY", "CANCEL");
            popup.setOnYesAction(() => { popup.Close(); if (!starting) StartCoroutine(StartMatch(mine, theirs)); });
            popup.setOnNoAction(() => popup.Close());
        }

        static Dictionary<int, int> Look(God god) => (PlayerPreferences.GetSelectedCustos(god) ?? new Dictionary<CustomisationSlotType, uint>()).Where(c => c.Value != 0)
            .ToDictionary(c => (int)c.Key, c => (int)c.Value);

        static List<int> Cards(Deck deck) => deck.CardGuids.Select(c => (int)c.Value).ToList();

        IEnumerator StartMatch(Deck mine, Deck theirs)
        {
            starting = true;
            var ui = pages.UI;
            ui.ButtonPlayInteractable(false);
            var currency = UICreator.Instance.TopUI != null ? UICreator.Instance.TopUI.CurrencyCount : null;
            if (currency != null) currency.Hide = true;
            yield return versus.Open(GameType.VersusIa, mine.God, null);
            ui.Close();

            var look = Look(theirs.God);
            var sim = OfflineCatalog.Of(theirs);
            // A deck of the simulator comes with its own way of playing; another is played the way the ladder plays that god.
            var policy = sim?.Policy.Clone() ?? Sim.Deck.PolicyFor(theirs.God.ToString());
            var dice = new System.Random();
            var options = new LiveOptions
            {
                HumanDeck = Cards(mine), HumanGod = (int)mine.God, HumanLook = Look(mine.God),
                BotDeck = sim?.Cards ?? Cards(theirs).Select(c => Registry.NameOf(c) ?? "@" + c).ToList(), BotGod = (int)theirs.God, BotDeckName = sim?.Key ?? theirs.Name, Bot = Planner.Opponent(policy),
                BotLook = look.ContainsKey((int)CustomisationSlotType.Pedestal) ? look : null,
                Human = dice.Next(2), Seed = (ulong)dice.Next()
            };
            Offline.Opponent = random ? null : sim;         // a random one is not named
            if (Offline.Start(options)) yield break;

            versus.Close();
            if (currency != null) currency.Hide = false;
            ui.Open();
            ui.ButtonPlayInteractable(true);
            starting = false;
            var popup = PopupInfoUI.DisplayAlert("OFFLINE", Offline.Error ?? "The offline match could not start.", "OK");
            popup.setOnOkAction(() => popup.Close());
        }
    }

    // Page 1: the OFFLINE button of the Play screen.
    public class OfflineUI : MonoBehaviour
    {
        const BindingFlags Field = BindingFlags.Instance | BindingFlags.NonPublic;
        const string ButtonName = "GameTypeButton_LeftTop";     // the name the game's animations look for
        const float Above = 84f;                                // a button is 78 high

        static readonly string[] triggers = { "LeftSelected", "RightSelected", "NothingSelected", "LeftTopSelected" };
        static T Get<T>(object of, string field) where T : class => of.GetType().GetField(field, Field)?.GetValue(of) as T;

        MatchmakingUI screen, refused;
        GameTypeSelection types;
        GameObject button, training;
        Text playText;
        string playWord;
        Action gamePlay;
        bool chosen;

        void Update()
        {
            try { Offline.Update(); Attach(); }
            catch (Exception e)
            {
                Debug.LogWarning("[KrosPlus] offline: " + e);
                refused = screen != null ? screen : UICreator.Instance?.GetUI<MatchmakingUI>(ResourcesLoader.UIMenu.MatchmakingUI);
            }
        }

        static FieldInfo PlayAction => typeof(MatchmakingUI).GetField("OnPlayClick", Field);

        void Attach()
        {
            var state = MainStateMachine.Instance != null ? MainStateMachine.Instance.CurrentState : null;
            // The Play screen only, not a challenge to a friend, which is a kind of it.
            if (state == null || state.GetType() != typeof(MatchMakingState) || PlayerPreferences.UseMobileUI) { screen = null; return; }
            var ui = UICreator.Instance.GetUI<MatchmakingUI>(ResourcesLoader.UIMenu.MatchmakingUI);
            if (ui == null || ui == refused) return;
            if (ui != screen)
            {
                // Ready once the state has set it up: its PLAY action is there.
                if (!((PlayAction.GetValue(ui) as Action)?.Target is MatchMakingState owner) || owner != state) return;
                Make(ui);
            }
            // OFFLINE comes and goes with TRAINING: hidden while a god is locked.
            if (button.activeSelf != training.activeSelf) button.SetActive(training.activeSelf);
        }

        void Make(MatchmakingUI ui)
        {
            screen = ui;
            chosen = false;
            types = Get<GameTypeSelection>(ui, "m_gameTypeSelection");
            var left = Get<Button>(types, "m_leftButton");
            var right = Get<Button>(types, "m_rightButton");
            training = left.gameObject;
            button = Instantiate(training, training.transform.parent, false);
            button.name = ButtonName;
            button.transform.SetSiblingIndex(training.transform.GetSiblingIndex() + 1);
            foreach (var t in button.GetComponentsInChildren<TextTranslator>(true)) DestroyImmediate(t);
            foreach (var t in button.GetComponentsInChildren<Text>(true)) t.text = "OFFLINE";
            var rect = (RectTransform)button.transform;
            rect.anchoredPosition += new Vector2(0f, Above);
            button.GetComponent<Button>().onClick.AddListener(Choose);
            left.onClick.AddListener(Leave);
            right.onClick.AddListener(Leave);
            types.OnGameTypeSelected += OnType;

            playText = Get<Text>(ui, "m_playButtonText");
            playWord = playText.text;
            gamePlay = PlayAction.GetValue(ui) as Action;

            // The animator looks its objects up once; it has to look again to find this one.
            var animator = types.GetComponent<Animator>();
            animator.Rebind();
            animator.SetBool("Show", (bool)typeof(GameTypeSelection).GetField("m_visible", Field).GetValue(types));
            Light(types.GameType == GameType.RandomRanked ? "RightSelected" : types.GameType == GameType.VersusIa ? "LeftSelected" : "NothingSelected");
            if (OfflineChoice.Selected && training.activeSelf) Choose();
            Debug.Log("[KrosPlus] offline button added");
        }

        void Light(string trigger)
        {
            var animator = types.GetComponent<Animator>();
            foreach (var t in triggers) animator.ResetTrigger(t);
            animator.SetTrigger(trigger);
        }

        // The game sets its own choice again whenever the god changes; OFFLINE stays chosen through it.
        void OnType(GameType type)
        {
            if (!chosen || !training.activeSelf) return;
            Light("LeftTopSelected");
            HideRank();
        }

        void HideRank() => Get<Rank>(screen, "m_rank")?.gameObject.SetActive(false);

        void Choose()
        {
            if (screen == null) return;
            chosen = true;
            OfflineChoice.Selected = true;
            Light("LeftTopSelected");
            HideRank();
            playText.text = "NEXT";
            PlayAction.SetValue(screen, (Action)Next);
        }

        // TRAINING or DUEL was pressed. The game has run its own part before this; what OnType undid
        // of it is done again.
        void Leave()
        {
            if (screen == null || !chosen) return;
            chosen = false;
            OfflineChoice.Selected = false;
            playText.text = playWord;
            PlayAction.SetValue(screen, gamePlay);
            bool duel = types.GameType == GameType.RandomRanked;
            Light(duel ? "RightSelected" : "LeftSelected");
            Get<Rank>(screen, "m_rank")?.gameObject.SetActive(duel);
        }

        void Next()
        {
            if (screen == null || screen.Deck == null || Offline.Active || Replayer.Active) return;
            OfflineChoice.MyDeck = screen.Deck;
            MainStateMachine.Instance.Goto<OfflineOpponentState>().gameObject.name = nameof(MatchMakingState);    // the music follows the state name
        }
    }
}
