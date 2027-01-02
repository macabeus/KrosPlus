// The short restart of a replay, to go back in it.
//
// The game takes a match down to the last sound and loads it all again for the next one, behind loading screens. To
// watch the same match again only what the match changed has to be new: the board and the fight's screen are built
// again, from what is still loaded; the sounds, the scenery, the card data and the music stay. Leaving the replay is
// the game's own way out, which then unloads everything.

using System;
using System.Collections;
using System.Reflection;
using Ankama.Core;
using Ankama.OMG.Network;
using Assets.Code.Chat;
using Assets.Code.Core;
using Assets.Code.Game.Events;
using Assets.Code.Game.Main;
using Assets.Code.Game.Main.FightStates;
using UnityEngine;
using com.ankama.omg.bundle;
using com.ankama.omg.data;

namespace KrosPlus
{
    public static class ReplayRestart
    {
        static readonly BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        static readonly FieldInfo loadInfo = typeof(PlaygroundView).GetField("m_loadInfo", Hidden);
        static readonly MethodInfo copy = typeof(object).GetMethod("MemberwiseClone", Hidden);

        /// The fight that ends starts again: keep what is loaded.
        public static bool Short { get; private set; }
        static PlaygroundView.LoadParameters kept;      // the scenery, gods and card backs of the match
        static bool holdsScreen;

        static string ScreenBundle => AssetBundleUtility.GetUIMenuPrefabBundleName(ResourcesLoader.UIMenu.FrontGameUI.ToString());

        /// Before the fight state is changed. False: the match is not on the screen yet, so it has to be the long way.
        public static bool Begin()
        {
            Short = OmgMain.Playground != null && OmgMain.FrontGameUI != null && OmgMain.MatchPrefabsFactory != null
                    && MainStateMachine.Instance.CurrentState is ReplayFightState;
            return Short;
        }

        public static void End()
        {
            Short = false;
            kept = null;
            LetScreenGo();
        }

        static void LetScreenGo()
        {
            if (holdsScreen) AssetBundleManager.UnloadAssetBundle(ScreenBundle);
            holdsScreen = false;
        }

        // The board forgets its scenery when it is destroyed, so this is a copy. The emotes hang on it: off with them.
        static void Keep()
        {
            try
            {
                var info = loadInfo.GetValue(OmgMain.Playground);
                kept = info == null ? null : (PlaygroundView.LoadParameters)copy.Invoke(info, null);
                foreach (var emotes in new[] { kept?.allyEmotes, kept?.opponentEmotes })
                    if (emotes != null) foreach (var e in emotes) if (e != null) { e.gameObject.SetActive(false); e.transform.SetParent(null, false); }
                AssetBundleManager.LoadAssetBundle(ScreenBundle);   // one more user, so it stays loaded
                holdsScreen = true;
            }
            catch (Exception e) { kept = null; Debug.LogWarning("[KrosPlus] replay: nothing kept for the restart: " + e.Message); }
        }

        internal static IEnumerator TakeDown()
        {
            Keep();
            UICreator.Instance.UnloadUI(ResourcesLoader.UIMenu.FrontGameUI);
            if (OmgMain.MatchTooltipFactory != null) UnityEngine.Object.Destroy(OmgMain.MatchTooltipFactory.gameObject);
            if (OmgMain.Playground != null) UnityEngine.Object.Destroy(OmgMain.Playground.gameObject);
            Replayer.DropLoose();
            yield return null;
            OmgMain.MatchTooltipFactory = null;
            OmgMain.Playground = null;
            OmgMain.FrontGameUI = null;
            OmgMain.ClearFightInfo();
        }

        internal static bool Ready => Short && kept != null;

        // As PrepareFightState.LoadFight does with what it loaded.
        internal static bool Build(FrontGameUI screen, GameObject tooltips)
        {
            var info = kept;
            End();
            try
            {
                var fight = OmgMain.FightInfo;
                screen.setInfo(fight, info);
                OmgMain.FrontGameUI = screen;
                var ground = UnityEngine.Object.Instantiate(OmgMain.MatchPrefabsFactory.PlaygroundView);
                IsoWorld.Setup(!fight.PlayerIsFirst, 5 - (int)fight.FightConfig.BoardSize.y);
                ground.Initialize(info);
                ground.Board.InitializeSpawnArea(FightSide.Allied, fight.Allied.spawnAreaSize, info.allyEnvironmentDefinition);
                ground.Board.InitializeSpawnArea(FightSide.Opponent, fight.Opponent.spawnAreaSize, info.opponentEnvironmentDefinition);
                ground.Board.InitCellPositions();
                UnityEngine.Object.Instantiate(tooltips);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[KrosPlus] replay: the short restart failed, loading the match again: " + e);
                UICreator.Instance.UnloadUI(ResourcesLoader.UIMenu.FrontGameUI);
                if (OmgMain.Playground != null) UnityEngine.Object.Destroy(OmgMain.Playground.gameObject);
                OmgMain.FrontGameUI = null;
                return false;
            }
        }
    }

    public class ReplayFightState : FightState
    {
        static readonly FieldInfo prepareFrame = typeof(FightState).GetField("m_prepareGameFrame", BindingFlags.Instance | BindingFlags.NonPublic);

        public ReplayFightState() { IsSpectator = true; }

        public override ChatOccupation ChatOccupation => Replayer.Occupation;

        protected override FightStateMachine SetupFightStateMachine()
        {
            var machine = gameObject.AddComponent<ReplayFightStateMachine>();
            machine.CreateFightFrame();
            machine.OnTerminated = Replayer.OnFightTerminated;
            return machine;
        }

        protected override IEnumerator Terminate(bool transition, Option<MainStateBehaviour> nextState) =>
            ReplayRestart.Short ? TerminateShort(transition) : base.Terminate(transition, nextState);

        // The same without the loading screen.
        IEnumerator TerminateShort(bool transition)
        {
            (prepareFrame.GetValue(this) as IDisposable)?.Dispose();
            prepareFrame.SetValue(this, null);
            yield return GameEventLogicExecutor.Cancel();
            OmgMain.BoardSynchronizedState = null;
            if (m_fightStateMachine != null) yield return m_fightStateMachine.GotoEndAndTerminate(transition);
            m_fightStateMachine = null;
        }
    }

    public class ReplayFightStateMachine : FightStateMachine
    {
        public override PrepareFightState GotoPrepareFightState() =>
            ReplayRestart.Ready ? Goto<ReplayPrepareState>() : base.GotoPrepareFightState();

        public override PreparePlaygroundFightState GotoPlayground() =>
            Replayer.ShortWay && !(CurrentState is PreparePlaygroundFightState) ? Goto<ReplayPlaygroundState>() : base.GotoPlayground();

        public override EndFightState GotoEndOfFightState() =>
            ReplayRestart.Short && !(CurrentState is EndFightState) ? Goto<ReplayTakeDownState>() : base.GotoEndOfFightState();
    }

    public class ReplayTakeDownState : EndFightState
    {
        public override IEnumerator Enter() { yield break; }
        protected override IEnumerator Terminate(bool transition, FightStateBehaviour nextState) => ReplayRestart.TakeDown();
    }

    public class ReplayPrepareState : PrepareFightState
    {
        bool built;

        public override IEnumerator Enter()
        {
            var ui = UICreator.Instance;
            yield return ui.CreateUIAsync<FrontGameUI>(ResourcesLoader.UIMenu.FrontGameUI, UICreator.CanvasLevel.Board);
            m_frontGameUI = ui.GetUI<FrontGameUI>(ResourcesLoader.UIMenu.FrontGameUI);
            var tooltips = AssetBundleManager.LoadAsset<GameObject>("factories/match_prefab_factories", "MatchTooltipFactory.prefab");
            while (!tooltips.isDone) yield return null;
            built = ReplayRestart.Build(m_frontGameUI, tooltips.GetAsset<GameObject>());
            if (built) ((FightStateMachine)SubStateMachine).FightFrame.SetStep(FightFrame.FightStep.LoadingDone);
            else
            {
                yield return null;
                yield return base.Enter();
            }
        }

        protected override IEnumerator Terminate(bool transition, FightStateBehaviour nextState) =>
            built ? ShowFrontGameUI() : base.Terminate(transition, nextState);
    }

    // The board without its entrance. A new board first parks its tiles far below (the "Init" effect, 1.1 s of game time),
    // and the one that puts them in place is shorter (0.5 s): started together, the tiles would stay below.
    public class ReplayPlaygroundState : PreparePlaygroundFightState
    {
        static readonly FieldInfo animator = typeof(PlaygroundView).GetField("m_animator", BindingFlags.Instance | BindingFlags.NonPublic);

        protected override IEnumerator PlayIntro()
        {
            var ground = OmgMain.Playground;
            var a = (Animator)animator.GetValue(ground);
            float since = Time.unscaledTime;
            bool Parking() { var s = a.GetCurrentAnimatorStateInfo(0); return !s.IsName("Init") || s.normalizedTime < 1f; }
            while (Parking() && Time.unscaledTime - since < 3f) yield return null;
            yield return null;
            while (ReplayTiles.Moving(ground.Board) && Time.unscaledTime - since < 6f) yield return null;
            ground.SkipIntroAnimation();
            yield return null;
            while (ReplayTiles.Moving(ground.Board) && Time.unscaledTime - since < 9f) yield return null;
        }
    }

    static class ReplayTiles
    {
        static readonly BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        static readonly FieldInfo tiles = typeof(Board).GetField("m_cellCollection", Hidden), cells = typeof(BoardCellCollection).GetField("m_cells", Hidden),
                                  moving = typeof(BoardCellCollection).GetField("m_baseHeightEffectsCoroutine", Hidden);

        internal static bool Moving(Board board) => moving.GetValue(tiles.GetValue(board)) != null;

        /// How many tiles are far below the board. A blocked row and a trap lie only a little lower; the first and last 5 are the Dofus'.
        internal static int Below(Board board)
        {
            var all = (BoardCell[])cells.GetValue(tiles.GetValue(board));
            int n = 0;
            for (int i = 5; i < 45; i++) if (all[i].isoObject.LocalIsoPosition.z < -3f) n++;
            return n;
        }
    }
}
