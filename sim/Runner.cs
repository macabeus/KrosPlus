#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim
{
    /// <summary>A play a player chose: Reserve first if UseReserve, then Action with Choices.</summary>
    public sealed class Pick { public bool UseReserve; public GameAction Action; public int[] Choices; }

    /// <summary>
    /// Whoever plays a side: the bot, or something of yours. It never gets the match itself, only what its side
    /// may know of it (Game.SeenBy), and may do with that copy what it likes.
    /// </summary>
    public interface IPlayer
    {
        /// <summary>The hand indices to replace.</summary>
        List<int> Mulligan(Game view, int p);
        /// <summary>Called before the first Decide of each turn of p.</summary>
        void NewTurn();
        /// <summary>The next play, or null to end the turn. Called again after every play.</summary>
        Pick Decide(Game view, int p);
    }

    /// <summary>Ends every turn at once: a punching bag for tests.</summary>
    public sealed class PassPlayer : IPlayer
    {
        public List<int> Mulligan(Game view, int p) => new List<int>();
        public void NewTurn() { }
        public Pick Decide(Game view, int p) => null;
    }

    /// <summary>The referee: it asks the players, and plays what they answer.</summary>
    public static class Runner
    {
        internal const int PLAYS = 40;                                    // in one turn; more is a player going round in circles

        /// <summary>Play a match to its end. openHands[p]: player p sees the other hand, to measure what that is worth.</summary>
        public static Game Play(Game game, IPlayer first, IPlayer second, bool check = false, bool[] openHands = null)
        {
            game.Check = check;
            var players = new[] { first, second };
            bool Open(int p) => openHands != null && openHands[p];
            if (game.Phase == "mulligan")
            {
                for (int p = 0; p < 2; p++) if (!game.MulliganDone[p]) game.Mulligan(p, players[p].Mulligan(game.SeenBy(p, Open(p)), p));
                game.Start();
            }
            for (int n = 0; game.Phase == "play" && n < 20000; n++) TakeTurn(game, players[game.Active], Open(game.Active));
            return game;
        }

        /// <summary>The whole turn of the active player, its end included.</summary>
        public static void TakeTurn(Game game, IPlayer player, bool openHand = false)
        {
            foreach (var _ in Steps(game, player, null, openHand)) { }
        }

        /// <summary>The same, one play at a time. refused is told of a play the rules do not allow, which ends the turn: the
        /// player could not know better, or is wrong about the rules.</summary>
        public static IEnumerable<bool> Steps(Game game, IPlayer player, Action<string> refused = null, bool openHand = false)
        {
            int p = game.Active;
            bool Mine() => game.Phase == "play" && game.Active == p;
            if (!Mine()) yield break;
            player.NewTurn();
            for (int n = 0; n < PLAYS && Mine(); n++)
            {
                var pick = player.Decide(game.SeenBy(p, openHand), p);
                if (pick == null) break;
                try
                {
                    if (pick.UseReserve) game.Act(GameAction.Reserve);
                    game.Act(pick.Action, pick.Choices);
                }
                catch (IllegalPlayException e)
                {
                    if (game.Stats != null) game.Stats[p].Refused++;
                    if (game.Logging) game.Ev($"    <{p}> tried \"{pick.Action}\": {e.Message}");
                    refused?.Invoke(e.Message);
                    break;
                }
                yield return true;
            }
            if (!Mine()) yield break;
            game.Act(GameAction.End);
            yield return true;
        }
    }

    public partial class Game
    {
        const string UNKNOWN = "Comen Goe";                      // stands for a card that a player does not know

        /// <summary>
        /// The match as player p may know it, to think with: a copy where the other hand and deck are blank, except the
        /// cards both have seen, the other side's hidden Dofus are dealt again, and both decks are in another order. The same knowledge gives
        /// the same view, whatever is hidden. openHand: with the other hand face up.
        /// </summary>
        public Game SeenBy(int p, bool openHand = false) => SeenBy(p, openHand, false);

        /// <summary>lent: a borrowed copy, to Return.</summary>
        internal Game SeenBy(int p, bool openHand, bool lent)
        {
            ulong own = Rng.Light(Seed * 2 + (ulong)p).Bits();   // the seed of the match would tell the shuffles
            var v = lent ? Borrow(own * 31 + (ulong)TurnId) : Clone(own * 31 + (ulong)TurnId);
            v.Seed = own;
            PlayerState me = v.Players[p], them = v.Players[1 - p];
            int blank = 0;
            void Hide(Card c)
            {
                c.Uid = --blank;                                 // the numbers follow the deck list
                if (c.Shown) return;
                (c.Name, c.CostSet, c.CostDelta, c.DearerBy, c.FreeOn, c.Held) = (UNKNOWN, null, 0, 0, -1, 0);
            }
            foreach (var c in them.Hand) { if (openHand) c.Shown = true; Hide(c); }
            // Sorted before the shuffle, which would else carry the true order along.
            List<Card> Mixed(List<Card> deck)
            {
                deck.Sort(byName);
                v.Rng.Shuffle(deck);
                return deck;
            }
            var theirs = them.Deck;
            foreach (var c in theirs) if (c.Shown) { theirs = theirs.OrderBy(x => x.Shown ? 0 : 1).ThenBy(x => x.Shown ? x.Name : "", StringComparer.Ordinal).ToList(); break; }
            foreach (var c in theirs) Hide(c);
            v.Rng.Shuffle(theirs);
            them.Deck = theirs;
            me.Deck = Mixed(me.Deck);
            var hidden = v.Dofus[1 - p].Where(d => !d.Revealed && !d.Destroyed).ToList();
            var real = hidden.Select(d => d.Real).OrderBy(r => r).ToList();
            v.Rng.Shuffle(real);
            for (int i = 0; i < hidden.Count; i++) hidden[i].Real = real[i];
            return v;
        }

        static readonly Comparison<Card> byName = (a, b) => string.CompareOrdinal(a.Name, b.Name) is var x && x != 0 ? x : a.Uid.CompareTo(b.Uid);

        /// <summary>Shuffle a deck. Nobody can tell any more which card is where.</summary>
        public void Reshuffle(int p)
        {
            Rng.Shuffle(Players[p].Deck);
            foreach (var c in Players[p].Deck) c.Shown = false;
        }
    }
}
