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
        // Keep the keys in step with cli/Features.cs. A new feature joins one of these; it gets its own
        // switch only when it takes noticeable room on the screen.
        public static readonly List<Feature> All = new List<Feature>
        {
            new Feature { Key = "cardTracker", Title = "Card tracker", On = true,
                Help = "Click your pile or press F7: the cards left in it, the next-card odds, and minions put back on top or at the bottom. Also the number of cards in each hand." },
            new Feature { Key = "opponentHand", Title = "Opponent's hand", On = true,
                Help = "A tag on each card in the opponent's hand: turn drawn, and what it is when that is public. Known cards are drawn face up, with a large copy on hover. F8 hides both." },
            new Feature { Key = "opponentPanel", Title = "Opponent panel", On = true,
                Help = "A panel at the top left: the opponent's hand card by card, their pile size, and the cards they will draw next (Paws Off, Indie) or last (crossed the border). F8 hides it." },
            new Feature { Key = "opponentInfo", Title = "Opponent info", On = true,
                Help = "On the versus screen and when you point at their name: the opponent's win rate, games played, and your earlier matches against them. \"AI\" beside the name when it is the computer." },
            new Feature { Key = "history", Title = "Match history", On = true,
                Help = "Saves every match on this computer, with a button in the main menu to see, replay and review them." },
        };

        public static bool CardTracker => Get("cardTracker");
        public static bool OpponentHand => Get("opponentHand");
        public static bool OpponentPanel => Get("opponentPanel");
        public static bool OpponentInfo => Get("opponentInfo");
        public static bool MatchHistory => Get("history");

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
        // ones keep their value.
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
