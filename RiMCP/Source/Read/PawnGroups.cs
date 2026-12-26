using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RiMCP.Read
{
    // What a pawn is to the colony, and which pawns each list_pawns filter names.
    internal static class PawnGroups
    {
        private const string Slave = "slave";
        private const string Colonist = "colonist";
        private const string Prisoner = "prisoner";
        private const string ColonyAnimal = "colonyAnimal";
        private const string ColonyMech = "colonyMech";
        private const string Ghoul = "ghoul";
        private const string Guest = "guest";
        private const string Hostile = "hostile";
        private const string Entity = "entity";
        private const string HeldFilter = "held";
        private const string StayingFilter = "staying";

        // The first role that fits.
        private static readonly KeyValuePair<string, Func<Pawn, bool>>[] Roles =
        {
            Role(Entity, pawn => pawn.IsEntity && !pawn.Spawned),
            Role(Hostile, pawn => pawn.HostileTo(Faction.OfPlayer)),
            Role(Slave, pawn => pawn.IsSlaveOfColony),
            Role(Colonist, pawn => pawn.RaceProps.Humanlike && pawn.Faction == Faction.OfPlayer && pawn.HostFaction == null && !pawn.IsSubhuman),
            Role(Prisoner, pawn => pawn.IsPrisonerOfColony),
            Role(ColonyAnimal, pawn => pawn.RaceProps.Animal && pawn.Faction == Faction.OfPlayer),
            Role("wildAnimal", pawn => pawn.RaceProps.Animal),
            Role(ColonyMech, pawn => pawn.RaceProps.IsMechanoid && pawn.Faction == Faction.OfPlayer),
            Role(Ghoul, pawn => pawn.IsColonySubhuman),
            Role(Guest, pawn => pawn.RaceProps.Humanlike && pawn.Faction != Faction.OfPlayer),
            Role(Entity, pawn => pawn.IsEntity),
        };

        private static readonly string[] CoreRoles = { Colonist, Slave, Prisoner };
        private static readonly string[] ColonyRoles = { Colonist, Slave, Prisoner, ColonyAnimal, ColonyMech, Ghoul };
        private static readonly string[] PeopleRoles = { Colonist, Slave, Prisoner, Guest };

        // Filters that are not simply a role's name, or that name with an s.
        private static readonly Dictionary<string, Func<string, Pawn, bool>> Groups = new Dictionary<string, Func<string, Pawn, bool>>(StringComparer.OrdinalIgnoreCase)
        {
            { "all", (role, pawn) => true },
            { HeldFilter, (role, pawn) => !pawn.Spawned },
            { "core", (role, pawn) => IsCore(role) },
            { "colony", (role, pawn) => ColonyRoles.Contains(role) },
            { "animals", (role, pawn) => role == ColonyAnimal },
            { "wildlife", (role, pawn) => role == "wildAnimal" },
            { "threats", (role, pawn) => role == Hostile },
            { "mechs", (role, pawn) => role == ColonyMech },
            { "entities", (role, pawn) => pawn.IsEntity },
            { "babies", (role, pawn) => PeopleRoles.Contains(role) && pawn.DevelopmentalStage.Baby() },
            { "children", (role, pawn) => PeopleRoles.Contains(role) && pawn.DevelopmentalStage.Child() },
        };

        public static string RoleOf(Pawn pawn)
        {
            return Roles.FirstOrDefault(role => role.Value(pawn)).Key ?? "other";
        }

        public static bool IsCore(string role)
        {
            return CoreRoles.Contains(role);
        }

        // A filter's test for one call, so the quests are gone through once for all of its pawns.
        public static Func<string, Pawn, bool> Test(string filter)
        {
            if (!string.Equals(filter, StayingFilter, StringComparison.OrdinalIgnoreCase))
            {
                return (role, pawn) => Matches(filter, role, pawn);
            }
            QuestPeople quests = QuestPeople.Now();
            return (role, pawn) => PawnStay.Describe(pawn, quests) != null;
        }

        private static bool Matches(string filter, string role, Pawn pawn)
        {
            Func<string, Pawn, bool> group;
            if (Groups.TryGetValue(filter, out group))
            {
                return group(role, pawn);
            }
            return string.Equals(filter, role, StringComparison.OrdinalIgnoreCase)
                || string.Equals(filter, role + "s", StringComparison.OrdinalIgnoreCase);
        }

        // Pawns on this map but inside something: a casket, a holding platform, a pod, or someone's
        // arms. Only the colony's own, its guests, and whatever it holds; a pawn in a sealed ancient
        // casket is not the player's to know about.
        public static IEnumerable<Pawn> Held(Map map)
        {
            return map.mapPawns.AllPawnsUnspawned.Where(pawn => InColonyHands(pawn, Holder(pawn))).ToList();
        }

        // The thing on the map that the pawn is inside, or null.
        public static Thing Holder(Pawn pawn)
        {
            Thing holder = pawn.Spawned ? null : ThingOwnerUtility.GetFirstSpawnedParentThing(pawn);
            return holder == pawn ? null : holder;
        }

        private static bool InColonyHands(Pawn pawn, Thing holder)
        {
            return holder != null && PlayerSight.Sees(holder.Map, holder)
                && (pawn.Faction == Faction.OfPlayer || pawn.HostFaction == Faction.OfPlayer || holder.Faction == Faction.OfPlayer);
        }

        private static KeyValuePair<string, Func<Pawn, bool>> Role(string name, Func<Pawn, bool> fits)
        {
            return new KeyValuePair<string, Func<Pawn, bool>>(name, fits);
        }
    }
}
