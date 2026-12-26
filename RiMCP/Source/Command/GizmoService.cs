using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Shared;
using RiMCP.Util;
using UnityEngine;
using Verse;

namespace RiMCP.Command
{
    internal sealed class GizmoEntry
    {
        public string Id;
        public Verse.Command Command;
        public string Kind;
        public ActionOrigin Origin;
    }

    internal static partial class GizmoService
    {
        public static BridgeResponse ListGizmos(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.FromMap(request);
            string id = route["thingId"];
            ReadProjection fields = ReadProjection.Parse(context.Request, ReadShape.GizmoFields);
            if (ReadBatch.IsBatch(context.Request, id))
            {
                return ReadBatch.Reply(context, "things", requested => DescribeId(context, requested, fields));
            }
            object data = DescribeId(context, id, fields);
            return data == null ? BridgeResponse.Error(HttpStatus.NotFound, "No thing '" + id + "' on this map.") : ReadEnvelope.Ok(context, data);
        }

        private static object DescribeId(ReadContext context, string id, ReadProjection fields)
        {
            Thing thing = Targets.FindVisibleThing(context.Map, id);
            return thing == null ? null : ReadProjection.Serialize(fields, thing, () => DescribeGizmos(thing, context.Request.Detail));
        }

        // Some buttons read their label from what is selected, so the thing is, as when it is pressed.
        private static object DescribeGizmos(Thing thing, ReadDetail detail)
        {
            return Selection.With(thing, () => DescribeSelected(thing, detail));
        }

        private static object DescribeSelected(Thing thing, ReadDetail detail)
        {
            List<GizmoEntry> gizmos = Build(thing);
            object[] steppers = Steppers(thing, gizmos).Select(stepper => stepper.Describe()).ToArray();
            return Dto.Obj(
                Dto.Field("thing", SummaryDto.Thing(thing)),
                Dto.Field("revision", Revision(thing, gizmos)),
                Dto.Field("steppers", steppers.Length == 0 ? null : steppers),
                Dto.Field("mechGroups", HasMechGroups(thing) ? "list_mech_groups has this mechanitor's control groups, which are not buttons." : null),
                Dto.Field("gizmos", gizmos.Select(entry => Describe(thing, entry, detail != ReadDetail.Summary)).ToArray()));
        }

        private static bool HasMechGroups(Thing thing)
        {
            return thing is Pawn pawn && MechanitorUtility.IsMechanitor(pawn);
        }

        public static BridgeResponse SetBuildingToggle(BridgeRequest request, RouteMatch route)
        {
            GizmoBody body = CommandUtil.ReadBody<GizmoBody>(request);
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            Require(body);
            if (!body.On.HasValue)
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field 'on'.");
            }
            CommandContext context = CommandUtil.ContextFor(body.MapId);
            CommandUtil.RequireMap(context);
            RequestKey key = RequestKey.For("set_building_toggle", requestId, context.Map, route["buildingId"], body.Revision, body.Gizmo, body.On);
            return CommandReceipts.Once(context, key, () =>
            {
                Building building = BuildingReadService.FindBuilding(context.Map, route["buildingId"]);
                if (building == null)
                {
                    throw new CommandException(HttpStatus.NotFound, "Building not found.");
                }
                GizmoEntry entry = Find(building, body);
                if (Tool(building, entry) != "set_building_toggle")
                {
                    throw new CommandException(HttpStatus.Conflict, "'" + Label(entry) + "' is not one of the game's building toggles; press it with use_gizmo.");
                }
                string onOff = body.On.Value ? "on" : "off";
                AgentLog.About("Turn " + Label(entry) + " " + onOff + " on " + AgentLog.Name(building), building);
                Dictionary<string, object> data = Dto.Obj(Dto.Field("building", SummaryDto.Thing(building)), Dto.Field("gizmo", Label(entry)));
                bool changed = false;
                IntVec3 cell = building.Position;
                Press.Execute(data, entry.Origin, "set_building_toggle", Label(entry), building, AimList.None, () => changed = SetToggle((Command_Toggle)entry.Command, body.On.Value, data));
                changed |= ReportReplacement(building, cell, context.Map, Label(entry), data);
                Pending(building, data);
                if (changed)
                {
                    Press.Report(data, "Turned " + Label(entry) + " " + onOff + " on " + AgentLog.Name(building) + (data.ContainsKey("pending") ? " (waiting for a colonist to flick it)" : ""), building);
                }
                else
                {
                    AgentLog.NoChange(Label(entry) + " on " + AgentLog.Name(building) + " was already " + onOff, building);
                }
                return new CommandResult(changed, data);
            });
        }

        public static BridgeResponse UseGizmo(BridgeRequest request, RouteMatch route)
        {
            GizmoBody body = CommandUtil.ReadBody<GizmoBody>(request);
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            Require(body);
            CommandContext context = CommandUtil.ContextFor(body.MapId);
            CommandUtil.RequireCurrentMap(context);
            RequestKey key = RequestKey.For("use_gizmo", requestId, context.Map, route["thingId"], body.Revision, body.Gizmo, body.On, body.TargetId, body.X, body.Z, body.DestinationX, body.DestinationZ, body.Times ?? 1, body.Rotation, body.AimKey());
            return CommandReceipts.Once(context, key, () => Use(context.Map, route["thingId"], body));
        }

        private static CommandResult Use(Map map, string thingId, GizmoBody body)
        {
            Thing thing = Owner(map, thingId);
            return Selection.With(thing, () => UseSelected(map, thing, body));
        }

        private static CommandResult UseSelected(Map map, Thing thing, GizmoBody body)
        {
            GizmoEntry entry = Find(thing, body);
            int times = RequireTimes(body);
            if (times > 1)
            {
                return RepeatGizmo(map, thing, entry, body, times);
            }
            if (Tool(thing, entry) != "use_gizmo")
            {
                throw new CommandException(HttpStatus.Conflict, "'" + Label(entry) + "' is a building setting; set it with set_building_toggle.");
            }
            PressMode mode = ModeOf(entry);
            AimList aims = AimsOf(body);
            LocalTargetInfo target = mode == PressMode.Target ? FirstAim(map, body) : LocalTargetInfo.Invalid;
            string pressed = AgentLog.Name(thing) + ": " + Label(entry);
            AgentLog.About(pressed, thing, target);
            Dictionary<string, object> data = Dto.Obj(
                Dto.Field("thing", SummaryDto.Thing(thing)),
                Dto.Field("gizmo", Label(entry)),
                Dto.Field("origin", entry.Origin.Mod));
            if (mode == PressMode.Toggle && !body.On.HasValue)
            {
                throw new CommandException(HttpStatus.BadRequest, "'" + Label(entry) + "' is a toggle; give on: true or false.");
            }
            bool changed = true;
            Action press = () => entry.Command.ProcessInput(new Event());
            if (mode == PressMode.Toggle)
            {
                press = () => changed = SetToggle((Command_Toggle)entry.Command, body.On.Value, data);
            }
            if (entry.Command is Designator_Install install)
            {
                press = () => Installing.Place(install, thing, aims, body.Rotation, data);
            }
            IntVec3 cell = thing.PositionHeld;
            GizmoActor actor = GizmoActor.Of(map, thing, body.AimId ?? body.TargetId);
            Press.Execute(data, entry.Origin, "use_gizmo", Label(entry), thing, aims, press);
            RequireAimTaken(data, entry, mode, aims, actor);
            changed |= ReportReplacement(thing, cell, map, Label(entry), data);
            Pending(thing, data);
            pressed += PressedSuffix(mode, body, target);
            ReportUse(data, pressed, changed, thing, target);
            actor.Describe(data);
            if (body.Times.HasValue && thing.Spawned)
            {
                data["inspectText"] = GizmoInspectText(thing);
            }
            return new CommandResult(changed, data);
        }

        // targetId, x and z, and destinationX and destinationZ, are use_gizmo's own names for the first
        // and second targets.
        private static AimList AimsOf(GizmoBody body)
        {
            bool own = body.TargetId != null || body.X.HasValue || body.Z.HasValue;
            bool destination = body.DestinationX.HasValue || body.DestinationZ.HasValue;
            return new AimList(
                own ? new MapAim(body.TargetId, body.X, body.Z, "target") : new MapAim(body.AimId, body.AimX, body.AimZ, "aim"),
                destination ? new MapAim(null, body.DestinationX, body.DestinationZ, "destination") : new MapAim(body.Aim2Id, body.Aim2X, body.Aim2Z, "aim2"),
                new WorldAim(body.AimWorldObjectId, body.AimTile),
                body.Irreversible == true);
        }

        private static LocalTargetInfo FirstAim(Map map, GizmoBody body)
        {
            LocalTargetInfo target = Targets.Parse(map, body.TargetId, body.X, body.Z, "target");
            return target.IsValid ? target : Targets.Parse(map, body.AimId, body.AimX, body.AimZ, "aim");
        }

        // A target button does nothing before it asks, nor does the game's own button of another kind,
        // so one that got no target it accepts is refused. A target button's reply gives only its target.
        private static void RequireAimTaken(Dictionary<string, object> data, GizmoEntry entry, PressMode mode, AimList aims, GizmoActor actor)
        {
            object value;
            if (!data.TryGetValue("targeting", out value))
            {
                return;
            }
            if (mode != PressMode.Target)
            {
                PawnActionService.RequireAimTaken(data, entry.Origin, Label(entry), aims, actor.TookJob);
                return;
            }
            Dictionary<string, object> targeting = (Dictionary<string, object>)value;
            Refuse((targeting["targeting"] as string) == AimedOptions.Given ? null : targeting["reason"] as string);
            data.Remove("targeting");
            foreach (string kept in TargetReply.Where(targeting.ContainsKey))
            {
                data[kept] = targeting[kept];
            }
        }

        private static int RequireTimes(GizmoBody body)
        {
            int times = body.Times ?? 1;
            if (times < 1 || times > GizmoShape.MaxTimes)
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'times' must be 1 to " + GizmoShape.MaxTimes + ".");
            }
            return times;
        }

        // What a target button's reply keeps of its targeting.
        private static readonly string[] TargetReply = { "target", "then", "gameSays" };

        // How use_gizmo presses a button: the game's own toggles are set to on, and anything else is
        // clicked. Target marks the game's own buttons that always go on to ask for one.
        private enum PressMode
        {
            Click,
            Toggle,
            Target,
        }

        private static PressMode ModeOf(GizmoEntry entry)
        {
            bool standard = GameActions.IsGame(GameActions.PressedBy(entry.Command).Assembly);
            if (entry.Kind == "toggle" && standard)
            {
                return PressMode.Toggle;
            }
            return entry.Kind == "target" && standard ? PressMode.Target : PressMode.Click;
        }

        private static string PressedSuffix(PressMode mode, GizmoBody body, LocalTargetInfo target)
        {
            if (mode == PressMode.Toggle)
            {
                return " " + (body.On.Value ? "on" : "off");
            }
            if (mode == PressMode.Target && target.IsValid)
            {
                return " at " + (target.HasThing ? AgentLog.Name(target.Thing) : "(" + target.Cell.x + ", " + target.Cell.z + ")");
            }
            return "";
        }

        private static void ReportUse(Dictionary<string, object> data, string pressed, bool changed, Thing thing, LocalTargetInfo target)
        {
            if (changed)
            {
                Press.Report(data, pressed + (data.ContainsKey("pending") ? " (waiting for a colonist to flick it)" : ""), thing, target);
                return;
            }
            AgentLog.NoChange(pressed + ": already so", thing);
        }

        private static CommandResult RepeatGizmo(Map map, Thing thing, GizmoEntry entry, GizmoBody body, int times)
        {
            if (!(entry.Command is Command_Action) || GivesAim(body))
            {
                throw new CommandException(HttpStatus.BadRequest, "Only untargeted action buttons can be repeated.");
            }
            Press.Check(entry.Origin);
            string label = Label(entry);
            var data = Dto.Obj(Dto.Field("thing", SummaryDto.Thing(thing)), Dto.Field("gizmo", label),
                Dto.Field("origin", entry.Origin.Mod), Dto.Field("requestedPresses", times));
            AgentLog.About(AgentLog.Name(thing) + ": " + label, thing);
            IntVec3 cell = thing.Position;
            (int attempted, int completed) = PressTimes(map, thing, entry, label, times, data);
            data["attemptedPresses"] = attempted;
            data["completedPresses"] = completed;
            ReportReplacement(thing, cell, map, label, data);
            if (thing.Spawned)
            {
                data["inspectText"] = GizmoInspectText(thing);
            }
            ReportRepeat(data, label, times, completed, thing);
            return new CommandResult(attempted > 0, data);
        }

        private static bool GivesAim(GizmoBody body)
        {
            return body.GivesAim || body.On.HasValue || body.TargetId != null ||
                body.X.HasValue || body.Z.HasValue || body.DestinationX.HasValue || body.DestinationZ.HasValue;
        }

        // Presses until done, a press fails, or the button is no longer the same one between presses.
        private static (int attempted, int completed) PressTimes(Map map, Thing thing, GizmoEntry entry, string label, int times, Dictionary<string, object> data)
        {
            int attempted = 0;
            int completed = 0;
            while (attempted < times)
            {
                attempted++;
                if (!PressRepeated(data, entry, "use_gizmo", thing, map))
                {
                    break;
                }
                completed++;
                if (attempted >= times)
                {
                    break;
                }
                GizmoEntry next = Build(thing).FirstOrDefault(candidate => candidate.Id == entry.Id);
                if (ButtonChanged(next, entry, label))
                {
                    data["stopped"] = "The button changed or became unavailable.";
                    break;
                }
                entry = next;
            }
            return (attempted, completed);
        }

        private static bool ButtonChanged(GizmoEntry next, GizmoEntry current, string label)
        {
            return next == null || next.Command.Disabled || next.Origin.Unsupported != null ||
                OriginChanged(next, current) || ActionChanged(next, current) || Label(next) != label;
        }

        private static bool OriginChanged(GizmoEntry next, GizmoEntry current)
        {
            return next.Origin.Mod != current.Origin.Mod || next.Origin.Type != current.Origin.Type;
        }

        private static bool ActionChanged(GizmoEntry next, GizmoEntry current)
        {
            return !(next.Command is Command_Action action) || action.action?.Method != ((Command_Action)current.Command).action?.Method;
        }

        private static void ReportRepeat(Dictionary<string, object> data, string label, int times, int completed, Thing thing)
        {
            if (completed == times)
            {
                Press.Report(data, "Pressed " + label + " " + times + " times", thing);
                return;
            }
            AgentLog.Partly("Pressed " + label, data["stopped"] as string, thing);
        }

        private static bool SetToggle(Command_Toggle toggle, bool on, Dictionary<string, object> data)
        {
            bool was = toggle.isActive();
            if (was != on)
            {
                toggle.toggleAction();
            }
            bool now = toggle.isActive();
            data["on"] = now;
            if (was == on)
            {
                data["alreadySatisfied"] = true;
            }
            else if (now != on)
            {
                data["note"] = "The game did not change it.";
            }
            return was != now;
        }

        // A power switch changes only when a colonist flicks it.
        private static void Pending(Thing thing, Dictionary<string, object> data)
        {
            CompFlickable flick = thing.TryGetComp<CompFlickable>();
            if (flick != null && flick.WantsFlick())
            {
                data["pending"] = "flick";
                data["pendingNote"] = "The switch changes when a colonist flicks it; a flick job is waiting.";
            }
        }

        private static void Require(GizmoBody body)
        {
            if (string.IsNullOrEmpty(body.Gizmo) || string.IsNullOrEmpty(body.Revision))
            {
                throw new CommandException(HttpStatus.BadRequest, "Give gizmo and revision, both from list_gizmos.");
            }
        }

        private static GizmoEntry Find(Thing thing, GizmoBody body)
        {
            List<GizmoEntry> gizmos = Build(thing);
            if (Revision(thing, gizmos) != body.Revision)
            {
                throw new CommandException(HttpStatus.Conflict, "The buttons changed since they were read; read them again with list_gizmos.");
            }
            GizmoEntry entry = gizmos.FirstOrDefault(each => each.Id == body.Gizmo);
            if (entry == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "No button '" + body.Gizmo + "'.");
            }
            if (entry.Command.Disabled)
            {
                throw new CommandException(HttpStatus.Conflict, "'" + Label(entry) + "' is unavailable" + (string.IsNullOrEmpty(entry.Command.disabledReason) ? "." : ": " + entry.Command.disabledReason.StripTags()));
            }
            if (entry.Origin.Unsupported != null)
            {
                throw new CommandException(HttpStatus.Conflict, "'" + Label(entry) + "' is not supported: " + entry.Origin.Unsupported);
            }
            return entry;
        }

        private static Thing Owner(Map map, string thingId)
        {
            Thing thing = Targets.Parse(map, thingId, null, null, "thing").Thing;
            if (thing == null)
            {
                throw new CommandException(HttpStatus.NotFound, "Thing not found.");
            }
            return thing;
        }

        // As the game shows them: with the thing selected.
        public static List<GizmoEntry> Build(Thing thing)
        {
            return Selection.With(thing, () => BuildSelected(thing));
        }

        private static List<GizmoEntry> BuildSelected(Thing thing)
        {
            List<GizmoEntry> gizmos = new List<GizmoEntry>();
            foreach (Gizmo gizmo in thing.GetGizmos().ToList())
            {
                Verse.Command command = gizmo as Verse.Command;
                if (command == null || !command.Visible)
                {
                    continue;
                }
                DrawnButtons.Check(command);
                GizmoEntry entry = new GizmoEntry { Id = (gizmos.Count + 1).ToString(), Command = command, Kind = Kind(command), Origin = GameActions.ForButton(command) };
                if (Tool(thing, entry) == "set_building_toggle")
                {
                    // Pressed only by the tool that is meant for it.
                    entry.Origin.StandsFor = null;
                }
                gizmos.Add(entry);
            }
            return gizmos;
        }

        private static string Kind(Verse.Command command)
        {
            if (command is Command_Toggle)
            {
                return "toggle";
            }
            Command_Ability ability = command as Command_Ability;
            if (ability != null)
            {
                return ability.Ability.def.targetRequired ? "target" : "action";
            }
            return command is Command_Target || command is Command_VerbTarget ? "target" : "action";
        }

        // The game's toggles on buildings are settings; anything else is pressed with use_gizmo.
        private static string Tool(Thing thing, GizmoEntry entry)
        {
            return entry.Kind == "toggle" && thing is Building && !entry.Origin.IsMod ? "set_building_toggle" : "use_gizmo";
        }

        // Not a toggle's state, so setting one stays valid while it changes.
        private static string Revision(Thing thing, List<GizmoEntry> gizmos)
        {
            return Fingerprint.Of(GameContext.LoadId + "\n" + (thing.MapHeld == null ? "" : thing.MapHeld.uniqueID.ToString()) + "\n" + ReadUtil.ThingId(thing) + "\n" + string.Join("\n", gizmos.Select(entry => entry.Id + "\t" + entry.Command.GetType().FullName + "\t" + entry.Command.Label + "\t" + entry.Command.Disabled).ToArray()));
        }

        private static object Describe(Thing thing, GizmoEntry entry, bool full)
        {
            Command_Toggle toggle = entry.Command as Command_Toggle;
            string barred = GameActions.Barred(entry.Origin);
            return Dto.Obj(
                Dto.Field("id", entry.Id),
                Dto.Field("label", Label(entry)),
                Dto.Field("kind", entry.Kind),
                Dto.Field("on", toggle == null || toggle.isActive == null ? null : (object)toggle.isActive()),
                Dto.Field("takes", entry.Kind == "target" ? Takes(entry.Command) : null),
                Dto.Field("asksTarget", entry.Origin.AsksTarget ? (object)true : null),
                Dto.Field("irreversible", entry.Origin.Irreversible),
                Dto.Field("needsDestination", entry.Kind == "target" && Destination(entry.Command) ? (object)true : null),
                Dto.Field("disabledReason", entry.Command.Disabled ? (string.IsNullOrEmpty(entry.Command.disabledReason) ? "Unavailable." : entry.Command.disabledReason.StripTags()) : null),
                Dto.Field("origin", entry.Origin.Mod),
                Dto.Field("unsupported", barred),
                Dto.Field("tool", barred == null ? Tool(thing, entry) : null),
                Dto.Field("description", full ? entry.Command.Desc.StripTags() : null));
        }

        private static string[] Takes(Verse.Command command)
        {
            Command_Target plain = command as Command_Target;
            if (plain != null)
            {
                return Targets.Takes(plain.targetingParams);
            }
            Command_VerbTarget verb = command as Command_VerbTarget;
            if (verb != null)
            {
                return Targets.Takes(verb.verb.targetParams);
            }
            Command_Ability ability = command as Command_Ability;
            if (ability == null)
            {
                return null;
            }
            return ability.Ability.def.targetWorldCell ? new[] { "worldTiles" } : Targets.Takes(ability.Ability.verb.targetParams);
        }

        private static bool Destination(Verse.Command command)
        {
            Command_Ability ability = command as Command_Ability;
            return ability != null && ability.Ability.verb.DestinationSelector != null;
        }

        private static string Label(GizmoEntry entry)
        {
            return Label(entry.Command);
        }

        private static string Label(Verse.Command command)
        {
            return (command.LabelCap ?? command.GetType().Name).StripTags();
        }

        private static void Refuse(string reason)
        {
            if (reason != null)
            {
                throw new CommandException(HttpStatus.Conflict, reason);
            }
        }

        [DataContract]
        private sealed class GizmoBody : AimedBody
        {
            [DataMember(Name = "mapId")]
            public string MapId { get; set; }

            [DataMember(Name = "times")]
            public int? Times { get; set; }

            [DataMember(Name = "gizmo")]
            public string Gizmo { get; set; }

            [DataMember(Name = "revision")]
            public string Revision { get; set; }

            [DataMember(Name = "on")]
            public bool? On { get; set; }

            [DataMember(Name = "rotation")]
            public string Rotation { get; set; }

            [DataMember(Name = "targetId")]
            public string TargetId { get; set; }

            [DataMember(Name = "x")]
            public int? X { get; set; }

            [DataMember(Name = "z")]
            public int? Z { get; set; }

            [DataMember(Name = "destinationX")]
            public int? DestinationX { get; set; }

            [DataMember(Name = "destinationZ")]
            public int? DestinationZ { get; set; }

            [DataMember(Name = "requestId")]
            public string RequestId { get; set; }
        }
    }
}
