// Which KrosPlus features are on. Kept in KrosPlus.json beside KrosPlus.dll (the game's Managed
// folder), so the installer, its GUI and the in-game window (the gear menu's KROSPLUS item,
// SettingsUI.cs) all change the same file. The file is checked every two seconds: a change made
// outside the game applies without a restart.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace KrosPlus
{
    public sealed class Feature
    {
        public string Key, Title, Help;
        public bool On;
    }

    public static class Settings
    {
        // Keep the keys in step with cli/Features.cs.
        public static readonly List<Feature> All = new List<Feature>
        {
            new Feature { Key = "deckTracker", Title = "Deck tracker", On = true,
                Help = "Click your pile or press F7: the cards left in it, the next-card odds, and minions put back on top or at the bottom." },
            new Feature { Key = "opponentHand", Title = "Opponent hand tags", On = true,
                Help = "A tag on each card in the opponent's hand: turn drawn, Curses, cards given by public effects, Orb fusions. F8 hides them." },
            new Feature { Key = "revealedFaces", Title = "Revealed cards", On = true,
                Help = "Known cards in the opponent's hand drawn face up, with a large copy on hover." },
            new Feature { Key = "opponentPanel", Title = "Opponent panel", On = true,
                Help = "A panel at the top left: the opponent's hand card by card, their pile size, and the cards they will draw next (Paws Off, Indie) or last (crossed the border). F8 hides it." },
            new Feature { Key = "aiNote", Title = "AI note", On = true,
                Help = "\"AI\" beside the opponent's name when it is the computer, hidden AI matches included." },
            new Feature { Key = "opponentRecord", Title = "Opponent record", On = true,
                Help = "The opponent's win rate and games played, on the versus screen and when you point at their name." },
            new Feature { Key = "metBefore", Title = "Met before", On = true,
                Help = "Your earlier matches against this opponent, from the match history: how many, your wins, and their last god, below their record." },
            new Feature { Key = "handCounter", Title = "Hand sizes", On = true,
                Help = "The number of cards in each hand, on a small card stack: yours left of your hand, the opponent's right of theirs." },
            new Feature { Key = "history", Title = "Match history", On = true,
                Help = "Saves every match on this computer, with a button in the main menu to see and replay them." },
            new Feature { Key = "replayHidden", Title = "Hidden cards in replays", On = true,
                Help = "In a replay of a finished match, shows the cards in the opponent's hand that they play or reveal later. Never during a match." },
        };

        public static bool DeckTracker => Get("deckTracker");
        public static bool OpponentHand => Get("opponentHand");
        public static bool RevealedFaces => Get("revealedFaces");
        public static bool OpponentPanel => Get("opponentPanel");
        public static bool AiNote => Get("aiNote");
        public static bool OpponentRecord => Get("opponentRecord");
        public static bool MetBefore => Get("metBefore");
        public static bool HandCounter => Get("handCounter");
        public static bool MatchHistory => Get("history");
        public static bool ReplayHidden => Get("replayHidden");

        static bool Get(string key) { var f = All.Find(x => x.Key == key); return f == null || f.On; }

        static string path;
        static DateTime stamp;
        static float nextPoll;

        public static string FilePath
        {
            get
            {
                if (path != null) return path;
                string dir = null;
                try { dir = Path.GetDirectoryName(typeof(Settings).Assembly.Location); } catch { }
                if (string.IsNullOrEmpty(dir)) dir = Application.persistentDataPath;
                return path = Path.Combine(dir, "KrosPlus.json");
            }
        }

        // Reads the file when it changed since the last read. Unknown keys are ignored and missing
        // ones keep their value, so an older or newer file still works.
        public static void Poll()
        {
            if (Time.unscaledTime < nextPoll) return;
            nextPoll = Time.unscaledTime + 2f;
            try
            {
                if (!File.Exists(FilePath)) return;
                var t = File.GetLastWriteTimeUtc(FilePath);
                if (t == stamp) return;
                stamp = t;
                Parse(File.ReadAllText(FilePath));
                Debug.Log("[KrosPlus] settings: " + string.Join(", ", All.Select(f => f.Key + "=" + f.On)));
            }
            catch (Exception e) { Debug.LogWarning("[KrosPlus] settings: " + e.Message); }
        }

        public static void Parse(string json)
        {
            foreach (Match m in Regex.Matches(json, "\"(\\w+)\"\\s*:\\s*(true|false)"))
            {
                var f = All.Find(x => x.Key == m.Groups[1].Value);
                if (f != null) f.On = m.Groups[2].Value == "true";
            }
        }

        public static string ToJson()
        {
            var sb = new StringBuilder("{\n  \"features\": {\n");
            for (int i = 0; i < All.Count; i++)
                sb.Append("    \"").Append(All[i].Key).Append("\": ").Append(All[i].On ? "true" : "false").Append(i + 1 < All.Count ? ",\n" : "\n");
            return sb.Append("  }\n}\n").ToString();
        }

        public static void Save()
        {
            try
            {
                File.WriteAllText(FilePath, ToJson());
                stamp = File.GetLastWriteTimeUtc(FilePath);
            }
            catch (Exception e) { Debug.LogWarning("[KrosPlus] settings: " + e.Message); }
        }
    }
}
