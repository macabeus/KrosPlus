using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using KrosPlus.Sim;
using Xunit;

// The look-aheads use the objects of finished ones again (Game.Lend, Renew, Fill). These tests go over every field there is, so a new one that is
// not reset or copied fails here, and not as a strange play once in a thousand matches.
public class SimPoolTests
{
    const BindingFlags ALL = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    static object Call(object on, string name, params object?[] args) =>
        on.GetType().GetMethods(ALL).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(on, args)!;

    /// <summary>Something else than what a new object has in a field of this type.</summary>
    static object? Other(Type t, object? now)
    {
        if (t == typeof(bool)) return !(bool)now!;
        if (t == typeof(int)) return (int)now! + 7;
        if (t.IsPrimitive) return Convert.ChangeType(7, t);
        if (t.IsEnum) return Enum.ToObject(t, 1);
        if (t == typeof(int?)) return 7;
        if (t == typeof(string)) return "Nox#2";
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Nullable<>)) return Other(t.GetGenericArguments()[0], Activator.CreateInstance(t.GetGenericArguments()[0]));
        if (t.IsValueType)
        {
            object box = now ?? Activator.CreateInstance(t)!;
            foreach (var f in t.GetFields(ALL)) f.SetValue(box, Other(f.FieldType, f.GetValue(box)));
            return box;
        }
        if (t.IsArray) return Array.CreateInstance(t.GetElementType()!, 1);
        if (typeof(Delegate).IsAssignableFrom(t)) return System.Linq.Expressions.Expression.Lambda(t, Body(t), Parameters(t)).Compile();
        if (t.GetConstructor(Type.EmptyTypes) != null) return Activator.CreateInstance(t);
        return RuntimeHelpers.GetUninitializedObject(t);
    }
    static System.Linq.Expressions.ParameterExpression[] Parameters(Type t) => t.GetMethod("Invoke")!.GetParameters().Select(p => System.Linq.Expressions.Expression.Parameter(p.ParameterType)).ToArray();
    static System.Linq.Expressions.Expression Body(Type t) => System.Linq.Expressions.Expression.Default(t.GetMethod("Invoke")!.ReturnType);

    static void Spoil(object o, params string[] but)
    {
        foreach (var f in o.GetType().GetFields(ALL)) if (!but.Contains(f.Name)) f.SetValue(o, Other(f.FieldType, f.GetValue(o)));
    }

    /// <summary>A field in words: two that mean the same read the same. Empty lists are as good as none.</summary>
    static string Tell(object? x, int depth = 0)
    {
        if (x == null) return "-";
        var t = x.GetType();
        if (x is string || t.IsPrimitive || t.IsEnum) return x.ToString()!;
        if (x is Delegate || depth > 4) return t.Name;
        if (x is CardDef d) return d.Name;
        if (x is IDictionary map) return map.Count == 0 ? "-" : string.Join(",", map.Keys.Cast<object>().Select(k => k + "=" + Tell(map[k], depth + 1)).OrderBy(s => s, StringComparer.Ordinal));
        if (x is IEnumerable all) { var each = all.Cast<object?>().Select(y => Tell(y, depth + 1)).ToList(); return each.Count == 0 ? "-" : "[" + string.Join(",", each) + "]"; }
        if (x is Minion or Game && depth > 0) return t.Name;
        return "{" + string.Join(" ", t.GetFields(ALL).Where(f => f.Name != "shared").Select(f => f.Name + ":" + Tell(f.GetValue(x), depth + 1))) + "}";
    }

    static void Same(object expected, object actual, params string[] but)
    {
        foreach (var f in expected.GetType().GetFields(ALL))
            if (!but.Contains(f.Name)) Assert.True(Tell(f.GetValue(expected)) == Tell(f.GetValue(actual)), $"{expected.GetType().Name}.{f.Name}: {Tell(f.GetValue(expected))}, but {Tell(f.GetValue(actual))}");
    }

    static Minion Used()
    {
        var m = new Minion(3, "Nox#2", 1, 2, 3, 4);
        Spoil(m, "keywords", "<Counters>k__BackingField", "Counters");
        m.Counters.Add("stun", 2);
        m.AddKeyword("piercing");
        return m;
    }

    [Fact]
    public void A_used_card_becomes_a_new_one_or_a_copy()
    {
        var used = new Card("Nox#2", 5);
        Spoil(used);
        Call(used, "Renew", "Arty Romi", 9, null);
        Same(new Card("Arty Romi", 9), used);
        var from = new Card("Nox#2", 5);
        Spoil(from);
        Call(used, "Fill", from);
        Same(from, used);
    }

    [Fact]
    public void A_used_minion_becomes_a_new_one_or_a_copy()
    {
        var used = Used();
        Call(used, "Renew", 9, "Arty Romi", 0, 1, 2, 6);
        Same(new Minion(9, "Arty Romi", 0, 1, 2, 6), used);
        var from = Used();
        Call(used, "Fill", from);
        Same(from, used);
    }

    [Fact]
    public void A_used_Dofus_becomes_a_copy()
    {
        var from = new Dofus(true, 2);
        Spoil(from, "Counters", "<Attached>k__BackingField");
        from.Counters.Add("stun");
        from.Attach("Sinistro", 1);
        var used = new Dofus(false, 0);
        Call(used, "Fill", from);
        Same(from, used);
    }

    // What only holds room for the next look-ahead, or says whose turn it is to use it.
    static readonly string[] room = { "copies", "usedCopies", "lent", "pendingHits", "spareHits", "spareWalked", "spareList", "batchEnd" };

    static Game Playing()
    {
        var (a, b) = (Deck.Find("ecaflip_hunter"), Deck.Find("iop_forgotten"));
        var g = new Game(a.Cards, b.Cards, 11);
        g.Mulligan(0, new List<int>()); g.Mulligan(1, new List<int>());
        g.Start();
        var bot = new Bot(new Policy { Depth2 = 0 });
        while (g.Phase == "play" && g.Round < 6) Runner.TakeTurn(g, bot);
        return g;
    }

    [Fact]
    public void Nothing_of_a_returned_look_ahead_stays_in_the_next()
    {
        var g = Playing();
        ulong seed = 5;
        // The first ones of this thread, so these are new; what is returned is what the next one gets.
        var clean = (Game)Call(g, "Borrow", seed);
        var used = (Game)Call(g, "Borrow", seed);
        // Objects that Lend fills again are spoilt inside by playing on, the rest by hand.
        var bot = new Bot(new Policy { Depth2 = 0 });
        for (int i = 0; i < 6 && used.Phase == "play"; i++) Runner.TakeTurn(used, bot);
        var own = new[] { "Rng", "Players", "Minions", "Grid", "Objects", "Dofus", "Prisms", "DofusInvulnerable", "DieFloor", "CoinForced", "DeathsThisTurn", "MulliganDone", "Log", "Stats", "counted" };
        Spoil(used, own.Concat(room).ToArray());
        Call(used, "Return");
        var again = (Game)Call(g, "Borrow", seed);
        Assert.Same(used, again);
        Same(clean, again, room.Concat(new[] { "Rng", "Players" }).ToArray());
        for (int i = 0; i < 20; i++) Assert.Equal(clean.Rng.Randrange(1000000), again.Rng.Randrange(1000000));
        for (int p = 0; p < 2; p++) Same(clean.Players[p], again.Players[p], "cards", "used");
    }

    [Fact]
    public void A_look_ahead_is_returned_only_once()
    {
        var g = Playing();
        var a = (Game)Call(g, "Borrow", 1UL);
        Call(a, "Return"); Call(a, "Return");
        var (b, c) = ((Game)Call(g, "Borrow", 1UL), (Game)Call(g, "Borrow", 1UL));
        Assert.NotSame(b, c);
        g.Clone(1);
        Call(g, "Return");                               // the match itself was never lent
        Assert.NotSame(g, (Game)Call(g, "Borrow", 1UL));
    }

    [Fact]
    public void A_bot_that_is_watched_thinking_plays_the_same()
    {
        // Watched, it keeps its imagined boards to tell about them; else it gives them back.
        static string Play(bool watched)
        {
            var (a, b) = (Deck.Find("ecaflip_hunter"), Deck.Find("iop_forgotten"));
            var g = new Game(a.Cards, b.Cards, 21);
            g.Mulligan(0, new List<int>()); g.Mulligan(1, new List<int>());
            g.Start();
            var bots = Enumerable.Range(0, 2).Select(_ => new Planner(new Policy { Depth2 = 0, Think = 4, Beam = 4, Lines = 2 })).ToArray();
            if (watched) foreach (var x in bots) x.OnPlan = (_, _) => { };
            while (g.Phase == "play" && g.Round < 8) Runner.TakeTurn(g, bots[g.Active]);
            return string.Join("\n", g.Log.Select(l => l.Text));
        }
        Assert.Equal(Play(true), Play(false));
    }
}
