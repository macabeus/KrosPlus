using KrosPlus.Sim;
using Xunit;

// Effects that no recorded match has shown yet: each does what the card says, as far as its text goes. A recording that says
// otherwise is right, and its card leaves this file.
public class SimUnrecordedTests
{
    static Game Ready(int p = 0, ulong seed = 3)
    {
        var g = new Game(Deck.Find("ecaflip_hunter").Cards, Deck.Find("iop_tofu").Cards, seed);
        g.Mulligan(0, new int[0]); g.Mulligan(1, new int[0]); g.Start();
        while (g.Active != p) g.Act(GameAction.End);
        foreach (var m in g.Minions.ToList()) g.RemoveFromBoard(m);
        for (int s = 0; s < 2; s++) for (int r = 0; r < Game.ROWS; r++) g.RemovePrism(s, r);
        g.Players[p].Ap = 10;
        g.Players[p].Hand.Clear();
        return g;
    }

    static Minion Put(Game g, int owner, string name, int col, int row, int life = 9, int attack = -1)
    {
        var m = g.Summon(owner, name, new Cell(col, row), appearance: false);
        (m.Life, m.MaxLife, m.Armor) = (life, Math.Max(life, 9), 0);
        if (attack >= 0) g.SetAttack(m, attack);
        return m;
    }

    static Minion Play(Game g, string name, int col = 1, int row = 0, Target target = default)
    {
        int p = g.Active;
        g.AddToHand(p, name);
        g.Act(GameAction.Play(g.Players[p].Hand.Count - 1, Registry.Get(name).IsMinion ? new Cell(col, row) : default, target));
        return g.Minions.FirstOrDefault(m => m.Card == name);
    }

    static void Next(Game g) { int p = g.Active; g.Act(GameAction.End); while (g.Active == p && g.Phase == "play") g.Act(GameAction.End); }
    static void InDeck(Game g, string name, int n) { for (; n > 0; n--) { g.AddToHand(0, name); var c = g.Players[0].Hand.Last(); g.Players[0].Hand.Remove(c); g.Players[0].Deck.Insert(3, c); } }
    static int InHand(Game g, int p, string name) => g.Players[p].Hand.Count(c => c.Name == name);

    [Theory]
    [InlineData("Ush#2", 0)]
    [InlineData("Ush#3", 1)]
    public void Ush_trades_the_Dofus_of_its_row_with_another(string ush, int side)
    {
        var g = Ready();
        var (mine, other) = (g.Dofus[side][1], g.Dofus[side][3]);
        Play(g, ush, 1, 1, Target.Dofus(side, 3));
        Assert.Same(other, g.Dofus[side][1]);
        Assert.Same(mine, g.Dofus[side][3]);
    }

    [Fact]
    public void Lou_brings_prisms_back()
    {
        var g = Ready();
        Play(g, "Lou#1", 1, 0, Target.At(1, 3));
        Assert.Equal(new[] { 3 }, Enumerable.Range(0, 5).Where(r => g.Prisms[0][r]));
        Assert.DoesNotContain(true, g.Prisms[1]);
        g = Ready();
        Play(g, "Lou#3", 1, 0);
        Assert.Equal((4, 5), (g.Prisms[0].Count(x => x), g.Prisms[1].Count(x => x)));          // it stands where the fifth was
    }

    [Fact]
    public void Phaerys_silences_a_row_and_Justice_one_minion()
    {
        var g = Ready();
        var (a, b, c) = (Put(g, 0, "Barry", 3, 2), Put(g, 1, "Barry", 6, 2), Put(g, 1, "Barry", 6, 3));
        Play(g, "Phaerys#1", 1, 0, Target.Row(2));
        Assert.Equal((true, true, false), (a.Silenced, b.Silenced, c.Silenced));
        g = Ready();
        c = Put(g, 1, "Barry", 6, 3, attack: 7);
        Play(g, "Justice#2", 1, 0, c);
        Assert.Equal((true, 3), (c.Silenced, g.AttackOf(c)));
    }

    [Fact]
    public void Cards_that_give_cards()
    {
        var g = Ready();
        Play(g, "Alibert#1");
        Assert.Equal(1, InHand(g, 0, "Blanquette"));
        g = Ready();
        string spell = g.Players[0].Deck.Last(c => !c.Def.IsMinion).Name, first = g.Players[0].Deck.First(c => !c.Def.IsMinion).Name;
        Play(g, "Jahash#3");
        var card = Assert.Single(g.Players[0].Hand);
        Assert.Contains(card.Name, new[] { spell, first });
        Assert.Equal(Math.Max(0, card.Def.Cost - 4), g.CostOf(0, card));
        g = Ready();
        var khan = Put(g, 0, "Khan Karkass#2", 2, 2);
        g.DealDamage(khan, 1);
        Assert.Equal(1, InHand(g, 0, "Fan"));
        g = Ready();
        InDeck(g, "Echo#1", 1);
        g.Destroy(Put(g, 0, "Oropo#1", 2, 2));
        Assert.Equal(1, InHand(g, 0, "Echo#1"));
    }

    [Fact]
    public void Lilotte_charges_for_an_enemy_minion_or_a_prism()
    {
        var g = Ready(1);
        var (one, two) = (Put(g, 0, "Lilotte#1", 2, 2), Put(g, 0, "Lilotte#2", 2, 3));
        Play(g, "Tofu", 8, 0);
        Assert.Equal((3, 2), (one.Col, two.Col));
        g.RespawnPrisms(0, new[] { 0 });
        g.RemovePrism(0, 0, 1);
        Assert.Equal((3, 3), (one.Col, two.Col));
    }

    [Fact]
    public void Julith_hurts_the_enemies_that_come()
    {
        var g = Ready(1);
        Put(g, 0, "Julith Jurgen#1", 2, 2);
        var foe = Play(g, "Comen Goe", 8, 0);
        Assert.Equal(foe.MaxLife - 1, foe.Life);
        Next(g);
        g.Players[0].Ap = 10;
        var mine = Play(g, "Barry", 1, 0);
        Assert.Equal(mine.MaxLife, mine.Life);
    }

    [Fact]
    public void Grougaloragran_heals_all_Dofus_or_goes_back_when_weak()
    {
        var g = Ready(1);
        Put(g, 0, "Grougaloragran#1", 2, 2);
        for (int r = 0; r < 3; r++) g.Dofus[0][r].Life = 3;
        Next(g);
        Assert.Equal(new[] { 4, 4, 4, 5, 5 }, g.Dofus[0].Select(d => d.Life));
        g = Ready();
        var two = Put(g, 0, "Grougaloragran#2", 2, 2, life: 5);
        g.DealDamage(two, 2);
        Assert.True(two.OnBoard);
        g.DealDamage(two, 1);
        Assert.False(two.OnBoard);
        Assert.Equal(1, InHand(g, 0, "Grougaloragran#2"));
    }

    [Fact]
    public void Otomai_and_Goultard_change_into_others()
    {
        var g = Ready();
        var (one, foe) = (Put(g, 0, "Otomai#1", 2, 2), Put(g, 1, "Crackler", 6, 2));
        g.DealDamage(one, 1);
        Assert.Equal(4, g.MinionAt(2, 2).Def.Cost);
        g.Destroy(Put(g, 0, "Otomai#3", 3, 3));
        Assert.Null(g.MinionAt(3, 3));
        Assert.All(g.Minions, m => Assert.Equal(5, m.Def.Cost));
        Assert.Equal(2, g.Minions.Count);
        g = Ready();
        g.Destroy(Put(g, 0, "Goultard#2", 2, 2));
        Assert.Equal("Dark Vlad", g.MinionAt(2, 2).Card);
    }

    [Theory]
    [InlineData("Katar#2")]
    [InlineData("Katar#3")]
    public void Katar_pulls_the_first_enemy_as_its_turn_starts(string katar)
    {
        var g = Ready(1);
        Put(g, 0, katar, 2, 2);
        var foe = Put(g, 1, "Barry", 7, 2);
        foe.EnteredTurn = g.TurnId;                // it does not walk
        Next(g);
        Assert.Equal(3, foe.Col);
    }

    [Fact]
    public void The_cheaper_brothers_do_the_same()
    {
        var g = Ready();
        var poo = Play(g, "Poo#1", 1, 2);
        Assert.True(poo.Col > 1);
        Assert.Equal(0, g.ResistanceOf(poo));
        Put(g, 0, "Echo#1", 1, 4);
        Assert.Equal(1, g.ResistanceOf(poo));
        g = Ready();
        var percedal = Play(g, "Percedal#1", 1, 2);
        Assert.True(percedal.Col > 1);
        Assert.False(g.HasKw(percedal, "first_strike"));
        Put(g, 0, "Cleome#1", 1, 4);
        Assert.True(g.HasKw(percedal, "first_strike"));
        var foe = Put(g, 1, "Crackler", 7, 4, attack: 4);
        Put(g, 0, "Echo#2", 1, 0);
        Assert.Equal(3, g.AttackOf(foe));
        g = Ready();
        for (int r = 0; r < 3; r++) Put(g, 1, "Tofu", 7, r);
        g.AddToHand(0, "Arpagone#1");
        Assert.Equal(2, g.CostOf(0, g.Players[0].Hand[0]));
    }

    [Fact]
    public void Atcham_takes_nothing_from_spells()
    {
        var g = Ready();
        var atcham = Put(g, 1, "Atcham#1", 6, 2);
        g.DealDamage(atcham, 3, "Burning Arrow");
        Assert.Equal(9, atcham.Life);
        g.DealDamage(atcham, 3, Put(g, 0, "Barry", 3, 3));
        Assert.Equal(6, atcham.Life);
    }

    [Fact]
    public void What_the_dying_leave()
    {
        var g = Ready();
        g.Destroy(Put(g, 0, "Whispered Crackler", 2, 2));
        Assert.Equal("Infantry Whisperers", g.MinionAt(2, 2).Card);
        g.Destroy(Put(g, 0, "Remington Smisse#1", 3, 3));
        Assert.True(g.Objects.Has(new Cell(3, 3)));
        Assert.Equal("Bomb", g.Objects.Items().Single(x => x.Item1 == new Cell(3, 3)).Item2.Name);
        g.Destroy(Put(g, 0, "Treechnid", 4, 1));
        Assert.Equal(2, g.Minions.Count(m => m.Card == "Arachnee" && m.Owner == 0));
        g.Destroy(Put(g, 0, "Male Gobball", 5, 4));
        Assert.Equal(new[] { 4 }, Enumerable.Range(0, 5).Where(r => g.Prisms[0][r]));
        g = Ready();
        var (mine, foe) = (Put(g, 0, "Barry", 2, 0, life: 5), Put(g, 1, "Barry", 7, 0));
        g.Destroy(Put(g, 0, "Pig", 3, 3));
        Assert.Equal((6, 9), (mine.Life, foe.Life));
        g.Destroy(Put(g, 0, "Infernal Wabbit", 3, 3));
        Assert.Equal((5, 8), (mine.Life, foe.Life));
        Put(g, 0, "Tofu", 1, 1); Put(g, 0, "Tofu", 1, 2);
        int tofus = g.CountTag(0, "tofu");
        g.Destroy(Put(g, 0, "Explosive Tofu", 3, 3));
        Assert.Equal((2, 5, 8 - tofus), (tofus, mine.Life, foe.Life));
    }

    [Fact]
    public void What_comes_with_others_and_with_turns()
    {
        var g = Ready();
        var (tofurby, spider) = (Put(g, 0, "Tofurby", 2, 0), Put(g, 0, "Arachnoplasm", 2, 1));
        Play(g, "Tofu", 1, 3);
        Assert.Equal(1, tofurby.Armor);
        int attack = g.AttackOf(spider);
        g.ReturnToHand(Put(g, 1, "Barry", 7, 0));
        Assert.Equal((attack + 1, 1), (g.AttackOf(spider), spider.Armor));
        g = Ready(1);
        Put(g, 0, "Magischnek", 2, 0);
        var (foe, mine) = (Put(g, 1, "Barry", 7, 0), Put(g, 0, "Barry", 2, 4));
        Play(g, "Iop's Strength", target: foe);
        Assert.Equal((8, 9), (foe.Life, mine.Life));
        g = Ready(1);
        Put(g, 0, "Ancestral Blibli", 1, 0);
        var other = Put(g, 0, "Barry", 1, 2);
        Next(g);
        Assert.Equal(3, other.Col);
        Assert.Equal(1, g.Minions.First(m => m.Card == "Ancestral Blibli").Col);
    }

    [Fact]
    public void What_a_final_blow_brings()
    {
        Game g;
        (Game, Minion) Kill(string killer, string prey = "Tofu")
        {
            g = Ready();
            var me = Put(g, 0, killer, 4, 2, attack: 9);
            me.EnteredTurn = -5;
            Put(g, 1, prey, 5, 2, life: 1, attack: 0);
            g.Act(GameAction.End);
            return (g, me);
        }
        Assert.Equal(1, InHand(Kill("Qilby#3").Item1, 0, "Tofu"));
        g = Ready();
        InDeck(g, "Small Chest", 3);
        var king = Put(g, 0, "Clustus, King of Bonta", 4, 2, attack: 9);
        king.EnteredTurn = -5;
        Put(g, 1, "Barry", 5, 2, life: 1, attack: 0);
        g.Act(GameAction.End);
        Assert.Equal(2, InHand(g, 0, "Small Chest"));
        Assert.Contains(Kill("Miliboowolf").Item1.Minions, m => m.Card == "Miliboowerewolf" && m.Owner == 0);
    }
}
