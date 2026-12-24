using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    // set_pawn_assignment's kinds for the Animals tab: master, the checkboxes for a trained animal, and the
    // auto-slaughter limits of its species. Why they are settings here: docs/DESIGN.md#animals-and-captives
    internal static partial class PawnAssignmentCommandService
    {
        private const string NoMaster = "none";

        // The Animals tab's checkboxes, each kept in the animal's settings.
        private static readonly Dictionary<string, AnimalSwitch> Switches = new Dictionary<string, AnimalSwitch>
        {
            { PawnSettingRules.FollowDrafted, new AnimalSwitch("follow while drafted", settings => settings.followDrafted, (settings, on) => settings.followDrafted = on) },
            { PawnSettingRules.FollowFieldwork, new AnimalSwitch("follow during field work", settings => settings.followFieldwork, (settings, on) => settings.followFieldwork = on) },
            { PawnSettingRules.AnimalDig, new AnimalSwitch("digging", settings => settings.animalDig, (settings, on) => settings.animalDig = on) },
            { PawnSettingRules.AnimalForage, new AnimalSwitch("foraging", settings => settings.animalForage, (settings, on) => settings.animalForage = on) },
        };

        private static CommandResult SetSwitch(CommandContext context, string pawnId, SetPawnAssignmentBody body, string kind)
        {
            if (!body.Enabled.HasValue)
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field 'enabled'.");
            }
            AnimalSwitch each = Switches[kind];
            Pawn pawn = ResolveFor(context, pawnId, kind);
            Attempt(pawn, each.Words);
            bool previous = each.Get(pawn.playerSettings);
            bool wanted = body.Enabled.Value;
            each.Set(pawn.playerSettings, wanted);
            Report(pawn, each.Words, wanted ? "on" : "off", previous != wanted);
            bool follows = kind == PawnSettingRules.FollowDrafted || kind == PawnSettingRules.FollowFieldwork;
            return new CommandResult(previous != wanted, Dto.Obj(
                Dto.Field("assignmentKind", kind),
                Dto.Field("pawn", CommandUtil.PawnSummary(pawn)),
                Dto.Field("previousEnabled", previous),
                Dto.Field("enabled", wanted),
                Dto.Field("warning", wanted && follows && pawn.playerSettings.Master == null ? "It has no master to follow: set master first." : null)));
        }

        private static CommandResult SetMaster(CommandContext context, string pawnId, SetPawnAssignmentBody body)
        {
            if (string.IsNullOrWhiteSpace(body.MasterId))
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field 'masterId'. Give a colonist's id, or none.");
            }
            Pawn animal = ResolveFor(context, pawnId, PawnSettingRules.Master);
            Attempt(animal, "master");
            Pawn master = ResolveMaster(animal, body.MasterId.Trim());
            Pawn previous = animal.playerSettings.Master;
            animal.playerSettings.Master = master;
            Report(animal, "master", master == null ? "nobody" : AgentLog.Name(master), previous != master);
            bool follows = animal.playerSettings.followDrafted || animal.playerSettings.followFieldwork;
            return new CommandResult(previous != master, Dto.Obj(
                Dto.Field("assignmentKind", PawnSettingRules.Master),
                Dto.Field("pawn", CommandUtil.PawnSummary(animal)),
                Dto.Field("previousMaster", previous == null ? null : CommandUtil.PawnSummary(previous)),
                Dto.Field("master", master == null ? null : CommandUtil.PawnSummary(master)),
                Dto.Field("note", master != null && !follows ? "It follows its master only with followDrafted or followFieldwork on." : null)));
        }

        // As the Master column's menu offers colonists, with its reason for one it greys out.
        private static Pawn ResolveMaster(Pawn animal, string masterId)
        {
            if (string.Equals(masterId, NoMaster, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            Pawn master = PawnsFinder.AllMaps_FreeColonistsSpawned.FirstOrDefault(each => each.HasId(masterId));
            if (master == null)
            {
                throw new CommandException(HttpStatus.NotFound, "No free colonist '" + masterId + "' on a map to be the master.");
            }
            if (TrainableUtility.CanBeMaster(master, animal))
            {
                return master;
            }
            int level = master.skills.GetSkill(SkillDefOf.Animals).Level;
            int needed = TrainableUtility.MinimumHandlingSkill(animal);
            string why = level < needed
                ? "SkillTooLow".Translate(SkillDefOf.Animals.LabelCap, level, needed).Resolve().StripTags()
                : "the game does not allow it, as for a dryad whose tree is connected to someone else";
            throw new CommandException(HttpStatus.Conflict, AgentLog.Name(master) + " can't be " + AgentLog.Name(animal) + "'s master: " + why + ".");
        }

        // The limits are the species', and any of its animals names it.
        private static CommandResult SetAutoSlaughter(CommandContext context, string pawnId, SetPawnAssignmentBody body)
        {
            string invalid = AutoSlaughterLimits.Invalid(body.Limits);
            if (invalid != null)
            {
                throw new CommandException(HttpStatus.BadRequest, invalid);
            }
            Pawn animal = ResolveFor(context, pawnId, PawnSettingRules.AutoSlaughter);
            AgentLog.About("Change the auto-slaughter limits for " + animal.def.label, animal);
            AutoSlaughterManager manager = animal.MapHeld?.autoSlaughterManager;
            AutoSlaughterConfig config = manager?.configs.FirstOrDefault(each => each.animal == animal.def);
            if (config == null)
            {
                throw new CommandException(HttpStatus.Conflict, "The game keeps no auto-slaughter limits for " + animal.def.label + " here.");
            }
            AutoSlaughterLimits previous = AutoSlaughterLimits.Of(config);
            List<Pawn> marked = manager.AnimalsToSlaughter.ToList();
            AutoSlaughterLimits wanted = previous.With(body.Limits);
            Apply(manager, config, wanted);
            List<Pawn> added = manager.AnimalsToSlaughter.Except(marked).ToList();
            if (added.Count > 0 && body.Accept != true)
            {
                Apply(manager, config, previous);
                throw new CommandException(HttpStatus.Conflict, Consent.Ask(SlaughterAtOnce(added.Select(AgentLog.Name).ToArray())));
            }
            bool changed = !wanted.Same(previous);
            LogLimits(animal, changed);
            Dictionary<string, object> reply = Dto.Obj(
                Dto.Field("assignmentKind", PawnSettingRules.AutoSlaughter),
                Dto.Field("species", animal.def.defName),
                Dto.Field("previousLimits", previous.Describe()),
                Dto.Field("limits", wanted.Describe()));
            AddMarked(reply, manager.AnimalsToSlaughter.Where(each => each.def == animal.def).ToList(), CommandUtil.PawnSummary);
            return new CommandResult(changed, reply);
        }

        // A big herd would not fit a reply, so only the first are named.
        internal static void AddMarked(Dictionary<string, object> reply, List<Pawn> marked, Func<Pawn, object> row)
        {
            reply["toSlaughterCount"] = marked.Count;
            reply["toSlaughter"] = marked.Take(MaxNamed).Select(row).ToArray();
        }

        internal static string SlaughterAtOnce(string[] names)
        {
            string more = names.Length > MaxNamed ? " and " + (names.Length - MaxNamed) + " more" : "";
            return "Handlers would slaughter " + AgentLog.Count(names.Length, "animal") + " at once: " + string.Join(", ", names.Take(MaxNamed).ToArray()) + more + ".";
        }

        private static void Apply(AutoSlaughterManager manager, AutoSlaughterConfig config, AutoSlaughterLimits limits)
        {
            limits.Write(config);
            manager.Notify_ConfigChanged();
        }

        private static void LogLimits(Pawn animal, bool changed)
        {
            if (changed)
            {
                AgentLog.Done("Set the auto-slaughter limits for " + animal.def.label, animal);
            }
            else
            {
                AgentLog.NoChange("The auto-slaughter limits for " + animal.def.label + " were already set", animal);
            }
        }

        private sealed class AnimalSwitch
        {
            public readonly string Words;
            public readonly Func<Pawn_PlayerSettings, bool> Get;
            public readonly Action<Pawn_PlayerSettings, bool> Set;

            public AnimalSwitch(string words, Func<Pawn_PlayerSettings, bool> get, Action<Pawn_PlayerSettings, bool> set)
            {
                Words = words;
                Get = get;
                Set = set;
            }
        }
    }

    // One species' row of the Manage auto-slaughter window. A field left out keeps its value; -1 is no limit.
    [DataContract]
    internal sealed class AutoSlaughterLimits
    {
        [DataMember(Name = "total")] public int? Total { get; set; }
        [DataMember(Name = "males")] public int? Males { get; set; }
        [DataMember(Name = "malesYoung")] public int? MalesYoung { get; set; }
        [DataMember(Name = "females")] public int? Females { get; set; }
        [DataMember(Name = "femalesYoung")] public int? FemalesYoung { get; set; }
        [DataMember(Name = "pregnant")] public bool? Pregnant { get; set; }
        [DataMember(Name = "bonded")] public bool? Bonded { get; set; }

        private int?[] Counts
        {
            get { return new[] { Total, Males, MalesYoung, Females, FemalesYoung }; }
        }

        // Why these can't be set, or null.
        public static string Invalid(AutoSlaughterLimits limits)
        {
            if (limits == null || (limits.Counts.All(count => count == null) && limits.Pregnant == null && limits.Bonded == null))
            {
                return "Missing required field 'limits'. Give at least one of total, males, malesYoung, females, femalesYoung, pregnant, bonded.";
            }
            return limits.Counts.Any(count => count < AutoSlaughterConfig.NoLimit) ? "Each limit is 0 or more, or -1 for no limit." : null;
        }

        public static AutoSlaughterLimits Of(AutoSlaughterConfig config)
        {
            return new AutoSlaughterLimits
            {
                Total = config.maxTotal, Males = config.maxMales, MalesYoung = config.maxMalesYoung,
                Females = config.maxFemales, FemalesYoung = config.maxFemalesYoung,
                Pregnant = config.allowSlaughterPregnant, Bonded = config.allowSlaughterBonded
            };
        }

        public AutoSlaughterLimits With(AutoSlaughterLimits asked)
        {
            return new AutoSlaughterLimits
            {
                Total = asked.Total ?? Total, Males = asked.Males ?? Males, MalesYoung = asked.MalesYoung ?? MalesYoung,
                Females = asked.Females ?? Females, FemalesYoung = asked.FemalesYoung ?? FemalesYoung,
                Pregnant = asked.Pregnant ?? Pregnant, Bonded = asked.Bonded ?? Bonded
            };
        }

        public bool Same(AutoSlaughterLimits other)
        {
            return Counts.SequenceEqual(other.Counts) && Pregnant == other.Pregnant && Bonded == other.Bonded;
        }

        // The window keeps what was typed beside each number, so that text is dropped with the old value.
        public void Write(AutoSlaughterConfig config)
        {
            config.maxTotal = Total.Value;
            config.maxMales = Males.Value;
            config.maxMalesYoung = MalesYoung.Value;
            config.maxFemales = Females.Value;
            config.maxFemalesYoung = FemalesYoung.Value;
            config.allowSlaughterPregnant = Pregnant.Value;
            config.allowSlaughterBonded = Bonded.Value;
            config.uiMaxTotalBuffer = config.uiMaxMalesBuffer = config.uiMaxMalesYoungBuffer = null;
            config.uiMaxFemalesBuffer = config.uiMaxFemalesYoungBuffer = null;
        }

        // Null when the species has no limit, whatever its checkboxes say.
        public Dictionary<string, object> DescribeIfAny()
        {
            return Counts.All(count => count == AutoSlaughterConfig.NoLimit) ? null : Describe();
        }

        public Dictionary<string, object> Describe()
        {
            return Dto.Obj(
                Dto.Field("total", Total),
                Dto.Field("males", Males),
                Dto.Field("malesYoung", MalesYoung),
                Dto.Field("females", Females),
                Dto.Field("femalesYoung", FemalesYoung),
                Dto.Field("pregnant", Pregnant),
                Dto.Field("bonded", Bonded));
        }
    }

    // Asking before a step that can't be taken back: refused with what it does until accept is true.
    internal static class Consent
    {
        public static string Ask(string consequence)
        {
            return consequence + " Send accept: true to go ahead.";
        }

        public static void Require(bool? accept, string consequence)
        {
            if (accept != true)
            {
                throw new CommandException(HttpStatus.Conflict, Ask(consequence));
            }
        }
    }
}
