using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Read;
using RiMCP.Util;
using UnityEngine;
using Verse;

namespace RiMCP.Command
{
    // Answers the targeting a press started, step by step as clicks would, on the map or on the world.
    // Why: docs/DESIGN.md#options-that-ask-for-a-target
    internal static class AimedPress
    {
        // The game asks twice at most. This ends a mod's button that never stops asking.
        private const int MaxSteps = 4;

        internal sealed class Step
        {
            public object Target;
            // Why nothing came of it: found before the target was given, or the game's answer to it.
            public string Refusal;
            public List<AimedOptions.Said> Said = new List<AimedOptions.Said>();
        }

        // Null when nothing asked for a target.
        public static Dictionary<string, object> Resolve(AimList aims)
        {
            if (!Targets.Active())
            {
                return null;
            }
            List<Step> steps = new List<Step>();
            try
            {
                while (Targets.Active() && steps.Count < MaxSteps && steps.All(step => step.Refusal == null))
                {
                    steps.Add(WorldAims.Asking ? WorldAims.Give(Targets.OnWorld(), aims.World.Target(), aims.Irreversible) : OnMap(aims));
                }
            }
            finally
            {
                if (Targets.Active())
                {
                    Targets.Cancel();
                }
            }
            return Outcome(steps);
        }

        // The game shows the map it asks on, which for a landing is not the map of the call.
        private static Step OnMap(AimList aims)
        {
            Map map = Find.CurrentMap;
            LocalTargetInfo aim = aims.Next(map);
            Step step = MapAims.Give(Find.Targeter, aim, map);
            step.Refusal = Explained(step.Refusal, aim.IsValid, aims.HowTo);
            return step;
        }

        // A refusal for want of a target says how to give one. No refusal stays none.
        internal static string Explained(string refusal, bool aimed, Func<string> howTo)
        {
            return refusal == null || aimed ? refusal : refusal + howTo();
        }

        internal static Dictionary<string, object> Outcome(List<Step> steps)
        {
            Step last = steps[steps.Count - 1];
            Dictionary<string, object> outcome = last.Refusal != null && !last.Said.Any(each => each.Refuses)
                ? Dto.Obj(Dto.Field("targeting", "cancelled"), Dto.Field("reason", last.Refusal))
                : AimedOptions.Outcome(steps.SelectMany(step => step.Said), steps[0].Target);
            object[] then = steps.Skip(1).Where(step => step.Refusal == null).Select(step => step.Target).ToArray();
            if (last.Refusal == null && then.Length > 0)
            {
                outcome["then"] = then;
            }
            return outcome;
        }
    }

    // One target on the map.
    internal static class MapAims
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly FieldInfo Action = typeof(Targeter).GetField("action", Private);
        private static readonly FieldInfo Parameters = typeof(Targeter).GetField("targetParams", Private);
        private static readonly FieldInfo Validator = typeof(Targeter).GetField("targetValidator", Private);
        // The game's own note that a click ends targeting; starting to target again clears it.
        private static readonly FieldInfo Ends = typeof(Targeter).GetField("needsStopTargetingCall", Private);
        private const string Refused = "The game refuses that target.";

        public static AimedPress.Step Give(Targeter targeter, LocalTargetInfo aim, Map map)
        {
            string refusal = Refusal(targeter, aim, map);
            if (refusal != null)
            {
                Targets.Stop(targeter, false);
                return new AimedPress.Step { Refusal = refusal };
            }
            Ends.SetValue(targeter, true);
            List<AimedOptions.Said> said = AimedOptions.Hear(() => Click(targeter, aim));
            bool refused = said.Any(each => each.Refuses);
            if (refused || (bool)Ends.GetValue(targeter))
            {
                Targets.Stop(targeter, !refused);
            }
            return new AimedPress.Step { Target = Targets.Describe(aim), Said = said, Refusal = refused ? AimedOptions.Refusals(said) : null };
        }

        private static string Refusal(Targeter targeter, LocalTargetInfo aim, Map map)
        {
            if (Ends == null || Action == null || (targeter.targetingSource == null && Action.GetValue(targeter) == null))
            {
                return "It started targeting that RimMCP cannot read.";
            }
            if (targeter.targetingSource != null)
            {
                return Targets.Check(targeter.targetingSource, aim, map);
            }
            Func<LocalTargetInfo, bool> validator = Validator.GetValue(targeter) as Func<LocalTargetInfo, bool>;
            return Targets.Check(Parameters.GetValue(targeter) as TargetingParameters, aim, map) ?? (validator == null ? null : Reason(validator, aim));
        }

        private static void Click(Targeter targeter, LocalTargetInfo aim)
        {
            if (targeter.targetingSource == null)
            {
                ((Action<LocalTargetInfo>)Action.GetValue(targeter))(aim);
                return;
            }
            Targets.Give(targeter.targetingSource, aim);
            AskWhereTo(targeter);
        }

        // An ability that also takes a destination. The order just given may have ended targeting.
        private static void AskWhereTo(Targeter targeter)
        {
            ITargetingSource source = targeter.targetingSource;
            if (source != null && source.DestinationSelector != null)
            {
                targeter.BeginTargeting(source.DestinationSelector, source);
            }
        }

        // Why the game's validator says no, or null when it accepts. It says so in a message, or beside
        // the mouse from a method of the same type that returns the reason.
        internal static string Reason(Func<LocalTargetInfo, bool> validator, LocalTargetInfo aim)
        {
            bool accepted = false;
            List<AimedOptions.Said> said = AimedOptions.Hear(() => accepted = validator(aim));
            return accepted ? null : AimedOptions.Refusals(said) ?? Reported(validator, aim) ?? Refused;
        }

        private static string Reported(Delegate validator, LocalTargetInfo aim)
        {
            Type type = GameActions.OriginType(validator);
            object owner = Owner(validator.Target, type);
            List<MethodInfo> reports = type.GetMethods(Private | BindingFlags.Public | BindingFlags.DeclaredOnly).Where(TakesTarget).ToList();
            if (owner == null || reports.Count != 1)
            {
                return null;
            }
            AcceptanceReport report = (AcceptanceReport)reports[0].Invoke(owner, new object[] { aim });
            return report.Accepted || string.IsNullOrEmpty(report.Reason) ? null : GameText.Clean(report.Reason.CapitalizeFirst());
        }

        private static bool TakesTarget(MethodInfo method)
        {
            ParameterInfo[] parameters = method.GetParameters();
            return method.ReturnType == typeof(AcceptanceReport) && parameters.Length == 1 && parameters[0].ParameterType == typeof(LocalTargetInfo);
        }

        // What a lambda runs on: the object itself, or the one its closure keeps.
        private static object Owner(object target, Type type)
        {
            if (target == null || type.IsInstanceOfType(target))
            {
                return target;
            }
            FieldInfo kept = target.GetType().GetFields(Private | BindingFlags.Public).FirstOrDefault(field => type.IsAssignableFrom(field.FieldType));
            return kept == null ? null : kept.GetValue(target);
        }
    }

    // One target on the world map.
    internal static class WorldAims
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly FieldInfo Action = typeof(WorldTargeter).GetField("action", Private);
        private static readonly FieldInfo TakesTiles = typeof(WorldTargeter).GetField("canTargetTiles", Private);
        private static readonly FieldInfo CanSelect = typeof(WorldTargeter).GetField("canSelectTarget", Private);
        private static readonly FieldInfo Label = typeof(WorldTargeter).GetField("extraLabelGetter", Private);
        private const string Asks = "It asks for a place on the world map; give one.";
        private const string Refused = "The game refuses that place.";

        public static bool Asking
        {
            get
            {
                WorldTargeter targeter = Targets.OnWorld();
                return targeter != null && targeter.IsTargeting;
            }
        }

        // agreed is whether the caller accepts what can't be undone.
        public static AimedPress.Step Give(WorldTargeter targeter, GlobalTargetInfo aim, bool agreed)
        {
            List<Window> before = FollowUps.Snapshot();
            List<AimedOptions.Said> said = new List<AimedOptions.Said>();
            string refusal = Refusal(targeter, aim) ?? Lost(targeter, aim, agreed);
            if (refusal == null)
            {
                refusal = Click(targeter, aim, before, said);
            }
            if (targeter.IsTargeting)
            {
                targeter.StopTargeting();
            }
            return new AimedPress.Step { Target = Describe(aim), Said = said, Refusal = refusal };
        }

        private static string Refusal(WorldTargeter targeter, GlobalTargetInfo aim)
        {
            if (!aim.IsValid)
            {
                return Asks + AimList.HowToOnWorld();
            }
            if (!aim.HasWorldObject && !(bool)TakesTiles.GetValue(targeter))
            {
                return "It takes something on the world map, not an empty tile.";
            }
            Func<GlobalTargetInfo, bool> select = CanSelect.GetValue(targeter) as Func<GlobalTargetInfo, bool>;
            bool accepted = true;
            List<AimedOptions.Said> said = AimedOptions.Hear(() => accepted = select == null || select(aim));
            return accepted ? null : AimedOptions.Refusals(said) ?? Shown(targeter, aim) ?? Refused;
        }

        // A click there. The game answers no in a message, and also when it opens a menu of what to do.
        private static string Click(WorldTargeter targeter, GlobalTargetInfo aim, List<Window> before, List<AimedOptions.Said> said)
        {
            bool taken = false;
            said.AddRange(AimedOptions.Hear(() => taken = ((Func<GlobalTargetInfo, bool>)Action.GetValue(targeter))(aim)));
            return taken || FollowUps.OpenedSince(before).Count > 0 ? null : AimedOptions.Refusals(said) ?? Shown(targeter, aim) ?? Refused;
        }

        // The game launches at once when a place offers only one thing to do, even if that is losing the load.
        private static string Lost(WorldTargeter targeter, GlobalTargetInfo aim, bool agreed)
        {
            string shown = agreed ? null : Shown(targeter, aim);
            if (shown == null)
            {
                return null;
            }
            string lost = GameText.Clean("TransportPodsContentsWillBeLost".Translate().Resolve());
            return shown.Contains(lost) ? lost + "." + Irreversible.HowTo : null;
        }

        // What the game shows beside the mouse there. It may color the text for the player.
        private static string Shown(WorldTargeter targeter, GlobalTargetInfo aim)
        {
            Func<GlobalTargetInfo, TaggedString> label = Label.GetValue(targeter) as Func<GlobalTargetInfo, TaggedString>;
            if (label == null)
            {
                return null;
            }
            Color color = GUI.color;
            string text = GameText.Clean(label(aim).Resolve());
            GUI.color = color;
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }

        private static Dictionary<string, object> Describe(GlobalTargetInfo aim)
        {
            return !aim.IsValid ? null : Dto.Obj(
                Dto.Field("worldObjectId", aim.HasWorldObject ? aim.WorldObject.ID : (int?)null),
                Dto.Field("label", aim.HasWorldObject ? GameText.Clean(aim.WorldObject.LabelCap) : null),
                Dto.Field("tile", ReadUtil.TileId(aim.Tile)));
        }
    }
}
