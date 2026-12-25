using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // A packed building to install, or a standing one to move, by thingId: the game's Install, Reinstall
    // and Replant buttons. Why it is a kind of placement: docs/DESIGN.md#moving-buildings
    internal sealed class MovePlacement : BuildPlacement
    {
        // The packed item, or the building where it stands now.
        private readonly Thing moved;
        private readonly Designator_Install tool;

        private MovePlacement(Thing moved, Rot4 rotation) : base(Inner(moved).def, Inner(moved).Stuff, rotation)
        {
            this.moved = moved;
            tool = moved is MinifiedTree ? (Designator_Install)new TreeTool(rotation) : new BuildingTool(rotation);
        }

        public static MovePlacement Resolve(Map map, string thingId, string rotation, string field)
        {
            Thing thing = Targets.FindVisibleThing(map, thingId.Trim());
            if (thing == null)
            {
                throw new CommandException(HttpStatus.NotFound, "No packed item or building '" + thingId + "' in " + field + "thingId on this map. find_things lists packed ones; list_buildings, standing ones.");
            }
            string refusal = MoveRules.Refusal(thing.LabelCapNoCount, thing is MinifiedThing, thing is Building && thing.def.Minifiable, Movable(thing));
            if (refusal != null)
            {
                throw new CommandException(HttpStatus.Conflict, refusal);
            }
            ThingDef def = Inner(thing).def;
            Rot4 usual = !def.rotatable ? Rot4.North : thing is MinifiedThing ? def.defaultPlacingRot : thing.Rotation;
            return new MovePlacement(thing, ReadRotation(def, rotation, usual, field));
        }

        public override string MovedId
        {
            get { return ReadUtil.ThingId(moved); }
        }

        // The building as it stands now; null for a packed one.
        public override Building Standing
        {
            get { return moved as Building; }
        }

        public override Blueprint_Install EarlierOrder
        {
            get { return InstallBlueprintUtility.ExistingBlueprintFor(moved); }
        }

        // Research and the architect menu don't matter for a building that is already made.
        public override string Unavailable(Map map)
        {
            return null;
        }

        public override string CannotPlaceAt(IntVec3 cell)
        {
            string reason = Selection.With(moved, () => ReasonOf(tool.CanDesignateCell(cell)));
            Blueprint_Install earlier = reason == null ? null : EarlierOrder;
            if (earlier == null || !GenAdj.OccupiedRect(cell, Rotation, Def.Size).ExpandedBy(1).Overlaps(earlier.OccupiedRect()))
            {
                return reason;
            }
            return MoveRules.InOwnWay(reason, ReadUtil.ThingId(earlier), earlier.Position.x, earlier.Position.z);
        }

        // Its blueprint there, or the building itself when it stands there with no order to leave.
        public override Thing Existing(IntVec3 cell, Map map)
        {
            Thing at = (Thing)EarlierOrder ?? Standing;
            return at != null && at.Map == map && at.Position == cell && at.Rotation == Rotation ? at : null;
        }

        // As Designator_Install, which would also put away the tool the player is holding.
        public override Thing Place(IntVec3 cell, Map map)
        {
            InstallBlueprintUtility.CancelBlueprintsFor(moved);
            GenSpawn.WipeExistingThings(cell, Rotation, Def.installBlueprintDef, map, DestroyMode.Deconstruct);
            Blueprint_Install placed = moved is MinifiedThing packed
                ? GenConstruct.PlaceBlueprintForInstall(packed, cell, map, Rotation, Faction.OfPlayer)
                : GenConstruct.PlaceBlueprintForReinstall(Standing, cell, map, Rotation, Faction.OfPlayer);
            FleckMaker.ThrowMetaPuffs(GenAdj.OccupiedRect(cell, Rotation, Def.Size), map);
            return placed.Spawned ? placed : null;
        }

        public override List<ThingDefCountClass> Cost()
        {
            return new List<ThingDefCountClass>();
        }

        public override Dictionary<string, object> Describe()
        {
            Dictionary<string, object> described = base.Describe();
            described.Remove("cost");
            described.Remove("workToBuild");
            described["thingId"] = MovedId;
            return described;
        }

        // The question the game puts to the player as a message, or null.
        public string Caution()
        {
            return ModsConfig.AnomalyActive && moved is Building_HoldingPlatform platform && platform.Occupied
                ? "MessageOccupiedHoldingPlatformReinstalled".Translate().Resolve().StripTags()
                : null;
        }

        // What would stop these moves once ordered: a forbidden item, or nobody doing the work.
        public static IEnumerable<object> MoveBlockers(Map map, IEnumerable<MovePlacement> moves)
        {
            List<MovePlacement> list = moves.ToList();
            foreach (MovePlacement move in list.Where(move => move.moved.IsForbidden(Faction.OfPlayer)))
            {
                yield return Blockers.Of("forbidden", move.moved.LabelCapNoCount + " is forbidden, so nobody will move it. Unforbid it with designate.", Dto.Field("id", move.MovedId));
            }
            foreach (ThingDef def in list.Select(move => move.Def).Distinct())
            {
                WorkTypeDef[] work = InstallWork.For(def);
                if (!work.Any(type => Blockers.AnyWorker(map, type, null, 0)))
                {
                    string names = string.Join(" or ", work.Select(type => type.labelShort).ToArray());
                    yield return Blockers.Of("noMover", "No colonist has " + names + " on, so " + def.label + " will not be moved.", Dto.Field("defName", def.defName));
                }
            }
        }

        private static Thing Inner(Thing thing)
        {
            return thing.GetInnerIfMinified();
        }

        // As the button is offered: on any packed item, and on the colony's buildings or ones anyone may take.
        private static bool Movable(Thing thing)
        {
            return thing is MinifiedThing || thing.Faction == Faction.OfPlayer || (thing.def.building != null && thing.def.building.alwaysUninstallable);
        }

        // The game's tools at a chosen rotation. They read what they place from the selection.
        private sealed class BuildingTool : Designator_Install
        {
            public BuildingTool(Rot4 rotation)
            {
                placingRot = rotation;
            }
        }

        private sealed class TreeTool : Designator_Replant
        {
            public TreeTool(Rot4 rotation)
            {
                placingRot = rotation;
            }
        }
    }

    // What the game refuses to move, and how an earlier order is explained.
    internal static class MoveRules
    {
        public static string Refusal(string label, bool packed, bool minifiable, bool ours)
        {
            if (packed)
            {
                return null;
            }
            if (!minifiable)
            {
                return label + " cannot be packed up or moved. Only packed items and buildings the game can uninstall can be.";
            }
            return ours ? null : label + " does not belong to the colony.";
        }

        public static string InOwnWay(string reason, string orderId, int x, int z)
        {
            return reason.TrimEnd('.') + ". It is already ordered to " + x + "," + z + ", which may be what is in the way: cancel " + orderId + " with designate first.";
        }

        // Fields that describe a new building mean nothing for one that exists.
        public static string ExtraField(string def, string stuff, string shape, string ideoligion = null)
        {
            string extra = !string.IsNullOrWhiteSpace(def) ? "def" : !string.IsNullOrWhiteSpace(stuff) ? "stuff" : shape != null ? "shape" : ideoligion != null ? "ideoligion" : null;
            return extra == null ? null : "leave out " + extra + ": thingId already says which building to move.";
        }

        // The first id given twice, or null.
        public static string Repeated(IEnumerable<string> thingIds)
        {
            return thingIds.Where(id => id != null).GroupBy(id => id.Trim(), StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1)?.Key;
        }
    }

    // Who carries a packed or moving building: the work types whose work givers take its blueprint.
    internal static class InstallWork
    {
        public static WorkTypeDef[] For(ThingDef def)
        {
            Type giver = def.plant != null ? typeof(WorkGiver_Replant) : typeof(WorkGiver_ConstructDeliverResourcesToBlueprints);
            return DefDatabase<WorkGiverDef>.AllDefsListForReading
                .Where(each => each.workType != null && giver.IsAssignableFrom(each.giverClass))
                .Select(each => each.workType).Distinct().ToArray();
        }
    }
}
