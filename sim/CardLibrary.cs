#nullable disable
using System.Collections.Generic;

namespace KrosPlus.Sim
{
    /// <summary>The files of Cards/, in the order they are read.</summary>
    static class CardLibrary
    {
        public static IEnumerable<CardSet> All() => new[]
        {
            Cards.Basics.Set(), Cards.BowMeow.Set(), Cards.BowMeow2.Set(), Cards.Ecaflip.Set(),
            Cards.IopCraSacrieur.Set(), Cards.SramSadidaEniripsaEcaflip.Set(), Cards.XelorFecaEnutrof.Set(),
        };
    }
}
