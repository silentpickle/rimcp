using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Shared;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    // A mechanitor's control groups: which mechs are in each, and the group's work mode.
    // Why: docs/DESIGN.md#mech-control-groups
    internal static class MechGroupService
    {
        public static BridgeResponse List(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.FromMap(request);
            return ReadEnvelope.Ok(context, Dto.Obj(
                Dto.Field("mechanitors", Mechanitors(context.Map).Select(Describe).ToArray()),
                Dto.Field("workModes", WorkModes().Select(SummaryDto.Def).ToArray())));
        }

        public static BridgeResponse Set(BridgeRequest request, RouteMatch route)
        {
            SetMechGroupBody body = CommandUtil.ReadBody<SetMechGroupBody>(request);
            RequireChange(body);
            CommandContext context = CommandUtil.ContextFor(body.MapId);
            CommandUtil.RequireMap(context);
            Pawn mechanitor = CommandUtil.ResolveSpawnedPawn(context, route["mechanitorId"]);
            AgentLog.About("Change " + AgentLog.Name(mechanitor) + "'s mech control groups", mechanitor);
            RequireControl(mechanitor);
            MechanitorControlGroup group = Group(mechanitor.mechanitor, route["group"]);
            List<Pawn> mechs = Mechs(mechanitor.mechanitor, body.MechIds);
            MechWorkModeDef mode = body.WorkMode == null ? null : CommandUtil.ResolveDef<MechWorkModeDef>(body.WorkMode, "workMode", "Mech work mode");

            MechWorkModeDef previousMode = group.WorkMode;
            List<Pawn> moved = Apply(group, mechs, mode);
            bool modeChanged = previousMode != group.WorkMode;
            Log(mechanitor, group, moved, modeChanged);
            return CommandEnvelope.Ok(context, modeChanged || moved.Count > 0, Dto.Obj(
                Dto.Field("previousWorkMode", SummaryDto.Def(previousMode)),
                Dto.Field("moved", moved.Select(SummaryDto.Pawn).ToArray()),
                Dto.Field("mechanitor", Describe(mechanitor))));
        }

        // Mechs first, so that a mode set in the same call reaches those moved in, such as Escort while a caravan forms.
        private static List<Pawn> Apply(MechanitorControlGroup group, List<Pawn> mechs, MechWorkModeDef mode)
        {
            List<Pawn> moved = mechs.Where(mech => !group.AssignedMechs.Any(assigned => assigned.pawn == mech)).ToList();
            foreach (Pawn mech in moved)
            {
                group.Assign(mech);
            }
            if (mode != null && mode != group.WorkMode)
            {
                group.SetWorkMode(mode);
            }
            return moved;
        }

        private static void Log(Pawn mechanitor, MechanitorControlGroup group, List<Pawn> moved, bool modeChanged)
        {
            string name = AgentLog.Name(mechanitor) + "'s mech group " + group.Index;
            List<string> changes = new List<string>();
            if (moved.Count > 0)
            {
                changes.Add("added " + string.Join(", ", moved.Select(AgentLog.Name).ToArray()));
            }
            if (modeChanged)
            {
                changes.Add("work mode " + ReadUtil.DefLabel(group.WorkMode));
            }
            if (changes.Count == 0)
            {
                AgentLog.NoChange(name + " was already set", mechanitor);
                return;
            }
            AgentLog.Done("Set " + name + ": " + string.Join("; ", changes.ToArray()), mechanitor);
        }

        private static void RequireChange(SetMechGroupBody body)
        {
            int count = body.MechIds == null ? 0 : body.MechIds.Length;
            if (body.WorkMode == null && count == 0)
            {
                throw new CommandException(HttpStatus.BadRequest, "Give workMode, mechIds, or both.");
            }
            if (count > MechGroupShape.MaxMechs)
            {
                throw new CommandException(HttpStatus.BadRequest, "mechIds takes at most " + MechGroupShape.MaxMechs + " mechs.");
            }
        }

        // For what else opens on a control group, with the same refusals.
        public static MechanitorControlGroup GroupFor(Pawn mechanitor, int? number)
        {
            RequireControl(mechanitor);
            return Group(mechanitor.mechanitor, number?.ToString(CultureInfo.InvariantCulture));
        }

        private static MechanitorControlGroup Group(Pawn_MechanitorTracker tracker, string number)
        {
            List<MechanitorControlGroup> groups = tracker.controlGroups;
            if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index < 1 || index > groups.Count)
            {
                throw new CommandException(HttpStatus.NotFound, "No such control group: this mechanitor has " + groups.Count + ", numbered from 1.");
            }
            return groups[index - 1];
        }

        private static void RequireControl(Pawn mechanitor)
        {
            if (!MechanitorUtility.IsMechanitor(mechanitor))
            {
                throw new CommandException(HttpStatus.Conflict, "Pawn is not a mechanitor.");
            }
            string refusal = ControlRefusal(mechanitor);
            if (refusal != null)
            {
                throw new CommandException(HttpStatus.Conflict, refusal);
            }
        }

        // Null when the mechanitor can give orders; the game leaves some refusals without words.
        private static string ControlRefusal(Pawn mechanitor)
        {
            AcceptanceReport report = mechanitor.mechanitor.CanControlMechs;
            if (report.Accepted)
            {
                return null;
            }
            return string.IsNullOrEmpty(report.Reason) ? "This mechanitor cannot control mechs now." : report.Reason;
        }

        private static List<Pawn> Mechs(Pawn_MechanitorTracker tracker, string[] mechIds)
        {
            if (mechIds == null || mechIds.Length == 0)
            {
                return new List<Pawn>();
            }
            List<Pawn> overseen = tracker.OverseenPawns.ToList();
            return mechIds.Distinct().Select(id => Mech(overseen, id)).ToList();
        }

        private static Pawn Mech(List<Pawn> overseen, string id)
        {
            Pawn mech = overseen.FirstOrDefault(each => each.HasId(id));
            if (mech == null)
            {
                throw new CommandException(HttpStatus.NotFound, "Mech '" + id + "' is not one this mechanitor oversees; list_mech_groups lists them.");
            }
            if (mech.IsGestating())
            {
                throw new CommandException(HttpStatus.Conflict, "Mech '" + id + "' is still gestating.");
            }
            return mech;
        }

        private static IEnumerable<Pawn> Mechanitors(Map map)
        {
            return map.mapPawns.AllPawnsSpawned.Where(MechanitorUtility.IsMechanitor);
        }

        private static IEnumerable<MechWorkModeDef> WorkModes()
        {
            return ModsConfig.BiotechActive
                ? DefDatabase<MechWorkModeDef>.AllDefsListForReading.OrderBy(mode => mode.uiOrder)
                : Enumerable.Empty<MechWorkModeDef>();
        }

        private static object Describe(Pawn mechanitor)
        {
            Pawn_MechanitorTracker tracker = mechanitor.mechanitor;
            return Dto.Obj(
                Dto.Field("pawn", SummaryDto.Pawn(mechanitor)),
                Dto.Field("cannotControl", ControlRefusal(mechanitor)),
                Dto.Field("bandwidth", Dto.Obj(
                    Dto.Field("used", tracker.UsedBandwidth),
                    Dto.Field("total", tracker.TotalBandwidth))),
                Dto.Field("groups", DescribeGroups(tracker)));
        }

        private static object[] DescribeGroups(Pawn_MechanitorTracker tracker)
        {
            return tracker.controlGroups.Select(group => Dto.Obj(
                Dto.Field("group", group.Index),
                Dto.Field("workMode", SummaryDto.Def(group.WorkMode)),
                Dto.Field("rechargeBelowPercent", MechCharging.ToPercent(group.mechRechargeThresholds.min)),
                Dto.Field("rechargeToPercent", MechCharging.ToPercent(group.mechRechargeThresholds.max)),
                Dto.Field("mechs", group.MechsForReading.Select(DescribeMech).ToArray()))).ToArray();
        }

        private static Dictionary<string, object> DescribeMech(Pawn mech)
        {
            Dictionary<string, object> dto = SummaryDto.Pawn(mech);
            int? energy = MechCharging.EnergyPercent(mech);
            if (energy != null)
            {
                dto["energyPercent"] = energy;
            }
            ChargeProblem problem = MechCharging.Of(mech);
            if (problem != null)
            {
                dto["notRecharging"] = problem.ToDto();
            }
            return dto;
        }

        [DataContract]
        private sealed class SetMechGroupBody
        {
            [DataMember(Name = "mapId")]
            public string MapId { get; set; }

            [DataMember(Name = "workMode")]
            public string WorkMode { get; set; }

            [DataMember(Name = "mechIds")]
            public string[] MechIds { get; set; }
        }
    }
}
