#nullable disable
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim.Live
{
    /// <summary>
    /// What the game insists on in each event. When one field is missing it drops the WHOLE message, with everything else that
    /// happened in it: a 0 or a false must be there too. Read from the client's event classes; every recorded event fulfils it.
    /// </summary>
    public static class Needs
    {
        static readonly (string Fields, string Types)[] table =
        {
            ("int1 valueModification1", "ACTION_POINTS_GAINED ACTION_POINTS_GAINED_FOR_TURN ACTION_POINTS_LOST ACTION_POINTS_USED ARMOR_GAINED ATTACK_GAINED A_P_RESERVE_MODIFIED DAMAGE_GAINED HIT_BOOSTED LIFE_HEALED MOVEMENT_POINT_BOOST MOVEMENT_POISON RESISTANCE SEED_RESERVE_MODIFIED SET_HIT_LIMIT SPAWN_AREA_EXPANDED"),
            ("int1", "ADD_SUMMONING_SICKNESS BLOCKED_ROW CARD_FUSION DAMAGE_DODGED DOFUS_HIDDEN FIGHT_OBJECT_SILENCED FIGHT_OBJECT_TRANSFORMED HAND_FULL MOVEMENT_PHASE_ENDED NO_MORE_CARD_TO_DRAW SEED_PLANTED SINISTRO_SHOT TURN_STARTED_READY UNBLOCKED_ROW"),
            ("int1 int2", "ADMIN_COMMAND_EVENT BANISHED_CARD_EVENT CARD_PLAYED DAMAGE_REFLECTED DAMAGE_REFLECTION_REGISTRATION DOFUS_REVEALED EXTERNAL_SCRIPT FIGHT_ATTACK KAMA_RECEIVED MOVEMENT_PHASE_STARTED NEW_TRIGGERABLE_CAPACITY PHORZERKER_TRANSFORMATION PROPERTY_APPLIED PROPERTY_UNAPPLIED RALLIED RUN_DIALOG RUN_EMOTE SUMMONING_CHANGED_TEAM TRIGGERABLE_CAPACITY_ENDED TURN_ENDED XELOR_CLOCK_UPDATED"),
            ("int1 uint1 bool1", "A_O_E_ACTIVATED"),
            ("int1 int2 int3", "A_P_RESERVE_USED CARD_COUNTER_CREATED TURN_STARTED"),
            ("int1 int2 int3 int4 int5", "BLOCKED_DOFUS DYNAMIC_CARD_VALUES UNBLOCKED_DOFUS"),
            ("int1 int2 valueModification1", "CARD_COUNTER_CHANGED"),
            ("int1 int2 int3 int4 int5 uint1", "CARD_MOVED"),
            ("int1 int2 int3 uint1 location1", "CARD_TO_BE_PLAYED"),
            ("int1 int2 valueModification1 valueModification2 bool1", "DAMAGE"),
            ("int1 int2 int3 bool1", "DICE_THROW"),
            ("int1 int2 int3 uint1", "EVOLUTIVE_CARD_XP_GAINED"),
            ("int1 cellCoord1 cellCoord2", "FIGHT_OBJECT_MOVED"),
            ("int1 bool1", "FIGHT_OBJECT_REMOVED"),
            ("int1 int2 bool1", "FIGHT_STARTED SUMMON_FAMILIES_MODIFIED"),
            ("int1 int2 int3 cellCoord1 uint1", "NEW_A_O_E"),
            ("int1 int2 int3 cellCoord1 uint1 bool1 bool2", "NEW_SUMMON"),
            ("int1 int2 int3 bool1 bool2", "PERSISTENT_FX"),
            ("int1 int2 sint1 bool1 bool2 string1", "PLAYER_CARD_COST_MODIFIED"),
            ("int1 int2 sint1 string1", "PLAYER_DAMAGES_BOOST"),
            ("int1 valueModification1 valueModification2 bool1", "SHOOTER_RANGE"),
        };

        static readonly Dictionary<string, string[]> of = table.SelectMany(x => x.Types.Split(' ').Select(t => (Type: t, Fields: x.Fields.Split(' ')))).ToDictionary(x => x.Type, x => x.Fields);

        public static IEnumerable<string> Missing(Dictionary<string, object> e) =>
            of.TryGetValue((string)e["eventType"], out var fields) ? fields.Where(f => !e.TryGetValue(f, out var v) || v == null) : Enumerable.Empty<string>();

        /// <summary>The zeros and falses that were left out. What stays missing after this is a mistake: which object, which cell.</summary>
        public static void Complete(Dictionary<string, object> e)
        {
            foreach (var f in Missing(e).ToList())
                if (f.StartsWith("bool")) e[f] = false;
                else if (f != "int1" && (f.StartsWith("int") || f.StartsWith("uint") || f.StartsWith("sint"))) e[f] = 0;
        }
    }
}
