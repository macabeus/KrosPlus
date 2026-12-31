namespace KrosPlus.Cli;

// The mod's features. Keep the keys in step with mod/src/Settings.cs.
public sealed record Feature(string Key, string Title, string Help);

public static class Features
{
    public static readonly IReadOnlyList<Feature> All = new[]
    {
        new Feature("cardTracker", "Card tracker",
            "Click your pile or press F7: the cards left in it, the next-card odds, and minions put back on top or at the bottom. Also the number of cards in each hand."),
        new Feature("opponentHand", "Opponent's hand",
            "A tag on each card in the opponent's hand: turn drawn, and what it is when that is public. Known cards are drawn face up, with a large copy on hover. F8 hides both."),
        new Feature("opponentPanel", "Opponent panel",
            "A panel at the top left: the opponent's hand card by card, their pile size, and the cards they will draw next (Paws Off, Indie) or last (crossed the border). F8 hides it."),
        new Feature("opponentInfo", "Opponent info",
            "On the versus screen and when you point at their name: the opponent's win rate, games played, and your earlier matches against them. \"AI\" beside the name when it is the computer."),
        new Feature("history", "Match history",
            "Saves every match on this computer, with a button in the main menu to see, replay and review them. See: krosplus history"),
    };

    public static Feature? Find(string key) =>
        All.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase));
}
