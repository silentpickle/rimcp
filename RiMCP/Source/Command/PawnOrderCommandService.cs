using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using UnityEngine;
using Verse;
using Verse.AI;
using RiMCP.Util;

namespace RiMCP.Command
{
    // Direct orders to one pawn, through the game's right-click options so every check the menu
    // makes applies; a disabled option's label explains a refusal. Each order's menu provider is
    // asked the way FloatMenuMakerMap asks it: as the current provider, for a click on the target.
    // An order replaces what the pawn is doing, as a click does, or with queue waits behind its
    // current job and earlier orders, as a shift-click does.
    internal static partial class PawnOrderCommandService
    {
        private enum TargetKind
        {
            Item,
            Thing,
            Pawn,
            Cell
        }

        private static readonly PawnOrder[] Orders =
        {
            new PawnOrder
            {
                Name = "equip",
                Target = TargetKind.Item,
                Jobs = () => new[] { JobDefOf.Equip },
                Provider = () => new FloatMenuOptionProvider_Equip(),
                IsDone = (pawn, target) => pawn.equipment != null && pawn.equipment.Primary == target.Thing,
                Refusal = EquipRefusal,
                Question = EquipQuestion,
                QueuedJob = (pawn, target) => JobMaker.MakeJob(JobDefOf.Equip, target),
                PawnUnable = "The pawn cannot equip things right now.",
                TargetUnsuitable = "This item cannot be equipped."
            },
            new PawnOrder
            {
                Name = "wear",
                Target = TargetKind.Item,
                Jobs = () => new[] { JobDefOf.Wear },
                Provider = () => new FloatMenuOptionProvider_Wear(),
                IsDone = (pawn, target) => pawn.apparel != null && pawn.apparel.WornApparel.Contains(target.Thing as Apparel),
                Question = WearQuestion,
                QueuedJob = (pawn, target) => JobMaker.MakeJob(JobDefOf.Wear, target),
                PawnUnable = "The pawn cannot wear apparel right now.",
                TargetUnsuitable = "This item cannot be worn."
            },
            // The game picks a standable cell near the one asked for, so the pawn may stop a
            // little way off; destination reports where it is going.
            new PawnOrder
            {
                Name = "move",
                Target = TargetKind.Cell,
                DraftedOnly = true,
                Jobs = () => new[] { JobDefOf.Goto },
                Provider = () => new FloatMenuOptionProvider_DraftedMove(),
                // Standing there, rather than passing through on the way to another job.
                IsDone = (pawn, target) => pawn.Position == target.Cell && (pawn.CurJob == null || pawn.CurJob.def == JobDefOf.Wait_Combat),
                PawnUnable = "The pawn cannot move right now.",
                TargetUnsuitable = "There is no cell to stand on near there."
            },
            // If a target is inside minimum firing range, use the game's available melee option.
            new PawnOrder
            {
                Name = "attack",
                Target = TargetKind.Thing,
                DraftedOnly = true,
                Jobs = () => new[] { JobDefOf.AttackStatic, JobDefOf.AttackMelee },
                Provider = () => new FloatMenuOptionProvider_DraftedAttack(),
                PawnUnable = "The pawn cannot attack right now.",
                TargetUnsuitable = "This cannot be attacked: only hostiles, animals, and some buildings can be."
            },
            new PawnOrder
            {
                Name = "rescue",
                Target = TargetKind.Pawn,
                Jobs = () => new[] { JobDefOf.Rescue },
                Provider = () => new FloatMenuOptionProvider_RescuePawn(),
                // Someone who only waits to be helped is not rescued by lying in a bed.
                IsDone = (pawn, target) => ((Pawn)target.Thing).InBed() && HelpInstead((Pawn)target.Thing) == null,
                Instead = target => HelpInstead(target as Pawn),
                PawnUnable = "The pawn cannot carry anyone right now.",
                TargetUnsuitable = "Only a downed pawn who is not hostile can be rescued."
            },
            new PawnOrder
            {
                Name = "tend",
                Target = TargetKind.Pawn,
                DraftedOnly = true,
                Jobs = () => new[] { JobDefOf.TendPatient },
                Provider = () => new FloatMenuOptionProvider_DraftedTend(),
                IsDone = (pawn, target) => !((Pawn)target.Thing).health.HasHediffsNeedingTend(),
                PawnUnable = "The pawn cannot tend right now.",
                TargetUnsuitable = "This pawn cannot be tended."
            }
        };

        public static BridgeResponse PreviewRescue(BridgeRequest request, RouteMatch route)
        {
            ReadContext read = ReadContext.FromMap(request);
            CommandContext context = CommandUtil.ContextFor(read.Request.MapId);
            CommandUtil.RequireCurrentMap(context);
            Pawn rescuer = CommandUtil.ResolvePlayerControlledPawn(context, route["pawnId"]);
            PawnOrder rescue = Orders.First(order => order.Name == "rescue");
            LocalTargetInfo target = ResolveTarget(rescue, new OrderPawnBody { TargetId = read.Request.Get("targetId") }, read.Map, rescuer);
            Pawn patient = (Pawn)target.Thing;
            AcceptanceReport gate = FloatMenuMakerMap.ShouldGenerateFloatMenuForPawn(rescuer);
            string reason = gate.Accepted ? null : gate.Reason.StripTags() ?? rescue.PawnUnable;
            Building_Bed bed = null;
            if (gate.Accepted)
            {
                FloatMenuOption option = Options(rescue, rescuer, target, read.Map, out reason)?.FirstOrDefault();
                if (option == null || option.Disabled)
                {
                    reason = reason ?? option?.Label.StripTags() ?? Unsuitable(rescue, target);
                }
                else
                {
                    bed = RestUtility.FindBedFor(patient, rescuer, checkSocialProperness: false)
                        ?? RestUtility.FindBedFor(patient, rescuer, checkSocialProperness: false, ignoreOtherReservations: true);
                    reason = bed == null ? "No eligible rescue bed was found." : null;
                }
            }
            return ReadEnvelope.Ok(read, Dto.Obj(
                Dto.Field("rescuerId", ReadUtil.ThingId(rescuer)),
                Dto.Field("patientId", ReadUtil.ThingId(patient)),
                Dto.Field("patientAmbientTemperatureC", patient.AmbientTemperature),
                Dto.Field("joins", PawnJoining.Describe(patient, PawnStay.Describe(patient, read.Request.Quests) != null && read.Request.Quests.UnderWay(patient))),
                Dto.Field("available", bed != null),
                Dto.Field("reason", reason),
                Dto.Field("rescueBed", BedSummary(bed)),
                Dto.Field("bleedOut", RescueRace.Describe(PawnReadService.TicksToBleedOut(patient), RescueRace.WalkTicks(rescuer, patient, bed)))));
        }

        public static BridgeResponse OrderPawn(BridgeRequest request, RouteMatch route)
        {
            OrderPawnBody body = CommandUtil.ReadBody<OrderPawnBody>(request);
            PawnOrder order = Orders.FirstOrDefault(candidate => string.Equals(candidate.Name, body.Order == null ? null : body.Order.Trim(), StringComparison.OrdinalIgnoreCase));
            if (order == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'order' must be one of: " + string.Join(", ", Orders.Select(candidate => candidate.Name).ToArray()) + ".");
            }
            bool queue = body.Queue == true;
            if (queue && order.QueuedJob == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "A " + order.Name + " order cannot be queued; give it without queue.");
            }
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);

            CommandContext context = CommandUtil.ContextFor(body.MapId);
            CommandUtil.RequireCurrentMap(context);
            Map map = context.Map;
            RequestKey key = RequestKey.For("order_pawn", requestId, map, route["pawnId"], order.Name, body.TargetId, body.X, body.Z, queue);
            return CommandReceipts.Once(context, key, () => Give(context, order, body, route["pawnId"], queue));
        }

        // Gives the order unless the pawn is already carrying it out. A queued order is already
        // given if the pawn is doing or has queued it; an immediate one only if the pawn is doing it
        // now, so a matching queued job is brought forward.
        private static CommandResult Give(CommandContext context, PawnOrder order, OrderPawnBody body, string pawnId, bool queue)
        {
            Map map = context.Map;
            Pawn pawn = CommandUtil.ResolvePlayerControlledPawn(context, pawnId);
            AgentLog.About("Order " + AgentLog.Name(pawn) + " to " + order.Name, pawn);
            LocalTargetInfo target = ResolveTarget(order, body, map, pawn);
            string ordered = AgentLog.Name(pawn) + " to " + OrderText(order.Name, target) + (queue ? " (queued)" : "");
            string outcome;
            string reason = null;
            List<Window> opened = new List<Window>();
            HashSet<int> jobsBefore = OrderedJob.Ids(pawn);
            if (order.IsDone(pawn, target) || HasJob(pawn, order, target, queue))
            {
                outcome = "alreadySatisfied";
            }
            else
            {
                outcome = Issue(order, pawn, target, map, queue, out reason, out opened);
            }
            if (outcome == "jobIssued")
            {
                AgentLog.Done("Ordered " + ordered, pawn, target);
            }
            else if (outcome == "alreadySatisfied")
            {
                AgentLog.NoChange(AgentLog.Name(pawn) + " was already set to " + OrderText(order.Name, target), pawn, target);
            }
            else if (outcome != WaitingOutcome)
            {
                AgentLog.Refused("Order " + ordered, reason, pawn, target);
            }

            Job current = pawn.CurJob;
            Building_Bed rescueBed = order.Name == "rescue" && current?.def == JobDefOf.Rescue
                && current.targetA.Thing == target.Thing ? current.targetB.Thing as Building_Bed : null;
            Dictionary<string, object> data = Dto.Obj(
                Dto.Field("order", order.Name),
                Dto.Field("queue", queue),
                Dto.Field("pawn", CommandUtil.PawnSummary(pawn)),
                Dto.Field("target", target.HasThing ? SummaryDto.ThingWithPosition(target.Thing) : Dto.Obj(Dto.Field("x", target.Cell.x), Dto.Field("z", target.Cell.z))),
                Dto.Field("outcome", outcome),
                Dto.Field("reason", reason),
                Dto.Field("destination", order.Target == TargetKind.Cell && current != null && current.def == JobDefOf.Goto ? Dto.Obj(Dto.Field("x", current.targetA.Cell.x), Dto.Field("z", current.targetA.Cell.z)) : null),
                Dto.Field("rescueBed", BedSummary(rescueBed)),
                Dto.Field("shot", RefusedShot(order, pawn, target, outcome)),
                Dto.Field("currentJob", PawnReadService.SerializeCurrentJob(pawn)),
                Dto.Field("queuedJobs", PawnReadService.SerializeQueuedJobs(pawn)));
            AddSubdueWarning(data, order, pawn, target);
            OrderedJob.Describe(data, pawn, jobsBefore, queue);
            if (outcome == WaitingOutcome)
            {
                FollowUps.Report(data, "order_pawn", "Order " + ordered, opened, selected: pawn);
                if (data.ContainsKey("dialogs"))
                {
                    AgentLog.WhenDone("Ordered " + ordered);
                }
                else
                {
                    AgentLog.Refused("Order " + ordered, reason, pawn, target);
                }
            }
            return new CommandResult(outcome == "jobIssued", data);
        }

        // An attack on someone already hurt or downed earlier: another downing can kill them.
        private static void AddSubdueWarning(Dictionary<string, object> data, PawnOrder order, Pawn pawn, LocalTargetInfo target)
        {
            if (order.Name != "attack")
            {
                return;
            }
            string warning = SubdueProbe.Warning(pawn, target.Thing as Pawn);
            if (warning != null)
            {
                data["warning"] = Dto.Obj(Dto.Field("code", "repeatSubdue"), Dto.Field("text", warning));
            }
        }

        // A refused attack says what stops the shot from where the pawn stands, as preview_fight
        // would: out of range, too close, or the wall that blocks the line, after the game's label.
        private static string DisabledReason(PawnOrder order, Pawn pawn, LocalTargetInfo target, FloatMenuOption option)
        {
            string label = option.Label.StripTags();
            string shot = order.Name == "attack" ? FightShots.Explain(pawn, target.Thing) : null;
            return WithShot(label, shot);
        }

        private static readonly char[] SentenceEnds = { '.', '!', '?', ':' };

        // The game's label ("Fire at X: Cannot hit target") ends without a full stop, so the
        // shot's explanation follows as its own sentence.
        internal static string WithShot(string label, string shot)
        {
            if (shot == null)
            {
                return label;
            }
            string trimmed = label.TrimEnd();
            bool ended = trimmed.Length > 0 && SentenceEnds.Contains(trimmed[trimmed.Length - 1]);
            return trimmed + (ended ? " " : ". ") + shot;
        }

        // preview_fight's shot row for a refused attack, or null for anything else.
        private static object RefusedShot(PawnOrder order, Pawn pawn, LocalTargetInfo target, string outcome)
        {
            if (order.Name != "attack" || outcome != "rejected" || !target.HasThing || !pawn.Spawned || !target.Thing.Spawned || pawn.Map != target.Thing.Map)
            {
                return null;
            }
            FightShots.Shot shot = FightShots.Assess(pawn, pawn.Position, target.Thing);
            return shot.Reason == null ? null : FightShots.Row(shot);
        }

        private static object BedSummary(Building_Bed bed)
        {
            return bed == null ? null : Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(bed)),
                Dto.Field("position", ReadUtil.Cell(bed.Position)),
                Dto.Field("medical", bed.Medical),
                Dto.Field("ambientTemperatureC", bed.AmbientTemperature));
        }

        private static string OrderText(string order, LocalTargetInfo target)
        {
            string what = target.HasThing ? AgentLog.Name(target.Thing) : "(" + target.Cell.x + ", " + target.Cell.z + ")";
            return order == "move" ? "go to " + what : order + " " + what;
        }

        private static LocalTargetInfo ResolveTarget(PawnOrder order, OrderPawnBody body, Map map, Pawn pawn)
        {
            if (order.Target == TargetKind.Cell)
            {
                if (!body.X.HasValue || !body.Z.HasValue)
                {
                    throw new CommandException(HttpStatus.BadRequest, "A " + order.Name + " order needs x and z.");
                }
                IntVec3 cell = new IntVec3(body.X.Value, 0, body.Z.Value);
                if (!cell.InBounds(map))
                {
                    throw new CommandException(HttpStatus.BadRequest, "x and z are outside the map.");
                }
                return cell;
            }
            if (string.IsNullOrWhiteSpace(body.TargetId))
            {
                throw new CommandException(HttpStatus.BadRequest, "A " + order.Name + " order needs targetId.");
            }
            // An item the ordering pawn already carries or wears counts too, so retrying an order it
            // has carried out finds the item. Another pawn's gear never does.
            if (order.Target == TargetKind.Item)
            {
                Thing own = OwnGear(pawn).FirstOrDefault(thing => thing.ThingID == body.TargetId || thing.GetUniqueLoadID() == body.TargetId);
                if (own != null)
                {
                    return own;
                }
            }
            IEnumerable<Thing> candidates = order.Target == TargetKind.Item ? map.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver)
                : order.Target == TargetKind.Pawn ? map.mapPawns.AllPawnsSpawned.Cast<Thing>()
                : map.mapPawns.AllPawnsSpawned.Cast<Thing>().Concat(map.listerThings.AllThings);
            Thing target = candidates.FirstOrDefault(thing => thing.HasId(body.TargetId) && PlayerSight.Sees(map, thing));
            if (target == null)
            {
                // Only a holder the player can see is named; one under fog is not found, as in reads.
                Pawn holder = order.Target == TargetKind.Item ? map.mapPawns.AllPawnsSpawned.FirstOrDefault(other => PawnReadService.Visible(map, other) && Holds(other, body.TargetId)) : null;
                throw holder != null
                    ? new CommandException(HttpStatus.Conflict, "That item is held by " + holder.LabelShortCap + ", not lying on the map; a pawn can only be ordered to take items on the ground or already its own.")
                    : new CommandException(HttpStatus.NotFound, "No such " + order.Target.ToString().ToLowerInvariant() + " on this map.");
            }
            return target;
        }

        private static bool InsideFiringRangeMinimum(Pawn pawn, LocalTargetInfo target)
        {
            Verb verb = pawn.equipment?.PrimaryEq?.PrimaryVerb;
            if (verb == null || verb.verbProps.IsMeleeAttack)
            {
                return false;
            }
            float minimum = verb.verbProps.EffectiveMinRange(target, pawn);
            return pawn.Position.DistanceToSquared(target.Cell) < minimum * minimum;
        }

        private static string Issue(PawnOrder order, Pawn pawn, LocalTargetInfo target, Map map, bool queue, out string reason, out List<Window> opened)
        {
            opened = new List<Window>();
            FloatMenuOption option;
            reason = MenuRefusal(order, pawn, target, map, out option);
            if (reason != null)
            {
                return "rejected";
            }
            string question = order.Question(pawn, target.Thing);
            if (queue)
            {
                reason = Enqueue(order, pawn, target, question);
                if (reason != null)
                {
                    return "rejected";
                }
            }
            else
            {
                // A question it raises is answered with answer_dialog, as after choose_pawn_action.
                opened = Choose(option);
                if (opened.Count > 0)
                {
                    reason = question ?? "The game is asking to confirm this order.";
                    return WaitingOutcome;
                }
            }
            return Taken(order, pawn, target, out reason);
        }

        // Why the menu would not give this order, or null with the option to choose: the pawn cannot
        // take orders, the order's provider refuses the pawn, there is no option for the target, the
        // option is disabled, or the order's own refusal applies.
        private static string MenuRefusal(PawnOrder order, Pawn pawn, LocalTargetInfo target, Map map, out FloatMenuOption option)
        {
            option = null;
            AcceptanceReport gate = FloatMenuMakerMap.ShouldGenerateFloatMenuForPawn(pawn);
            if (!gate.Accepted)
            {
                return string.IsNullOrWhiteSpace(gate.Reason) ? "The pawn cannot take orders right now." : gate.Reason.StripTags();
            }
            string reason;
            List<FloatMenuOption> options = Options(order, pawn, target, map, out reason);
            if (reason != null)
            {
                return reason;
            }
            option = PickOption(order, pawn, target, options);
            if (option == null)
            {
                return order.Target == TargetKind.Cell && target.Cell == pawn.Position
                    ? "The pawn is already on that cell; the game only orders moves to other cells."
                    : Unsuitable(order, target);
            }
            if (option.Disabled)
            {
                return DisabledReason(order, pawn, target, option);
            }
            return order.Refusal(pawn, target.Thing);
        }

        // Why there is no option for the target: the game gives another one in its place, or the target doesn't suit.
        private static string Unsuitable(PawnOrder order, LocalTargetInfo target)
        {
            return order.Instead(target.Thing) ?? order.TargetUnsuitable;
        }

        // The game drops Rescue for someone who only waits to be helped, and joins at once when they are.
        private static string HelpInstead(Pawn patient)
        {
            if (patient?.mindState == null || !patient.mindState.WillJoinColonyIfRescued)
            {
                return null;
            }
            string label = GameText.Clean(patient.IsPrisoner ? "FreePrisoner".Translate() : "OfferHelp".Translate());
            return "The game offers '" + label + "' here instead of Rescue, and " + patient.LabelShortCap + " joins at once. list_pawn_actions with this targetId gives the option; choose_pawn_action chooses it.";
        }

        // The menu's first option, except that a disabled attack inside minimum firing range takes the
        // game's enabled (melee) option instead.
        private static FloatMenuOption PickOption(PawnOrder order, Pawn pawn, LocalTargetInfo target, List<FloatMenuOption> options)
        {
            FloatMenuOption option = options.FirstOrDefault();
            if (order.Name == "attack" && option?.Disabled == true && InsideFiringRangeMinimum(pawn, target))
            {
                option = options.FirstOrDefault(candidate => !candidate.Disabled) ?? option;
            }
            return option;
        }

        // The menu option reads the shift key to decide whether to queue, so a queued order gives the
        // option's job itself, as the option does: unforbid an item, then order the job. A question the
        // game would ask cannot wait in the queue, so it becomes the refusal.
        private static string Enqueue(PawnOrder order, Pawn pawn, LocalTargetInfo target, string question)
        {
            if (question != null)
            {
                return question + " Give this order without queue so the player can answer.";
            }
            if (order.Target == TargetKind.Item)
            {
                target.Thing.SetForbidden(false);
            }
            pawn.jobs.TryTakeOrderedJob(order.QueuedJob(pawn, target), JobTag.Misc, requestQueueing: true);
            return null;
        }

        // Chooses the option as a click does, and returns the windows that opened.
        private static List<Window> Choose(FloatMenuOption option)
        {
            List<Window> before = FollowUps.Snapshot();
            option.Chosen(true, null);
            return FollowUps.OpenedSince(before);
        }

        // Whether the pawn now has the order's job, doing or queued; for a move any cell counts, as the
        // game picks the exact one.
        private static string Taken(PawnOrder order, Pawn pawn, LocalTargetInfo target, out string reason)
        {
            reason = null;
            if (HasJob(pawn, order, target, true) || (order.Target == TargetKind.Cell && HasJob(pawn, order, LocalTargetInfo.Invalid, true)))
            {
                return "jobIssued";
            }
            reason = "The pawn did not take the job.";
            return "rejected";
        }

        // The options the menu would show for this click, gathered with the order's provider as the
        // current one, as FloatMenuMakerMap does: that is what makes the provider's rules about
        // which pawns may take the order apply, such as only drafted pawns.
        private static List<FloatMenuOption> Options(PawnOrder order, Pawn pawn, LocalTargetInfo target, Map map, out string reason)
        {
            reason = null;
            FloatMenuOptionProvider provider = order.Provider();
            Vector3 click = target.HasThing ? target.Thing.DrawPos : target.Cell.ToVector3Shifted();
            FloatMenuContext context = new FloatMenuContext(new List<Pawn> { pawn }, click, map);
            FloatMenuOptionProvider previous = FloatMenuMakerMap.currentProvider;
            FloatMenuMakerMap.currentProvider = provider;
            try
            {
                if (context.FirstSelectedPawn == null)
                {
                    reason = order.DraftedOnly && !pawn.Drafted
                        ? "Only a drafted pawn can be ordered to " + order.Name + "; draft " + pawn.LabelShort + " with set_pawn_drafted first."
                        : order.PawnUnable;
                    return null;
                }
                if (!provider.Applies(context))
                {
                    reason = order.PawnUnable;
                    return null;
                }
                switch (order.Target)
                {
                    case TargetKind.Cell:
                        return provider.GetOptions(context).ToList();
                    case TargetKind.Pawn:
                        return provider.TargetPawnValid((Pawn)target.Thing, context) ? provider.GetOptionsFor((Pawn)target.Thing, context).ToList() : new List<FloatMenuOption>();
                    default:
                        return provider.TargetThingValid(target.Thing, context) ? provider.GetOptionsFor(target.Thing, context).ToList() : new List<FloatMenuOption>();
                }
            }
            finally
            {
                FloatMenuMakerMap.currentProvider = previous;
            }
        }

        // Whether the pawn is doing, or with includeQueued has queued, one of the order's jobs on the
        // target. An invalid target matches any target, for orders where the game picks the exact cell.
        private static bool HasJob(Pawn pawn, PawnOrder order, LocalTargetInfo target, bool includeQueued)
        {
            JobDef[] jobs = order.Jobs();
            Func<Job, bool> matches = job => jobs.Contains(job.def) && (!target.IsValid || (target.HasThing ? job.targetA.Thing == target.Thing : job.targetA.Cell == target.Cell));
            if (pawn.CurJob != null && matches(pawn.CurJob))
            {
                return true;
            }
            return includeQueued && pawn.jobs != null && pawn.jobs.jobQueue != null && pawn.jobs.jobQueue.Any(queued => matches(queued.job));
        }

        private static IEnumerable<Thing> OwnGear(Pawn pawn)
        {
            IEnumerable<Thing> equipment = pawn.equipment == null ? Enumerable.Empty<Thing>() : pawn.equipment.AllEquipmentListForReading.Cast<Thing>();
            IEnumerable<Thing> apparel = pawn.apparel == null ? Enumerable.Empty<Thing>() : pawn.apparel.WornApparel.Cast<Thing>();
            return equipment.Concat(apparel);
        }

        private static bool Holds(Pawn pawn, string id)
        {
            IEnumerable<Thing> inventory = pawn.inventory == null ? Enumerable.Empty<Thing>() : pawn.inventory.innerContainer;
            return OwnGear(pawn).Concat(inventory).Any(thing => thing.HasId(id));
        }

        // FloatMenuOptionProvider_Equip offers equipping a persona weapon while the pawn is bonded to
        // another, but only explains why it cannot.
        private static string EquipRefusal(Pawn pawn, Thing item)
        {
            return EquipmentUtility.AlreadyBondedToWeapon(item, pawn) ? "The pawn is already bonded to another persona weapon." : null;
        }

        // It asks first before equipping a persona weapon, which bonds the pawn to it.
        private static string EquipQuestion(Pawn pawn, Thing item)
        {
            return EquipmentUtility.GetPersonaWeaponConfirmationText(item, pawn).NullOrEmpty() ? null : "Equipping this persona weapon would bond the pawn to it, so the game asks the player first.";
        }

        // FloatMenuOptionProvider_Wear asks first when a mechanitor would take off apparel that gives
        // mech bandwidth and lose control of mechs.
        private static string WearQuestion(Pawn pawn, Thing item)
        {
            Apparel apparel = item as Apparel;
            Apparel replaced = apparel == null ? null : ApparelUtility.GetApparelReplacedByNewApparel(pawn, apparel);
            List<Pawn> lostMechs;
            int bandwidthLost;
            if (replaced == null || !ModsConfig.BiotechActive || !MechanitorUtility.IsMechanitor(pawn) || !pawn.apparel.Wearing(replaced)
                || !MechanitorUtility.TryGetMechsLostFromDroppingThing(pawn, replaced, out lostMechs, out bandwidthLost))
            {
                return null;
            }
            return "Taking off " + replaced.LabelShort + " would lose control of " + lostMechs.Count + " mechs, so the game asks the player first.";
        }

        // One kind of order: what it targets, the game's menu provider for it (which makes the checks
        // and explains refusals), the jobs that carry it out, when it already holds, and the cases
        // where the menu refuses or stops to ask the player without saying so in the option. Only
        // orders that say how to build their job directly can be queued.
        private sealed class PawnOrder
        {
            public string Name;
            public TargetKind Target;
            public bool DraftedOnly;
            public Func<JobDef[]> Jobs;
            public Func<FloatMenuOptionProvider> Provider;
            public Func<Pawn, LocalTargetInfo, bool> IsDone = (pawn, target) => false;
            public Func<Pawn, Thing, string> Refusal = (pawn, target) => null;
            public Func<Pawn, Thing, string> Question = (pawn, target) => null;
            public Func<Pawn, LocalTargetInfo, Job> QueuedJob;
            public string PawnUnable;
            public string TargetUnsuitable;
            public Func<Thing, string> Instead = target => null;
        }

        [DataContract]
        private sealed class OrderPawnBody
        {
            [DataMember(Name = "mapId")]
            public string MapId { get; set; }

            [DataMember(Name = "order")]
            public string Order { get; set; }

            [DataMember(Name = "targetId")]
            public string TargetId { get; set; }

            [DataMember(Name = "x")]
            public int? X { get; set; }

            [DataMember(Name = "z")]
            public int? Z { get; set; }

            [DataMember(Name = "queue")]
            public bool? Queue { get; set; }

            [DataMember(Name = "requestId")]
            public string RequestId { get; set; }
        }
    }
}
