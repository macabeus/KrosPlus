// The opponent's record: their win rate and games played, "54% · 812 games". The server sends
// every player's career wins and losses when a match starts (the game shows them only when that
// player sends the "%1 wins / %2 losses" quick chat). KrosPlus shows them under the opponent's
// name on the versus screen, and when you point at their name during the match. Not for the AI,
// whose numbers mean nothing. Earlier matches against them (MetBefore.cs) go below it.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Assets.Code.Game.Main;
using UnityEngine;
using UnityEngine.UI;

namespace KrosPlus
{
    public static class OpponentRecord
    {
        // The lines the settings ask for, or null when there is nothing to show.
        public static string Lines(FightInfo fight)
        {
            var record = Text(fight);
            if (record == null) return null;
            var lines = new List<string>();
            if (Settings.OpponentRecord) lines.Add(record);
            var met = Settings.MetBefore ? MetBefore.For(fight) : null;
            if (met != null) { lines.Add(met.Meetings); lines.Add(met.Last); }
            return lines.Count == 0 ? null : string.Join("\n", lines);
        }

        // Null when there is nothing to show: no match, or the computer.
        static string Text(FightInfo fight)
        {
            if (fight == null || fight.Opponent == null) return null;
            try { if (fight.OpponentIsIA || fight.OpponentIsHiddenIA) return null; } catch { }
            int wins = fight.Opponent.VictoryCount, losses = fight.Opponent.DefeatCount, games = wins + losses;
            if (games <= 0) return "0 games";
            int pct = Mathf.RoundToInt(100f * wins / games);
            return pct + "% · " + games.ToString("N0", CultureInfo.InvariantCulture) + (games == 1 ? " game" : " games");
        }
    }

    public partial class ReplayUI
    {
        // Flags spelled out: Field lives in another file of this class, and static initialisers of
        // different files run in no fixed order (it could still be empty here).
        static readonly FieldInfo opponentInfosField = typeof(WaitOpponentVersusUI).GetField("m_opponentInfos", BindingFlags.Instance | BindingFlags.NonPublic);

        // On the versus screen: lines under the opponent's name plate, a copy of the name's text
        // (the game's font, outline and shadow), so it fades in and out with the plate.
        string versusState;

        void UpdateVersus()
        {
            if (!Settings.OpponentRecord && !Settings.MetBefore) return;
            var fight = OmgMain.FightInfo;
            if (fight == null || UICreator.Instance == null) { versusState = null; return; }
            var text = AddVersusLine(fight, out var why);
            if (why != versusState) { versusState = why; Debug.Log("[KrosPlus] versus: " + why + (text != null ? " (" + text.Replace("\n", " | ") + ")" : "")); }
        }

        // Returns the line once added; why says what it waits for.
        string AddVersusLine(FightInfo fight, out string why)
        {
            // The game keeps its versus screen while the match loads, and unloads it after.
            var versus = UICreator.Instance.GetUI<WaitOpponentVersusUI>(ResourcesLoader.UIMenu.WaitOpponentVersusUI);
            if (versus == null) { why = "no versus screen"; return null; }
            if (!versus.gameObject.activeInHierarchy) { why = "versus screen hidden"; return null; }
            var infos = opponentInfosField?.GetValue(versus) as WaitOpponentVersusUI.PlayerInfos;
            var name = infos?.m_nickname;
            // The name is written when the opponent is known; before that the screen is still searching.
            if (name == null) { why = "no name field"; return null; }
            if (name.text != fight.OpponentNickname) { why = "waiting for the opponent's name"; return null; }
            var plate = name.transform.parent;
            if (plate == null) { why = "no plate"; return null; }
            var text = OpponentRecord.Lines(fight);
            if (text == null) { why = "nothing to show (AI, or a first meeting)"; return null; }
            if (plate.Find("KrosPlus record") != null) { why = "added"; return text; }

            var line = Instantiate(name.gameObject, plate, false);
            line.name = "KrosPlus record";
            // Only the text and its outline and shadow stay: no translator, no layout element.
            foreach (var mb in line.GetComponents<MonoBehaviour>())
                if (!(mb is Graphic) && !(mb is BaseMeshEffect)) DestroyImmediate(mb);
            var t = line.GetComponent<Text>();
            t.text = text;
            t.fontSize = Mathf.RoundToInt(name.fontSize * 0.8f);
            t.alignment = TextAnchor.UpperCenter;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            var rt = line.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 0f); rt.anchorMax = new Vector2(1f, 0f); rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(0f, t.fontSize * 1.4f * text.Split('\n').Length); rt.anchoredPosition = new Vector2(0f, -6f);
            why = "added";
            return text;
        }
    }

    public partial class Overlay
    {
        static bool RectScreenRect(RectTransform rt, out Rect r)
        {
            var cam = Faces.CameraFor(rt);
            var corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            foreach (var c in corners)
            {
                var p = RectTransformUtility.WorldToScreenPoint(cam, c);
                x0 = Mathf.Min(x0, p.x); y0 = Mathf.Min(y0, p.y); x1 = Mathf.Max(x1, p.x); y1 = Mathf.Max(y1, p.y);
            }
            r = Rect.MinMaxRect(x0, y0, x1, y1);
            return r.width > 1f && r.height > 1f;
        }

        // During the match: the record under the opponent's name while the pointer is on its box.
        void DrawRecordHover(FightInfo fight)
        {
            var name = OmgMain.FrontGameUI.OpponentInfo?.NickName;
            if (name == null || !name.gameObject.activeInHierarchy) return;
            // The whole box behind the name (NickNameBg), not only its letters.
            var boxRt = name.transform.parent as RectTransform;
            Rect tr;
            if (boxRt == null || boxRt.GetComponent<Image>() == null || !RectScreenRect(boxRt, out tr))
                if (!TextScreenRect(name, out tr)) return;
            if (!tr.Contains(Input.mousePosition)) return;
            var text = OpponentRecord.Lines(fight);
            if (text == null) return;
            var content = new GUIContent(text);
            var sz = box.CalcSize(content);
            float x = tr.center.x / scale - sz.x / 2f, y = (Screen.height - tr.yMin) / scale + 6f;
            var r = new Rect(Mathf.Clamp(x, 4f, W - sz.x - 4f), Mathf.Clamp(y, 2f, H - sz.y - 2f), sz.x, sz.y);
            GUI.Box(r, GUIContent.none);
            GUI.Label(r, content, box);
        }
    }
}
