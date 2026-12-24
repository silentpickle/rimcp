using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    // What a caravan on the world map carries, and dropping some of it, as its Items tab does.
    // Why: docs/DESIGN.md#caravan-cargo
    internal static class CaravanCargo
    {
        public const int MaxLines = 50;
        private const string Tool = "drop_caravan_cargo";
        private const int MassDigits = 2;
        private const string Angers = " The faction of a settlement on or near the tile loses goodwill for it: up to 1 for each item, less farther away, never under 1 in all. It can turn hostile and retaliate.";

        // The rows the Items tab shows: alike things together, across every carrier.
        public static List<TransferableImmutable> Rows(Caravan caravan)
        {
            return Group(CaravanInventoryUtility.AllInventoryItems(caravan).ToList());
        }

        private static List<TransferableImmutable> Group(List<Thing> items)
        {
            var rows = new List<TransferableImmutable>();
            foreach (Thing item in items)
            {
                TransferableImmutable row = TransferableUtility.TransferableMatching(item, rows, TransferAsOneMode.Normal);
                if (row == null)
                {
                    row = new TransferableImmutable();
                    rows.Add(row);
                }
                row.things.Add(item);
            }
            return rows;
        }

        // Heaviest first, since weight is why cargo is dropped.
        public static object[] Describe(Caravan caravan)
        {
            return Rows(caravan).OrderByDescending(MassOf).Select(row => Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(row.AnyThing)),
                Dto.Field("def", row.ThingDef.defName),
                Dto.Field("label", GameText.Clean(row.Label)),
                Dto.Field("count", row.TotalStackCount),
                Dto.Field("mass", Round(MassOf(row))))).ToArray();
        }

        private static float MassOf(TransferableImmutable row)
        {
            return row.things.Sum(thing => thing.stackCount * thing.GetStatValue(StatDefOf.Mass));
        }

        private static double Round(float mass)
        {
            return Math.Round(mass, MassDigits);
        }

        public static BridgeResponse Drop(BridgeRequest request, RouteMatch route)
        {
            DropBody body = CommandUtil.ReadBody<DropBody>(request);
            string invalid = Validate(body.Lines) ?? (string.IsNullOrWhiteSpace(body.ExpectedLoadId) ? "Pass expectedLoadId from list_caravans." : null);
            if (invalid != null)
            {
                throw new CommandException(HttpStatus.BadRequest, invalid);
            }
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            RequestKey key = RequestKey.For(Tool, requestId, null, route["id"], body.Destroy,
                Json.Serialize(body.Lines.Select(line => Dto.Obj(Dto.Field("thing", line.Thing), Dto.Field("count", line.Count))).ToArray()));
            return CommandReceipts.Once(CommandUtil.ContextFor(null), key, () => DropLines(CaravanService.RequireCaravan(route["id"]), body));
        }

        // Why the lines cannot be dropped, or null. Checked before the game is touched.
        public static string Validate(TradeLine[] lines)
        {
            if (lines == null || lines.Length == 0 || lines.Length > MaxLines)
            {
                return "Pass 1 to " + MaxLines + " lines of thing and count.";
            }
            return lines.Any(line => line == null || string.IsNullOrWhiteSpace(line.Thing) || !(line.Count > 0))
                ? "Each line needs a thing (def or id from list_caravans with include inventory) and a positive count."
                : null;
        }

        private static CommandResult DropLines(Caravan caravan, DropBody body)
        {
            List<CargoDrop> drops = Plan(Rows(caravan), body.Lines);
            if (!body.Destroy)
            {
                float left = caravan.MassUsage - drops.Sum(drop => drop.Count * drop.Row.AnyThing.GetStatValue(StatDefOf.Mass));
                bool pollutes = drops.Any(drop => drop.Row.AnyThing.TryGetComp<CompDissolution>() != null);
                bool angers = drops.Any(drop => drop.Row.AnyThing.TryGetComp<CompDissolutionEffect_Goodwill>() != null);
                throw new CommandException(HttpStatus.Conflict, Warning(drops.Select(drop => drop.Label).ToList(), Load(caravan.MassUsage, left, caravan.MassCapacity), pollutes, angers));
            }
            Dictionary<string, object> before = LoadOf(caravan);
            drops.ForEach(drop => Abandon(caravan, drop));
            AgentLog.Done("Dropped " + string.Join(", ", drops.Select(drop => drop.Label).ToArray()) + " from " + caravan.LabelCap);
            return new CommandResult(true, Dto.Obj(
                Dto.Field("caravanId", caravan.ID),
                Dto.Field("destroyed", drops.Select(drop => Dto.Obj(Dto.Field("def", drop.Def), Dto.Field("count", drop.Count))).ToArray()),
                Dto.Field("loadBefore", before),
                Dto.Field("load", LoadOf(caravan))));
        }

        // One row for each line, with no row named twice and no count over what is carried.
        internal static List<CargoDrop> Plan(List<TransferableImmutable> rows, TradeLine[] lines)
        {
            List<CargoDrop> drops = lines.Select(line => new CargoDrop(Find(rows, line.Thing.Trim()), line.Count.Value)).ToList();
            if (drops.Select(drop => drop.Row).Distinct().Count() != drops.Count)
            {
                throw new CommandException(HttpStatus.BadRequest, "Two lines name the same goods. Use one line for each.");
            }
            CargoDrop over = drops.FirstOrDefault(drop => drop.Count > drop.Row.TotalStackCount);
            if (over != null)
            {
                throw new CommandException(HttpStatus.Conflict, "The caravan carries " + over.Row.TotalStackCount + " " + over.Def + " in that row, fewer than " + over.Count + ".");
            }
            return drops;
        }

        // A thing id names one row; a def must name only one.
        private static TransferableImmutable Find(List<TransferableImmutable> rows, string thing)
        {
            List<TransferableImmutable> found = rows.Where(row => row.things.Any(each => ReadUtil.ThingId(each) == thing)).ToList();
            if (found.Count == 0)
            {
                found = rows.Where(row => row.ThingDef.defName == thing).ToList();
            }
            if (found.Count == 0)
            {
                throw new CommandException(HttpStatus.NotFound, "The caravan carries no " + thing + ". Use a def or id from list_caravans with include inventory; people and animals cannot be dropped.");
            }
            if (found.Count > 1)
            {
                throw new CommandException(HttpStatus.Conflict, "The caravan carries several kinds of " + thing + " (different quality, material or wear). Use an id from list_caravans.");
            }
            return found[0];
        }

        internal static string Warning(List<string> labels, string load, bool pollutes, bool angers)
        {
            return "Nothing dropped yet. The game destroys what a caravan drops, and it cannot be picked up again: " + string.Join(", ", labels.ToArray()) + ". "
                + load + (pollutes ? " Some of it dissolves and pollutes the tile." : "") + (angers ? Angers : "") + " Pass destroy true to go ahead.";
        }

        internal static string Load(float before, float after, float capacity)
        {
            string left = "The load goes from " + Round(before) + " to " + Round(after) + " of " + Round(capacity) + " kg";
            return left + (after > capacity ? ", still too heavy to move." : ".");
        }

        internal static Dictionary<string, object> LoadOf(Caravan caravan)
        {
            return Dto.Obj(
                Dto.Field("massUsed", Round(caravan.MassUsage)),
                Dto.Field("massCapacity", Round(caravan.MassCapacity)),
                Dto.Field("immobilizedByMass", caravan.ImmobilizedByMass),
                Dto.Field("tilesPerDay", Round(TilesPerDayCalculator.ApproxTilesPerDay(caravan))));
        }

        // The Items tab's own button, whose count slider is answered here.
        private static void Abandon(Caravan caravan, CargoDrop drop)
        {
            List<Window> before = FollowUps.Snapshot();
            CaravanAbandonOrBanishUtility.TryAbandonSpecificCountViaInterface(drop.Row, caravan);
            DialogAdapter slider = FollowUps.OpenedSince(before).OfType<Dialog_Slider>().Select(DialogAdapter.For).FirstOrDefault(each => each != null);
            if (slider == null)
            {
                throw new CommandException(HttpStatus.Conflict, "The game did not offer to drop " + drop.Label + ".");
            }
            slider.SetValue(drop.Count);
            slider.Choose(slider.Options()[0]);
        }

        [DataContract]
        private sealed class DropBody
        {
            [DataMember(Name = "lines")] public TradeLine[] Lines { get; set; }
            [DataMember(Name = "destroy")] public bool Destroy { get; set; }
            [DataMember(Name = "expectedLoadId")] public string ExpectedLoadId { get; set; }
            [DataMember(Name = "requestId")] public string RequestId { get; set; }
        }
    }

    internal sealed class CargoDrop
    {
        public readonly TransferableImmutable Row;
        public readonly int Count;
        public readonly string Def;

        public CargoDrop(TransferableImmutable row, int count)
        {
            Row = row;
            Count = count;
            Def = row.ThingDef.defName;
        }

        public string Label => Count + " " + Def;
    }
}
