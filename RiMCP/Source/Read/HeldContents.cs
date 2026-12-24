using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

namespace RiMCP.Read
{
    // What a building holds inside: a casket, pod, vat, scanner, gestator, transporter, bookcase or a
    // frame's materials. They all hold things as an IThingHolder, themselves or through a comp.
    internal static class HeldContents
    {
        private static readonly FieldInfo CasketOpened = typeof(Building_Casket).GetField("contentsKnown", BindingFlags.Instance | BindingFlags.NonPublic);

        // A casket nobody has looked into, such as an ancient one: the game says only that what is in
        // it is unknown.
        public static bool Unknown(Building_Casket casket)
        {
            return casket != null && casket.HasAnyContents && !(bool)CasketOpened.GetValue(casket);
        }

        // Null for a building that can't hold anything.
        public static object Describe(Building building)
        {
            List<ThingOwner> owners = Owners(building);
            if (owners.Count == 0)
            {
                return null;
            }
            bool unknown = Unknown(building as Building_Casket);
            Dictionary<string, object> dto = Dto.Obj(
                Dto.Field("supported", true),
                Dto.Field("unknown", unknown ? (object)true : null),
                Dto.Field("items", unknown ? null : owners.SelectMany(Things).Select(Item).ToArray()));
            // The game's own words: what is loaded or missing, who it waits for and the time left.
            string status = ReadProjection.InspectText(building);
            if (status != null)
            {
                dto["status"] = status;
            }
            Pawn chosen = (building as Building_Enterable)?.SelectedPawn;
            if (chosen != null)
            {
                dto["chosenPawnId"] = ReadUtil.ThingId(chosen);
            }
            Bill_Autonomous active = (building as Building_WorkTableAutonomous)?.ActiveBill;
            if (active != null)
            {
                dto["activeBill"] = Dto.Obj(
                    Dto.Field("id", active.GetUniqueLoadID()),
                    Dto.Field("label", active.Label),
                    Dto.Field("suspended", active.suspended),
                    Dto.Field("forming", AutonomousBills.Describe(active)));
            }
            return dto;
        }

        internal static List<ThingOwner> Owners(ThingWithComps building)
        {
            return new object[] { building }.Concat(building.AllComps)
                .OfType<IThingHolder>()
                .Select(holder => holder.GetDirectlyHeldThings())
                .Where(owner => owner != null)
                .Distinct()
                .ToList();
        }

        private static IEnumerable<Thing> Things(ThingOwner owner)
        {
            return Enumerable.Range(0, owner.Count).Select(index => owner[index])
                .OrderBy(thing => thing.def.defName, StringComparer.Ordinal)
                .ThenBy(thing => thing.thingIDNumber);
        }

        private static object Item(Thing thing)
        {
            Dictionary<string, object> dto = SummaryDto.Thing(thing);
            dto["stackCount"] = thing.stackCount;
            string quality = ReadUtil.QualityLabel(thing);
            if (quality != null)
            {
                dto["quality"] = quality;
            }
            return dto;
        }
    }
}
