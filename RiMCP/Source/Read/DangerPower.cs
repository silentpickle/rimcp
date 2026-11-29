using System.Collections.Generic;
using System.Linq;
using Verse;

namespace RiMCP.Read
{
    // Power faults from PowerReadService, one row for each kind found.
    internal sealed class PowerProbe : DangerProbe
    {
        private sealed class Kind
        {
            public string Code;
            public DangerLevel Level;
            public string Label;
        }

        private static readonly Kind[] Kinds =
        {
            new Kind { Code = PowerReadService.PowerLoss, Level = DangerLevel.Major, Label = "Coolers or heaters are switched on with no power, so rooms will drift to the outdoor temperature: restore power or fuel." },
            new Kind { Code = PowerReadService.FuelOut, Level = DangerLevel.Major, Label = "Fueled generators are out of fuel and make no power: refuel them." },
            new Kind { Code = PowerReadService.OffGridCode, Level = DangerLevel.Minor, Label = "Powered buildings are not connected to any grid: run a conduit to them." }
        };

        public readonly List<PowerReadService.PowerFault> Found = new List<PowerReadService.PowerFault>();

        public override void Read(Map map, IList<Pawn> core, FoodSummary food)
        {
            Found.AddRange(PowerReadService.Faults(map));
        }

        public override void AddRows(List<Dictionary<string, object>> rows)
        {
            foreach (Kind kind in Kinds)
            {
                List<PowerReadService.PowerFault> found = Found.Where(fault => fault.Code == kind.Code).ToList();
                if (found.Count > 0)
                {
                    rows.Add(DangerSnapshot.Row("power", kind.Code, kind.Level, kind.Label, found.Count, "get_power?detail=full", found.Take(MaxExamples).Select(Example)));
                }
            }
        }

        private static object Example(PowerReadService.PowerFault fault)
        {
            return Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(fault.Building)),
                Dto.Field("def", fault.Building.def?.defName),
                Dto.Field("position", fault.Building.Spawned ? ReadUtil.Cell(fault.Building.Position) : null));
        }
    }
}
