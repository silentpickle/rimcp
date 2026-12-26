using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace RiMCP.Read
{
    // Food or a bed, and how someone would reach it.
    internal sealed class Place
    {
        // What carries the forbidden mark and stands in or out of an area.
        public Thing Thing;
        public LocalTargetInfo Goal;
        public PathEndMode End;
        public Func<Pawn, bool> Accepted;
    }

    // Which colonists on a home map can't get to food, a bed or the way out. Why: docs/DESIGN.md#cut-off
    internal sealed class ColonistAccess
    {
        private readonly List<Place> food;
        private readonly List<Building_Bed> beds;
        private readonly Exit exit;

        private ColonistAccess(Map map)
        {
            food = Spread(map).Concat(Packed(map)).ToList();
            beds = map.listerBuildings.AllBuildingsColonistOfClass<Building_Bed>().ToList();
            exit = new Exit(map);
        }

        // Only those who are cut off from something.
        public static List<Access> Of(Map map)
        {
            // Someone on a cell with no region stands in a wall, and the game moves them out by itself.
            List<Pawn> people = map.IsPlayerHome
                ? map.mapPawns.FreeColonistsSpawned.Where(pawn => pawn.Position.GetRegion(map) != null).ToList()
                : new List<Pawn>();
            if (people.Count == 0)
            {
                return new List<Access>();
            }
            var access = new ColonistAccess(map);
            return CutOff(people.Select(access.Judge).ToList());
        }

        internal static List<Access> CutOff(List<Access> people)
        {
            bool anyoneOut = people.Any(person => !person.WayOut.Shut);
            people.ForEach(person => person.OthersOut = anyoneOut);
            return people.Where(person => person.Level != DangerLevel.None).ToList();
        }

        private Access Judge(Pawn pawn)
        {
            var walker = new Walker(pawn);
            // What a baby eats is for others to bring.
            Need_Food hunger = pawn.DevelopmentalStage.Baby() ? null : pawn.needs?.food;
            bool served = hunger == null || (!walker.Helped && Carries(pawn));
            Blocked toFood = served ? default(Blocked) : walker.To(food);
            return new Access
            {
                Pawn = pawn,
                Food = toFood,
                Bed = pawn.needs?.rest == null ? default(Blocked) : walker.To(beds.Where(bed => Suits(bed, pawn)).Select(Bed).ToList()),
                WayOut = walker.To(exit),
                FoodLevel = hunger?.CurLevelPercentage,
                Hungry = hunger != null && hunger.CurCategory >= HungerCategory.Hungry,
                Fed = served || (food.Count > 0 && toFood.Why == Barrier.None)
            };
        }

        // The food lying about that a colonist may eat, where the player can see it.
        private static IEnumerable<Place> Spread(Map map)
        {
            return map.listerThings.ThingsInGroup(ThingRequestGroup.FoodSourceNotPlantOrTree)
                .Where(thing => PlayerSight.Sees(map, thing) && !PrisonCellFood.OnlyForPrisoners(thing))
                .Select(thing => thing is Building_NutrientPasteDispenser dispenser ? Paste(dispenser) : Food(thing))
                .Where(place => place != null);
        }

        private static Place Food(Thing thing)
        {
            return !Edible(thing) ? null : new Place
            {
                Thing = thing, Goal = thing, End = PathEndMode.ClosestTouch, Accepted = pawn => Eats(pawn, thing)
            };
        }

        private static Place Paste(Building_NutrientPasteDispenser dispenser)
        {
            return dispenser.Faction != Faction.OfPlayer || !dispenser.CanDispenseNow ? null : new Place
            {
                Thing = dispenser, Goal = dispenser.InteractionCell, End = PathEndMode.OnCell, Accepted = pawn => pawn.WillEat(dispenser.DispensableDef, careIfNotAcceptableForTitle: false)
            };
        }

        private static Place Bed(Building_Bed bed)
        {
            return new Place { Thing = bed, Goal = bed, End = PathEndMode.OnCell, Accepted = pawn => true };
        }

        // Colonists also eat what the colony's animals carry.
        private static IEnumerable<Place> Packed(Map map)
        {
            return map.mapPawns.SpawnedColonyAnimals.Where(animal => animal.inventory != null)
                .SelectMany(animal => animal.inventory.innerContainer.Where(Edible).Select(food => new Place
                {
                    Thing = animal, Goal = animal, End = PathEndMode.OnCell, Accepted = pawn => Eats(pawn, food)
                }));
        }

        // In their pack, or in their hands on the way to a table.
        private static bool Carries(Pawn pawn)
        {
            IEnumerable<Thing> packed = pawn.inventory?.innerContainer ?? Enumerable.Empty<Thing>();
            return packed.Append(pawn.carryTracker?.CarriedThing).Any(thing => thing != null && Edible(thing) && Eats(pawn, thing));
        }

        // What the game lets someone hungry make a meal of. Nobody eats beer to live.
        private static bool Edible(Thing thing)
        {
            return FoodSample.FreshHumanFood(thing) && thing.def.ingestible.preferability >= FoodPreferability.RawBad;
        }

        // A title only spoils the taste: someone starving eats it, and the game has an alert of its own for that.
        private static bool Eats(Pawn pawn, Thing food)
        {
            return pawn.WillEat(food, careIfNotAcceptableForTitle: false);
        }

        // A bed they would lie in if they stood beside it: their own, one that is free to them, or a medical bed for a patient.
        private static bool Suits(Building_Bed bed, Pawn pawn)
        {
            if (!BedRead.IsTypeFor(bed, pawn))
            {
                return false;
            }
            return bed.Medical
                ? HealthAIUtility.ShouldSeekMedicalRest(pawn)
                : bed.OwnersForReading.Contains(pawn) || RestUtility.BedOwnerWillShare(bed, pawn, pawn.GuestStatus);
        }
    }
}
