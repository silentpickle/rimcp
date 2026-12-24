using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // What an order to take buildings down does to the colony's power, read before the order is given,
    // since god mode removes a building at once. Why it works this way: docs/DESIGN.md#construction-warnings
    internal sealed class PowerRemoval
    {
        private const int MaxListed = 12;

        private readonly Map map;
        private readonly Building[] buildings;
        private readonly PowerNode[] nodes;
        // Marked to be taken down before this order.
        private readonly HashSet<int> marked;

        public PowerRemoval(Map map)
        {
            this.map = map;
            CompPower[] comps = map.powerNetManager.AllNetsListForReading
                .SelectMany(net => net.transmitters.Concat(net.connectors)).Distinct().ToArray();
            buildings = comps.Select(comp => (Building)comp.parent).ToArray();
            Dictionary<CompPower, int> indexes = Enumerable.Range(0, comps.Length).ToDictionary(index => comps[index]);
            nodes = comps.Select(comp => Node(comp, indexes)).ToArray();
            marked = Indexes(building => Marked(building));
        }

        // Null when nothing is fed worse and no grid is split.
        public Dictionary<string, object> Warning(ICollection<Thing> ordered)
        {
            HashSet<int> removed = Indexes(ordered.Contains);
            if (!removed.Any(node => nodes[node].Transmits))
            {
                return null;
            }
            HashSet<int> earlier = new HashSet<int>(marked.Except(removed));
            HashSet<int> gone = new HashSet<int>(marked.Union(removed));
            PowerGrids before = new PowerGrids(nodes, earlier, map.Size.x, map.cellIndices.NumGridCells);
            PowerGrids after = new PowerGrids(nodes, gone, map.Size.x, map.cellIndices.NumGridCells);
            List<KeyValuePair<int, PowerSupply>> losses = PowerGrids.Losses(nodes, gone, before, after);
            int pieces = PowerGrids.PiecesLeft(nodes, removed, before, after);
            bool split = pieces > before.PoweredGrids(removed).Count;
            return split || losses.Count > 0 ? Row(removed, losses, pieces) : null;
        }

        private Dictionary<string, object> Row(HashSet<int> removed, List<KeyValuePair<int, PowerSupply>> losses, int pieces)
        {
            return Dto.Obj(
                Dto.Field("outcome", "cutsPower"),
                Dto.Field("reason", PowerGrids.Reason(pieces, losses.Select(loss => loss.Value))),
                Dto.Field("removing", removed.Where(node => nodes[node].Transmits).Take(MaxListed).Select(node => ReadUtil.ThingId(buildings[node])).ToArray()),
                Dto.Field("grids", pieces),
                Dto.Field("losesPower", losses.Take(MaxListed).Select(loss => Dto.Obj(
                    Dto.Field("id", ReadUtil.ThingId(buildings[loss.Key])),
                    Dto.Field("label", buildings[loss.Key].LabelNoCount),
                    Dto.Field("position", ReadUtil.Cell(buildings[loss.Key].Position)),
                    Dto.Field("supply", PowerGrids.LossCode(loss.Value)))).ToArray()),
                Dto.Field("omitted", losses.Count > MaxListed ? (object)(losses.Count - MaxListed) : null));
        }

        private HashSet<int> Indexes(Func<Building, bool> wanted)
        {
            return new HashSet<int>(Enumerable.Range(0, buildings.Length).Where(index => wanted(buildings[index])));
        }

        private static bool Marked(Building building)
        {
            DesignationManager designations = building.Map.designationManager;
            return designations.DesignationOn(building, DesignationDefOf.Deconstruct) != null
                || designations.DesignationOn(building, DesignationDefOf.Uninstall) != null;
        }

        private PowerNode Node(CompPower comp, Dictionary<CompPower, int> indexes)
        {
            CompPowerTrader trader = comp.parent.GetComp<CompPowerTrader>();
            bool switchedOn = FlickUtility.WantsToBeOn(comp.parent);
            float watts = trader == null || !switchedOn ? 0f : trader.PowerOutput;
            return new PowerNode
            {
                Cell = map.cellIndices.CellToIndex(WirePosition((Building)comp.parent)),
                Cells = comp.parent.OccupiedRect().Cells.Select(map.cellIndices.CellToIndex).ToArray(),
                Transmits = comp.TransmitsPowerNow,
                TakesWires = comp.parent.def.building == null || comp.parent.def.building.allowWireConnection,
                Parent = comp.connectParent != null && indexes.TryGetValue(comp.connectParent, out int parent) ? parent : PowerNode.NoParent,
                Generator = trader != null && switchedOn && trader.Props.PowerConsumption < 0f,
                Battery = comp.parent.GetComp<CompPowerBattery>() != null,
                Makes = watts > 0f && trader.PowerOn ? watts : 0f,
                Uses = watts < 0f ? -watts : 0f
            };
        }

        // The game measures a wall attachment's wire from the wall it hangs on.
        private static IntVec3 WirePosition(Building building)
        {
            Thing wall = building.def.building != null && building.def.building.isAttachment ? GenConstruct.GetWallAttachedTo(building) : null;
            return wall == null ? building.Position : wall.Position;
        }
    }
}
