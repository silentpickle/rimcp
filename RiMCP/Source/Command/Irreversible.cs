using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    // Actions that can't be taken back and that the game starts without a question of its own. Each
    // needs irreversible: true, and is refused without it in the game's own words about what it does.
    // Why: docs/DESIGN.md#what-cant-be-undone
    internal static class Irreversible
    {
        public const string HowTo = " This can't be undone. Pass irreversible true to go ahead.";
        private const string NoWarning = "The game does not say what this will do.";

        // Things, and parts of things, whose activation ends or unleashes them for good.
        private static readonly HashSet<string> Activations = new HashSet<string>
        {
            "Building_VoidMonolith",
            "CompDestroyHeart",
            "CompDisableUnnaturalCorpse",
            "CompGoldenCube",
            "CompNociosphere",
            "CompObeliskDeactivationInteractor",
            "CompObeliskTriggerInteractor",
            "CompObelisk_Labyrinth",
            "CompVoidStructure"
        };

        // What landing somewhere costs, by the arrival a launch menu's option makes.
        private static readonly Dictionary<Type, string> Arrivals = new Dictionary<Type, string>
        {
            { typeof(TransportersArrivalAction_AttackSettlement), "It attacks the settlement on landing, which is an act of war if its faction is not hostile." },
            { typeof(TransportersArrivalAction_TransportShip), "It attacks the place on landing, which is an act of war if its faction is not hostile." },
            { typeof(TransportersArrivalAction_GiveGift), "Everyone and everything aboard goes to the faction as a gift." }
        };

        // The warning for an action that belongs to these types, or null when it needs no agreement.
        // described gives what the game's button says it does, where the caller has the button.
        public static string Activation(IEnumerable<Type> actsOn, Thing thing, Func<string> described)
        {
            string type = actsOn.Select(each => each.Name).FirstOrDefault(Activations.Contains);
            if (type == null || type == nameof(Building_VoidMonolith) && !PastFirstLevel())
            {
                return null;
            }
            string text = GameText.Clean(described == null ? Described(type, thing) : described());
            return string.IsNullOrEmpty(text) ? NoWarning : text;
        }

        private static string Described(string type, Thing thing)
        {
            return type == nameof(Building_VoidMonolith) ? Find.Anomaly.LevelDef.activateGizmoDescription : AimedOptions.Caution(thing, type);
        }

        // Before its first level the monolith is only looked at, and the game asks at the end of that.
        private static bool PastFirstLevel()
        {
            return Find.Anomaly != null && Find.Anomaly.Level > 0;
        }

        public static string Arrival(Type arrival)
        {
            string cost;
            return arrival != null && Arrivals.TryGetValue(arrival, out cost) ? cost : null;
        }

        // What landing at a site costs, by the option of a launch menu that does it, or null. The game
        // counts entering some sites as an attack on their faction, and says so only once it has happened.
        public static string SiteLanding(Delegate option)
        {
            PlanetTile? tile = LaunchFlight.ArrivalType(option) == typeof(TransportersArrivalAction_VisitSite) ? LaunchFlight.ArrivalTile(option) : null;
            Site site = tile == null ? null : Find.WorldObjects.SiteAt(tile.Value);
            Dictionary<string, object> war = WarDeclaration.EnteringIsAttack(site) ? WarDeclaration.Describe(site) : null;
            return war == null ? null : WarDeclaration.Cost(war);
        }

        public static string Refusal(string warning, bool agreed)
        {
            return warning == null || agreed ? null : warning + HowTo;
        }
    }
}
