#nullable disable
using System.Linq;

namespace KrosPlus.Sim
{
    /// <summary>What cards may be played on, as the game itself says it: every card names its kinds of target by number
    /// (CardTable has them), and this is what the numbers mean.</summary>
    public partial class Game
    {
        /// <summary>A card played by choosing one of the minions in play for the BROTHERHOOD of the Forgotten, or, for an
        /// Enutrof, an allied Drheller to merge with. One need not choose.</summary>
        static bool Joins(CardDef d) => d.IsMinion && (d.Aim == 119 || d.Aim == 5 && d.Tags.Contains("forgotten")) && d.Target == null && d.TargetsFrom == null;

        /// <summary>May p point d at t, when its kind of target is `code`? True for codes unknown here.</summary>
        public bool Aimed(int p, CardDef d, int code, Target t)
        {
            switch (t.Kind)
            {
                case 'm': return MinionByUid(t.A) is Minion on && AimedAt(p, d, code, on);
                case 'd': return !Dofus[t.A][t.B].Destroyed ? AimedAtDofus(p, code, t.A, Dofus[t.A][t.B]) : code == 56 && t.A == p;
                case 'c': return AimedAtCell(p, code, new Cell(t.A, t.B));
                default: return t.Kind == 'r' && code == 98;
            }
        }

        bool AimedAt(int p, CardDef d, int code, Minion m)
        {
            bool mine = m.Owner == p, wall = m.Carries("wall"), home = HalfCols(p).Contains(m.Col), hurt = m.Life < m.MaxLife;
            if (code == 1 || code == 121) return true;                       // any cell, so the one it stands on
            if (!mine && HasKw(m, "untargetable")) return false;
            switch (code)
            {
                case 3: case 18: case 122: return true;
                case 4: case 69: case 123: case 127: return mine;
                case 5: case 124: return !mine;
                case 16: return Related(m, d);
                case 46: return mine && (!d.IsMinion || Related(m, d));
                case 27: return hurt;
                case 71: return !mine && hurt;
                case 72: case 73: return mine && hurt;
                case 59: return m.Def.Rarity == "infinite";
                case 29: case 107: return RangeOf(m) > 1;
                case 70: case 108: return mine && RangeOf(m) > 1;
                case 109: case 110: return !mine && RangeOf(m) > 1;
                case 95: return m.Armor > 0;
                case 96: return mine && m.Armor > 0;
                case 97: return !mine && m.Armor > 0;
                case 99: case 112: return !wall;
                case 105: case 113: return mine && !wall;
                case 106: return !mine && !wall;
                case 101: return mine && home;
                case 102: return mine && !home;
                case 103: return !mine && !home;
                case 104: return !mine && home;
                case 126: return !home;
                case 131: return home;
                case 45: return mine && HasTag(m, "tofu");
                case 74: return mine && HasTag(m, "xelor");
                case 75: return mine && HasTag(m, "doll");
                case 142: return mine && HasTag(m, "enutrof");
                case 119: case 120: case 128: return mine && HasTag(m, "phorreur");
            }
            int at = AttackOf(m);
            if (code == 17) return !mine && at <= 4;
            if (code == 19) return !mine && at <= 3;
            if (code == 22) return !mine && at <= 5;
            if (code >= 30 && code <= 31) return !mine && at <= code - 29;
            if (code >= 32 && code <= 35) return !mine && at <= code - 26;
            if (code >= 36 && code <= 44) return at <= code - 35;
            if (code >= 61 && code <= 68) return at >= code - 60;
            if (code >= 76 && code <= 83) return mine && at <= code - 75;
            if (code >= 84 && code <= 91) return !mine && at >= code - 83;
            if (code >= 114 && code <= 116) return !mine && !wall && at <= (code == 116 ? 5 : code - 112);
            if (code >= 132 && code <= 136) return home && at <= code - 131;
            if (code >= 137 && code <= 141) return !home && at <= code - 136;
            if (code >= 149 && code <= 156) return !mine && at == code - 148;
            return code == 125 || !Known(code);
        }

        static bool AimedAtDofus(int p, int code, int owner, Dofus x)
        {
            switch (code)
            {
                case 6: case 18: return true;
                case 7: case 129: case 130: case 127: return owner == p;
                case 8: return owner != p;
                case 73: case 93: return owner == p && x.Life < 5;
                case 92: return x.Life < 5;
                case 94: return owner != p && x.Life < 5;
                case 56: return false;
                default: return !Known(code);
            }
        }

        bool AimedAtCell(int p, int code, Cell c)
        {
            bool free = !Grid.Has(c), home = HalfCols(p).Contains(c.Col);
            var o = Objects[c];
            bool Is(string name) => o != null && o.Name.Contains(name);
            bool Prism(int side) => c.Col == SummonCol(side) && c.Row >= 0 && c.Row < ROWS && Prisms[side][c.Row];
            switch (code)
            {
                case 1: case 98: case 125: return true;
                case 2: return free;
                case 20: return free && home;
                case 21: return free && !home;
                case 100: return free && home && o == null;
                case 12: return free && SummonCells(p).Contains(c);
                case 14: return Is("Trap");
                case 23: return Is("Trap") && o.Owner == p;
                case 15: return Is("Glyph");
                case 24: return Is("Glyph") && o.Owner == p;
                case 47: return Is("Seed");
                case 48: return Is("Seed") && o.Owner == p;
                case 53: case 128: return Prism(0) || Prism(1);
                case 54: case 120: return Prism(p);
                case 55: return Prism(1 - p);
                case 157: return free && o == null && c.Col == SummonCol(p) && !Prism(p);
                case 118: return Is("Loot");
                case 121: return o != null || Prism(0) || Prism(1);
                case 143: return Is("Pile of Bones");
                case 144: return Is("Pile of Bones") && o.Owner == p;
                case 148: return o != null;
                default: return !Known(code);
            }
        }

        /// <summary>Codes with a meaning here; a target of the wrong kind for them is not legal.</summary>
        static bool Known(int code) => code > 0 && code != 28 && code != 57 && code != 58 && code != 60 && code <= 157;
    }
}
