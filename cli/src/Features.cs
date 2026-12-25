namespace KrosPlus.Cli;

// The mod's features. Keep the keys in step with mod/src/Settings.cs.
public sealed record Feature(string Key, string Title, string Help);

public static class Features
{
    public static readonly IReadOnlyList<Feature> All = new[]
    {
        new Feature("deckTracker", "Deck tracker",
            "Click your pile or press F7: the cards left in it, the next-card odds, and minions put back on top or at the bottom."),
        new Feature("opponentHand", "Opponent hand tags",
            "A tag on each card in the opponent's hand: turn drawn, Curses, cards given by public effects, Orb fusions. F8 hides them."),
        new Feature("revealedFaces", "Revealed cards",
            "Known cards in the opponent's hand drawn face up, with a large copy on hover. Needs the opponent hand tags."),
        new Feature("opponentPanel", "Opponent panel",
            "A panel at the top left: the opponent's hand card by card, their pile size, and the cards they will draw next (Paws Off, Indie) or last (crossed the border). F8 hides it."),
        new Feature("aiNote", "AI note",
            "\"AI\" beside the opponent's name when it is the computer, hidden AI matches included."),
        new Feature("opponentRecord", "Opponent record",
            "The opponent's win rate and games played, on the versus screen and when you point at their name."),
        new Feature("metBefore", "Met before",
            "Your earlier matches against this opponent, from the match history: how many, your wins, and their last god, below their record."),
        new Feature("handCounter", "Hand sizes",
            "The number of cards in each hand, on a small card stack: yours left of your hand, the opponent's right of theirs."),
        new Feature("history", "Match history",
            "Saves every match on this computer, with a button in the main menu to see and replay them. See: krosplus history"),
        new Feature("replayHidden", "Hidden cards in replays",
            "In a replay of a finished match, shows the cards in the opponent's hand that they play or reveal later. Never during a match."),
    };

    public static Feature? Find(string key) =>
        All.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase));
}
