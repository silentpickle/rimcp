using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Settings;
using Verse;

namespace RiMCP.Command
{
    internal sealed class ActionOrigin
    {
        // Null for the game's own content (Core and the DLCs).
        public string Mod;
        public string Type;
        public string Unsupported;
        // Any option or button may go on to ask for a target; this is set when it is known to.
        public bool AsksTarget;
        // What the game says such an option will do, when it says so elsewhere.
        public string Caution;
        // What it does that can't be taken back, or null. It then needs irreversible: true.
        public string Irreversible;
        // A tool of another access group that does the same, or null. The press goes by that tool's switch.
        public string StandsFor;

        public bool IsMod
        {
            get { return Mod != null; }
        }
    }

    // The game's own right-click options and buttons, audited for 1.6 and 1.7: those with a tool of
    // their own, and the few no call can finish, are refused. Anything a mod adds is mod content.
    // Why: docs/DESIGN.md#what-stays-refused
    internal static class GameActions
    {
        private static readonly Assembly Game = typeof(Pawn).Assembly;

        // Every provider in the game, so one added in an update is noticed. The generic ones (a
        // thing's, a zone's, or a lord's own options, and work givers) are judged by Origins.
        public static readonly Dictionary<string, string> Providers = new Dictionary<string, string>
        {
            { "FloatMenuOptionProvider_Arrest", null },
            { "FloatMenuOptionProvider_BringBabyToSafety", null },
            { "FloatMenuOptionProvider_CaptureEntity", null },
            { "FloatMenuOptionProvider_CapturePawn", null },
            { "FloatMenuOptionProvider_CarryDeathrestingToCasket", null },
            { "FloatMenuOptionProvider_CarryMechToCharger", null },
            { "FloatMenuOptionProvider_CarryPawn", null },
            { "FloatMenuOptionProvider_CarryPawnToExit", null },
            { "FloatMenuOptionProvider_CarryToBiosculpterPod", null },
            { "FloatMenuOptionProvider_CarryToCryptosleepCasket", null },
            { "FloatMenuOptionProvider_CarryToShuttle", null },
            { "FloatMenuOptionProvider_CarryingPawn", null },
            { "FloatMenuOptionProvider_Childcare", null },
            { "FloatMenuOptionProvider_CleanRoom", null },
            { "FloatMenuOptionProvider_Deathrest", null },
            { "FloatMenuOptionProvider_DraftedAttack", null },
            { "FloatMenuOptionProvider_DraftedMove", null },
            { "FloatMenuOptionProvider_DraftedRepair", null },
            { "FloatMenuOptionProvider_DraftedTend", null },
            { "FloatMenuOptionProvider_DressOtherPawn", null },
            { "FloatMenuOptionProvider_DropEquipment", null },
            { "FloatMenuOptionProvider_EnterMapPortal", null },
            { "FloatMenuOptionProvider_Equip", null },
            { "FloatMenuOptionProvider_ExtinguishFires", null },
            { "FloatMenuOptionProvider_FromLord", null },
            { "FloatMenuOptionProvider_FromThing", null },
            { "FloatMenuOptionProvider_FromZone", null },
            { "FloatMenuOptionProvider_GhoulRest", null },
            { "FloatMenuOptionProvider_HackAncientTerminal", null },
            { "FloatMenuOptionProvider_HandleCorpse", null },
            { "FloatMenuOptionProvider_Ingest", null },
            { "FloatMenuOptionProvider_InvokeArchotech", null },
            { "FloatMenuOptionProvider_LoadCaravan", null },
            { "FloatMenuOptionProvider_LoadOntoPackAnimal", null },
            { "FloatMenuOptionProvider_Mechanitor", null },
            { "FloatMenuOptionProvider_OfferHelp", null },
            { "FloatMenuOptionProvider_OpenThing", null },
            { "FloatMenuOptionProvider_PickUpItem", null },
            { "FloatMenuOptionProvider_PrisonerBloodfeed", null },
            { "FloatMenuOptionProvider_PutOutFireOnPawn", null },
            { "FloatMenuOptionProvider_Relic", null },
            { "FloatMenuOptionProvider_Reload", null },
            { "FloatMenuOptionProvider_RemoveMechlink", null },
            { "FloatMenuOptionProvider_RescuePawn", null },
            { "FloatMenuOptionProvider_ReturnSlaveToBed", null },
            { "FloatMenuOptionProvider_Romance", null },
            { "FloatMenuOptionProvider_StartRitual", null },
            { "FloatMenuOptionProvider_Strip", null },
            { "FloatMenuOptionProvider_Trade", null },
            { "FloatMenuOptionProvider_TransferEntity", null },
            { "FloatMenuOptionProvider_Wear", null },
            { "FloatMenuOptionProvider_WorkGivers", null },
            { "FloatMenuOptionProvider_Xenogerm", null }
        };

        // By the type whose code an option runs, or a base type of one, and for a thing's own options
        // the thing clicked and its components. An option whose window opens later is refused only if
        // answer_dialog can't drive that window. Why: docs/DESIGN.md#windows-that-open-later
        private static readonly Dictionary<string, Func<string>> Origins = new Dictionary<string, Func<string>>
        {
            // Its window has no Escape, so it would hold the clock if it could not be answered.
            { "Building_StylingStation", () => DrawPatches.Obstacle.Value },
            { "CompPilotConsole", () => "Piloting picks where to fly with the game's tile picker once the crew is ready, then places the whole gravship on the new map by hand. Neither is a window or a target, so agents cannot pilot yet." }
        };

        public static readonly Dictionary<string, string> ButtonTypes = new Dictionary<string, string>
        {
            { "Command_Action", null },
            { "Command_ActionWithCooldown", null },
            { "Command_ActionWithLimitedUseCount", null },
            { "Command_ColorIcon", null },
            { "Command_GroupedTempChange", null },
            { "Command_SelectStorage", null },
            { "Command_PsychicRitual", null },
            { "Command_Toggle", null },
            { "Command_Hide", null },
            { "Command_Hide_Plans", null },
            { "Command_Hide_ZoneFishing", null },
            { "Command_Hide_ZoneGrow", null },
            { "Command_Hide_ZoneStockpile", null },
            { "Command_Target", null },
            { "Command_VerbTarget", null },
            { "Command_VerbOwner", null },
            { "Command_Ability", null },
            { "Command_Psycast", null },
            { "Command_AbilitySpeech", null },
            { "Command_AbilityTrial", null },
            { "Command_CallBossgroup", null },
            { "Command_SetPlantToGrow", null },
            { "Command_SetTargetFuelLevel", null },
            { "Command_SetBedOwnerType", null },
            { "Command_SetNeuralSuperchargerAutoUse", null },
            { "Command_BestowerCeremony", null },
            { "Command_Ritual", null },
            { "Command_LoadToTransporter", null },
            { "Command_Settle", "Settle with settle_caravan." }
        };

        // By any type whose code a press runs, or a base type of one: found by following buttons'
        // callbacks into the helpers they call, and ability parts into the windows they open.
        private static readonly Dictionary<string, string> ButtonOrigins = new Dictionary<string, string>
        {
            { "CompLaunchable", "Launch with commit_launch." },
            { "WorldGizmoUtility", "It opens the caravan window; form one with commit_caravan_draft." },
            { "CompAssignableToPawn", "It opens the owner window; use assign_owner instead." },
            { "BuildCopyCommandUtility", "It starts placing a copy on the player's screen; place copies with place_blueprint." }
        };

        // Buttons and options that do the work of a tool in another access group, by the type whose code
        // runs or a base type of one. Why: docs/DESIGN.md#what-stays-refused
        private static readonly Dictionary<string, string> StandIns = new Dictionary<string, string>
        {
            { "Command_LoadToTransporter", LaunchService.CommitTool },
            { "CompTransporter", LaunchService.CommitTool },
            { "Designator_Install", "place_blueprint" },
            { "CompHitchingSpot", "commit_caravan_draft" },
            { "CompForbiddable", "designate" },
            { "CompTempControl", "set_target_temperature" },
            { "StorageSettingsClipboard", "set_storage" },
            { "Command_Ritual", "start_ritual" },
            { "Command_AbilitySpeech", "start_ritual" },
            { "FloatMenuOptionProvider_StartRitual", "start_ritual" }
        };

        private const string RoyalLaunch = "Launch with commit_launch.";
        internal const string DevelopmentButton = "A development-mode tool, not part of play.";
        // The game writes these in English whatever its language. "Dev" alone may start a name.
        private static readonly string[] DevelopmentPrefixes = { "DEV:", "(Debug)", "Debug:", "Dev tool", "Devtool" };
        // The debug part of the Quests tab has no prefix: these, and any label with a quest part's class in it.
        private static readonly string[] QuestDebugPrefixes = { "Send signal", "Send defined signal", "Copy debug to clipboard", "Generate random subquest", "AddQuest " };
        private const string QuestPartClass = "QuestPart_";

        internal static bool DevelopmentOnly(string label)
        {
            return label != null && (StartsWithAny(label, DevelopmentPrefixes) || (Prefs.DevMode && QuestDebug(label)));
        }

        private static bool QuestDebug(string label)
        {
            return StartsWithAny(label, QuestDebugPrefixes) || label.Contains(QuestPartClass);
        }

        private static bool StartsWithAny(string label, string[] prefixes)
        {
            return prefixes.Any(prefix => label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }

        public static string OptionOriginReason(string type)
        {
            Func<string> reason;
            return Origins.TryGetValue(type, out reason) ? reason() : null;
        }

        public static string ButtonOriginReason(string type)
        {
            string reason;
            return ButtonOrigins.TryGetValue(type, out reason) ? reason : null;
        }

        private static string StandIn(IEnumerable<Type> code)
        {
            string tool = null;
            return code.SelectMany(Lineage).Any(each => StandIns.TryGetValue(each.Name, out tool)) ? tool : null;
        }

        // Why agents can't press this now, or null.
        public static string Barred(ActionOrigin origin)
        {
            return origin.Unsupported ?? SwitchedOff(origin.StandsFor, BridgeRuntime.Access);
        }

        // Why a press that does this tool's work is refused, or null while the tool is on.
        internal static string SwitchedOff(string tool, AccessState access)
        {
            return tool == null || access.AllowsTool(tool) ? null : "It does what " + tool + " does, which is off in RimMCP settings.";
        }

        public static ActionOrigin ForOption(FloatMenuOptionProvider provider, FloatMenuOption option, Thing clicked)
        {
            Type type = OriginType(option.action) ?? provider.GetType();
            ActionOrigin origin = Of(new[] { type, provider.GetType() });
            origin.AsksTarget = AimedOptions.Asks(provider.GetType().Name, type.Name);
            origin.Irreversible = origin.IsMod ? null : Irreversible.Activation(ActsOn(option.action, type), clicked, null);
            origin.Caution = origin.AsksTarget && origin.Irreversible == null ? AimedOptions.Caution(clicked, type.Name) : null;
            if (DevelopmentOnly(option.Label))
            {
                origin.Unsupported = DevelopmentButton;
                return origin;
            }
            if (origin.IsMod)
            {
                return origin;
            }
            origin.StandsFor = StandIn(new[] { type, provider.GetType() });
            string reason;
            if (Providers.TryGetValue(provider.GetType().Name, out reason) && reason != null)
            {
                origin.Unsupported = reason;
                return origin;
            }
            IEnumerable<Type> code = provider is FloatMenuOptionProvider_FromThing && clicked != null ? new[] { type }.Concat(Owners(clicked)) : new[] { type };
            origin.Unsupported = code.SelectMany(Lineage).Select(each => OptionOriginReason(each.Name)).FirstOrDefault(found => found != null);
            return origin;
        }

        public static ActionOrigin ForButton(Verse.Command command)
        {
            Command_Ability button = command as Command_Ability;
            return ForButton(command, button == null ? null : button.Ability);
        }

        // Tests give the ability apart: a Command_Ability's static fields need the game's textures.
        internal static ActionOrigin ForButton(Verse.Command command, Ability ability)
        {
            Type type = OriginType(Callback(command)) ?? command.GetType();
            List<Type> code = CodeTypes(command, type, ability).Where(each => each != null).ToList();
            ActionOrigin origin = Of(code);
            if (DevelopmentOnly(command.Label))
            {
                origin.Unsupported = DevelopmentButton;
                return origin;
            }
            if (origin.IsMod)
            {
                return origin;
            }
            origin.StandsFor = StandIn(code);
            if (command is Designator)
            {
                origin.AsksTarget = command is Designator_Install;
                origin.Unsupported = origin.AsksTarget ? null
                    : command is Designator_Build || command is Designator_Dropdown
                        ? "It starts placing a building on the player's screen; place it with place_blueprint."
                        : OrderNames.ButtonRefusal(command.GetType());
                return origin;
            }
            string reason;
            if (!ButtonTypes.TryGetValue(command.GetType().Name, out reason))
            {
                reason = "RimMCP does not know this kind of button yet.";
            }
            origin.AsksTarget = command is Command_Action && Lineage(type).Any(each => AimedOptions.ButtonAsks(each.Name));
            origin.Irreversible = Irreversible.Activation(ActsOn(Callback(command), type), null, () => command.Desc);
            origin.Unsupported = reason ?? ShuttleReason(type.Name, Callback(command)?.Method.Name) ?? code.SelectMany(Lineage).Select(each => ButtonOriginReason(each.Name)).FirstOrDefault(found => found != null);
            return origin;
        }

        // A royal shuttle's Launch button has a tool of its own. The others on a waiting shuttle, Send and
        // Dismiss, act at once. They all run in the same type, so the method tells them apart.
        internal static string ShuttleReason(string type, string method)
        {
            return type == "ShipJob_Wait" && method != null && method.Contains("LaunchAction") ? RoyalLaunch : null;
        }

        public static Delegate Callback(Verse.Command command)
        {
            Command_Action action = command as Command_Action;
            if (action != null)
            {
                return action.action;
            }
            Command_Toggle toggle = command as Command_Toggle;
            if (toggle != null)
            {
                return toggle.toggleAction;
            }
            Command_Target target = command as Command_Target;
            return target == null ? null : target.action;
        }

        private static IEnumerable<Type> CodeTypes(Verse.Command command, Type callback, Ability ability)
        {
            yield return callback;
            yield return PressedBy(command);
            Command_Target target = command as Command_Target;
            if (target != null && target.targetingParams != null && target.targetingParams.validator != null)
            {
                yield return OriginType(target.targetingParams.validator);
            }
            Command_VerbTarget verb = command as Command_VerbTarget;
            if (verb != null && verb.verb != null)
            {
                yield return verb.verb.GetType();
            }
            if (ability != null)
            {
                yield return ability.GetType();
                if (ability.verb != null)
                {
                    yield return ability.verb.GetType();
                }
                if (ability.comps != null)
                {
                    foreach (AbilityComp comp in ability.comps)
                    {
                        yield return comp.GetType();
                    }
                }
            }
        }

        private static IEnumerable<Type> Owners(Thing thing)
        {
            yield return thing.GetType();
            ThingWithComps owner = thing as ThingWithComps;
            if (owner != null && owner.AllComps != null)
            {
                foreach (ThingComp comp in owner.AllComps)
                {
                    yield return comp.GetType();
                }
            }
        }

        // What an action belongs to: the type its code is written in, then the one it runs on, each with
        // its base types. The game writes the button of every interactable part once, in their base type.
        private static IEnumerable<Type> ActsOn(Delegate callback, Type written)
        {
            return Lineage(written).Concat(Lineage(Owner(callback)?.GetType()));
        }

        private static IEnumerable<Type> Lineage(Type type)
        {
            for (Type each = type; each != null && each != typeof(object); each = each.BaseType)
            {
                yield return each;
            }
        }

        public static Type PressedBy(Verse.Command command)
        {
            MethodInfo method = command.GetType().GetMethod("ProcessInput", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(UnityEngine.Event) }, null);
            return method == null ? command.GetType() : method.DeclaringType;
        }

        // The outermost type around a lambda's compiler-made class.
        public static Type OriginType(Delegate callback)
        {
            if (callback == null)
            {
                return null;
            }
            Type type = callback.Method.DeclaringType;
            while (type != null && type.DeclaringType != null)
            {
                type = type.DeclaringType;
            }
            return type;
        }

        // What a callback runs on: the object itself, or the one a lambda's closure keeps. Null for code
        // that runs on nothing.
        public static object Owner(Delegate callback)
        {
            Type type = OriginType(callback);
            object target = callback?.Target;
            // Code made while the game runs, as some mods do, is written in no type.
            if (target == null || type == null || type.IsInstanceOfType(target))
            {
                return target;
            }
            FieldInfo kept = target.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).FirstOrDefault(field => type.IsAssignableFrom(field.FieldType));
            return kept?.GetValue(target);
        }

        // RimMCP's own code counts, such as the confirmation it opens before accepting a quest.
        public static bool IsGame(Assembly assembly)
        {
            return assembly == Game || assembly == typeof(GameActions).Assembly;
        }

        public static ActionOrigin Of(IEnumerable<Type> code)
        {
            List<Type> types = code.Where(type => type != null).ToList();
            Type mod = types.FirstOrDefault(type => !IsGame(type.Assembly));
            return new ActionOrigin { Type = types.Count == 0 ? null : types[0].Name, Mod = mod == null ? null : ModName(mod.Assembly) };
        }

        public static string ModName(Assembly assembly)
        {
            ModContentPack pack = LoadedModManager.RunningModsListForReading.FirstOrDefault(mod => mod.assemblies != null && mod.assemblies.loadedAssemblies.Contains(assembly));
            return pack != null ? pack.Name : assembly.GetName().Name;
        }
    }
}
