// Earlier matches against the same opponent, from the match history on this computer: how many,
// how many you won, and when and with which god they last played. Shown under the opponent's
// record (OpponentRecord.cs).

using System;
using System.Linq;
using Ankama.Omg.Network;
using Assets.Code.Game.Main;
using UnityEngine;

namespace KrosPlus
{
    public static class MetBefore
    {
        public sealed class Info
        {
            public string Meetings;   // "Met 3 times · you won 2"
            public string Last;       // "Last: Iop, 5 days ago"
        }

        // Read once per match, so the match being played is never counted.
        static FightInfo readFor;
        static Info info;

        // Null when this is the first meeting.
        public static Info For(FightInfo fight)
        {
            if (ReferenceEquals(fight, readFor)) return info;
            readFor = fight; info = null;
            try { info = Read(fight); }
            catch (Exception e) { Debug.LogWarning("[KrosPlus] met before: " + e.Message); }
            return info;
        }

        static Info Read(FightInfo fight)
        {
            using (var db = HistoryDb.Open(readOnly: true))
            {
                if (db == null) return null;
                // Ids are the start time in milliseconds. In a replay, only the matches before it count.
                long now = Replayer.Active ? Replayer.MatchId : (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
                var rows = db.Query(@"SELECT id, result, opponent_god FROM matches
                    WHERE opponent_name = ? AND result IN ('win', 'lose') AND watched = 0 AND opponent_is_ai = 0 AND id < ?
                    ORDER BY id DESC", fight.Opponent.Nickname.Serialize(), now);
                if (rows.Count == 0) return null;
                int won = rows.Count(r => (string)r[1] == "win");
                return new Info
                {
                    Meetings = rows.Count == 1 ? "Met once · you " + (won == 1 ? "won" : "lost")
                                               : "Met " + rows.Count + " times · you won " + won,
                    Last = "Last: " + (rows[0][2] ?? "?") + ", " + Ago(now - (long)rows[0][0]),
                };
            }
        }

        static string Ago(long ms)
        {
            long minutes = ms / 60000, hours = minutes / 60, days = hours / 24;
            if (minutes < 60) return minutes <= 1 ? "just now" : minutes + " minutes ago";
            if (hours < 24) return hours == 1 ? "1 hour ago" : hours + " hours ago";
            return days == 1 ? "1 day ago" : days + " days ago";
        }
    }
}
