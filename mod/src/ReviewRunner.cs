// The review of a finished match, made by the simulator inside the game (sim/Review) and kept in the
// match history, so a match is reviewed once. It works on up to four threads of its own while the replay
// runs. In the game's Mono they all wait for one lock to make an object, so the simulator makes few (Game.Borrow); six were slower than four.
//
// Finished matches only. The same during a match would be cheating: Start asks the history for the
// result, and the work stops when a match begins.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Assets.Code.Game.Main;
using KrosPlus.Sim.Review;
using Debug = UnityEngine.Debug;

namespace KrosPlus
{
    static class ReviewRunner
    {
        public static long MatchId { get; private set; }
        public static MatchReview Result { get; private set; }
        public static string Error { get; private set; }
        public static bool Working => MatchId != 0 && Result == null && Error == null;
        /// Decisions done and to do; 0 of 0 while the match is still being read.
        public static int Finished => work?.Finished ?? 0;
        public static int Total => work?.Total ?? 0;

        static volatile Reviewer work;
        static volatile string failed;
        static Stopwatch clock;
        static int run;

        /// The moments known so far.
        public static List<Moment> Moments => Result != null ? Result.Moments : work?.Ready() ?? new List<Moment>();
        /// All decisions of the match, judged or not; empty while it is being read.
        public static List<(int Turn, int Seq, int End)> Plan => Result != null ? Result.Moments.Select(m => (m.Turn, m.Seq, m.End)).ToList() : work?.Plan ?? new List<(int, int, int)>();
        public static int Me => Result?.Me ?? me;
        static volatile int me;

        static volatile List<Learned> learned = new List<Learned>();
        static long learnedOf;
        /// What the dice, draws and Dofus of the match told the player; empty until it is read.
        public static List<Learned> Learned => learned;

        static void ReadLearned(long match)
        {
            if (learnedOf == match) return;
            learnedOf = match;
            learned = new List<Learned>();
            new Thread(() =>
            {
                try
                {
                    using (var db = HistoryDb.Open(readOnly: true))
                    {
                        int mine = Convert.ToInt32(db.Scalar("SELECT my_index FROM matches WHERE id = ?", match) ?? 0L);
                        var all = Sim.Review.Learned.Of(db.Query("SELECT seq, json FROM messages WHERE match_id = ? AND json LIKE '%\"events\"%' ORDER BY seq", match).Select(x => (Convert.ToInt32(x[0]), (string)x[1])), mine);
                        if (learnedOf == match) learned = all;
                    }
                }
                catch (Exception e) { Debug.LogWarning("[KrosPlus] review, what was learned: " + e.Message); }
            }) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "match review" }.Start();
        }

        /// The saved review of a match, if there is one.
        static bool Load(long match)
        {
            if (MatchId == match && Error == null) return Result != null;
            Stop();
            try
            {
                using (var db = HistoryDb.Open(readOnly: true))
                {
                    if (db == null || Convert.ToInt64(db.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'reviews'")) == 0) return false;
                    if (!(db.Scalar("SELECT data FROM reviews WHERE match_id = ? AND engine = ?", match, MatchReview.Engine) is string data)) return false;
                    Result = MatchReview.FromJson(data);
                    MatchId = match;
                    return true;
                }
            }
            catch (Exception e) { Debug.LogWarning("[KrosPlus] review read: " + e.Message); return false; }
        }

        /// Shows the saved review, or makes it.
        public static void Start(long match)
        {
            ReadLearned(match);
            if (MatchId == match && Error == null || Load(match)) return;
            Stop();
            MatchId = match;
            clock = Stopwatch.StartNew();
            int mine = ++run;
            // Reading and rebuilding the match takes a moment too.
            new Thread(() =>
            {
                try
                {
                    Reviewer r;
                    using (var db = HistoryDb.Open(readOnly: true))
                    {
                        var row = db.Query("SELECT my_index, deck_cards, result FROM matches WHERE id = ? AND result IS NOT NULL AND watched = 0 AND rejoined = 0", match).FirstOrDefault();
                        if (row == null || !(row[1] is string deck)) { if (mine == run) failed = "This match cannot be reviewed: your deck or the result is not saved."; return; }
                        me = Convert.ToInt32(row[0] ?? 0L);
                        var cards = new List<int>();
                        foreach (Match m in Regex.Matches(deck, "\\{\"id\":(\\d+),.*?\"count\":(\\d+)\\}")) for (int i = int.Parse(m.Groups[2].Value); i > 0; i--) cards.Add(int.Parse(m.Groups[1].Value));
                        var messages = db.Query("SELECT seq, COALESCE(turn, 0), type, json FROM messages WHERE match_id = ? AND json IS NOT NULL ORDER BY seq", match)
                            .Select(x => (Convert.ToInt32(x[0]), Convert.ToInt32(x[1]), (string)x[2], (string)x[3])).ToList();
                        r = new Reviewer(messages, me, cards, (string)row[2] == "win" ? true : (string)row[2] == "lose" ? false : (bool?)null,
                            Sim.Review.MetDecks.Book(db.Query(Sim.Review.MetDecks.Sql, match, match).Select(x => (Convert.ToInt64(x[0]), (string)x[1], Convert.ToInt32(x[2] ?? 0L), Convert.ToInt32(x[3]))).ToList()));
                    }
                    if (mine != run) return;
                    work = r;
                    r.Start(Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2)));
                }
                catch (Exception e) { Debug.LogWarning("[KrosPlus] review: " + e); if (mine == run) failed = "This match could not be reviewed."; }
            }, 4 * 1024 * 1024) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "match review" }.Start();
        }

        public static void Stop()
        {
            run++;
            work?.Stop();
            work = null;
            failed = null;
            MatchId = 0; Result = null; Error = null;
        }

        /// Every frame.
        public static void Update()
        {
            if (!Working) return;
            if (!Replayer.Active && MainStateMachine.Instance?.CurrentState is FightState) { Debug.Log("[KrosPlus] review stopped: a match began"); Stop(); return; }
            if (failed != null) { Error = failed; failed = null; return; }
            var w = work;
            if (w == null) return;
            w.Watching = Replayer.Active ? Replayer.Seq : 0;
            if (w.Error != null) { Debug.LogWarning("[KrosPlus] review: " + w.Error); Error = "This match could not be reviewed."; return; }
            if (!(w.Result is MatchReview r)) return;
            Result = r;
            work = null;
            long id = MatchId;
            string data = r.ToJson(), at = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
            HistoryDb.Post(db => db.Run("INSERT OR REPLACE INTO reviews(match_id, engine, made_at, data) VALUES (?,?,?,?)", id, MatchReview.Engine, at, data));
            Debug.Log("[KrosPlus] review of match " + id + ": " + r.Moments.Count + " decisions, " + r.Moments.Count(m => m.Bad || m.Good) + " marked, in " + clock.Elapsed.TotalSeconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " s");
        }
    }
}
