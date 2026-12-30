using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using Verse;

// Which of the game's buttons and options an agent may press, judged by the code they run.
internal static partial class Program
{
    private static void RegisterGameActionChecks()
    {
        Test("every right-click menu provider and button type in the game is classified", CheckGameActionTables);
        // U codes need Unity's native runtime: under standalone Mono they fail, and check-rimcp.sh accepts exactly those.
        // Options and buttons are the game's only when their code is, and the audited ones are refused.
        Test("U1_action_origins", CheckActionOrigins);
        // The audit tables name launching, comms calls, ceremonies, and permits.
        Test("U2_audited_origins", CheckAuditedOrigins);
        // Game buttons and options are refused by the code they compose: ritual ability parts, a sealable, a bed's
        // owner code, and a comms call.
        Test("U3_composed_audit", CheckComposedAudit);
    }

    private static void CheckGameActionTables()
    {
        Type actions = mod.GetType("RiMCP.Command.GameActions", true);
        Type[] types;
        try
        {
            types = typeof(Pawn).Assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            // Types that need Unity modules this harness does not load are left out.
            types = e.Types.Where(type => type != null).ToArray();
        }
        List<string> providers = types.Where(type => typeof(FloatMenuOptionProvider).IsAssignableFrom(type) && !type.IsAbstract).Select(type => type.Name).ToList();
        List<string> classified = ((IEnumerable<string>)actions.GetField("Providers", Static).GetValue(null)).ToList();
        Check(providers.Count > 40 && providers.All(classified.Contains), "unclassified providers: " + string.Join(", ", providers.Where(name => !classified.Contains(name)).ToArray()));
        Check(classified.All(providers.Contains), "the audit names providers the game lacks: " + string.Join(", ", classified.Where(name => !providers.Contains(name)).ToArray()));
        List<string> buttons = types.Where(type => typeof(Command).IsAssignableFrom(type) && !type.IsAbstract && !typeof(Designator).IsAssignableFrom(type) && type.IsPublic).Select(type => type.Name).ToList();
        List<string> kinds = ((IDictionary)actions.GetField("ButtonTypes", Static).GetValue(null)).Keys.Cast<string>().ToList();
        Check(buttons.All(kinds.Contains), "unclassified button types: " + string.Join(", ", buttons.Where(name => !kinds.Contains(name)).ToArray()));
    }

    private static void CheckActionOrigins()
    {
        Type actions = mod.GetType("RiMCP.Command.GameActions", true);
        MethodInfo forOption = actions.GetMethod("ForOption", Static);
        MethodInfo forButton = actions.GetMethod("ForButton", Static, null, new[] { typeof(Command) }, null);
        Func<object, string> modOf = origin => Field<string>(origin, "Mod");
        Func<object, string> unsupported = origin => Field<string>(origin, "Unsupported");
        Action fromHere = () => { };
        Action fromGame = Log.Clear;
        FloatMenuOptionProvider strip = (FloatMenuOptionProvider)Activator.CreateInstance(typeof(FloatMenuOptionProvider_Strip));
        FloatMenuOptionProvider trade = (FloatMenuOptionProvider)Activator.CreateInstance(typeof(FloatMenuOptionProvider_Trade));
        // Made without the constructor, which needs the game's own runtime.
        Func<Action, FloatMenuOption> option = action =>
        {
            FloatMenuOption made = (FloatMenuOption)FormatterServices.GetUninitializedObject(typeof(FloatMenuOption));
            made.action = action;
            return made;
        };
        object mine = forOption.Invoke(null, new object[] { strip, option(fromHere), null });
        Check(modOf(mine) != null && unsupported(mine) == null, "an option running a mod's code is mod content, even from a game provider");
        object game = forOption.Invoke(null, new object[] { trade, option(fromGame), null });
        Check(modOf(game) == null && unsupported(game) == null, "trading is the game's own and can be chosen: " + unsupported(game));
        object button = forButton.Invoke(null, new object[] { new Command_Action { action = fromHere } });
        Check(modOf(button) != null, "a button running a mod's code is mod content");
        object designator = forButton.Invoke(null, new object[] { FormatterServices.GetUninitializedObject(typeof(Designator_Cancel)) });
        Check(modOf(designator) == null && unsupported(designator) != null, "designator buttons are refused, for designate");
        object pressed = forButton.Invoke(null, new object[] { new CustomPress { action = fromGame } });
        Check(modOf(pressed) != null, "a button whose own press handling is a mod's is mod content");
    }

    private sealed class CustomPress : Command_Action
    {
        public override void ProcessInput(UnityEngine.Event ev)
        {
        }
    }

    private static void CheckAuditedOrigins()
    {
        Type actions = mod.GetType("RiMCP.Command.GameActions", true);
        Func<string, string> button = type => (string)actions.GetMethod("ButtonOriginReason", Static).Invoke(null, new object[] { type });
        Func<string, string> option = type => (string)actions.GetMethod("OptionOriginReason", Static).Invoke(null, new object[] { type });
        Check(button("CompLaunchable") != null, "launching pods or shuttles goes on to the world map");
        Check(button("RoyalTitlePermitWorker_CallShuttle") == null, "royal permits go on to a target, which a call can give");
        Check(option("PassingShip") == null && option("Faction") == null, "a ship's trade window and a faction's call are both answered");
        Check(option("LordToil_BestowingCeremony_Wait") == null && option("CompPsylinkable") == null, "bestowing and anima linking open the ritual window, which answer_dialog answers");
        Check(button("Command_Action") == null && option("Building_Door") == null, "ordinary code is not refused");

        object verbButton = forButton(new Command_VerbTarget { verb = new ModVerb() });
        Check(Field<string>(verbButton, "Mod") != null, "a mod's verb in a stock button is mod content");
    }

    private static void CheckComposedAudit()
    {
        const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
        MethodInfo withAbility = mod.GetType("RiMCP.Command.GameActions", true).GetMethod("ForButton", Static, null, new[] { typeof(Command), typeof(Ability) }, null);
        foreach (Type part in new[] { typeof(CompAbilityEffect_StartRitual), typeof(CompAbilityEffect_StartAnimaLinking) })
        {
            Ability ability = (Ability)FormatterServices.GetUninitializedObject(typeof(Ability));
            ability.comps = new List<AbilityComp> { (AbilityComp)FormatterServices.GetUninitializedObject(part) };
            VerbTracker verbs = (VerbTracker)FormatterServices.GetUninitializedObject(typeof(VerbTracker));
            typeof(VerbTracker).GetField("verbs", Fields).SetValue(verbs, new List<Verb>());
            typeof(Ability).GetField("verbTracker", Fields).SetValue(ability, verbs);
            object ritual = withAbility.Invoke(null, new object[] { new Command_Action(), ability });
            Check(Field<string>(ritual, "Mod") == null && Field<string>(ritual, "Unsupported") == null, "a button whose ability has a part (" + part.Name + ") that opens the ritual window can be pressed");
        }

        CompSealable sealable = (CompSealable)FormatterServices.GetUninitializedObject(typeof(CompSealable));
        object seal = forButton(new Command_Action { action = (Action)Delegate.CreateDelegate(typeof(Action), sealable, "Seal") });
        Check(Field<string>(seal, "Mod") == null && Field<string>(seal, "Unsupported") == null && Field<bool>(seal, "AsksTarget"), "an action button running a sealable's code can be pressed, and says it asks for a target");
        CompAssignableToPawn_Bed bed = (CompAssignableToPawn_Bed)FormatterServices.GetUninitializedObject(typeof(CompAssignableToPawn_Bed));
        object assign = forButton(new Command_Action { action = (Action)Delegate.CreateDelegate(typeof(Action), bed, "PostExposeData") });
        Check(Field<string>(assign, "Mod") == null && Field<string>(assign, "Unsupported") != null, "an action button running a bed's owner code is refused by its base type's entry");

        object comms = CommsOption(typeof(Faction), "RemoveAllRelations");
        Check(Field<string>(comms, "Mod") == null && Field<string>(comms, "Unsupported") == null, "a thing's option running a faction's code, a comms call, is allowed: answer_dialog drives the talk");
        object ship = CommsOption(typeof(TradeShip), "Depart");
        Check(Field<string>(ship, "Mod") == null && Field<string>(ship, "Unsupported") == null, "one running a ship's code, which opens the trade window, is allowed");

        Check(Field<string>(forButton(new Command_Action { action = Log.Clear }), "Unsupported") == null, "an ordinary game button is not refused");
    }

    // How the audit judges a comms console's option that runs code of the one called.
    private static object CommsOption(Type called, string method)
    {
        FloatMenuOption call = (FloatMenuOption)FormatterServices.GetUninitializedObject(typeof(FloatMenuOption));
        call.action = (Action)Delegate.CreateDelegate(typeof(Action), FormatterServices.GetUninitializedObject(called), method);
        return Invoke("RiMCP.Command.GameActions", "ForOption", new FloatMenuOptionProvider_FromThing(), call, null);
    }

    private static object forButton(Command command)
    {
        try { return mod.GetType("RiMCP.Command.GameActions", true).GetMethod("ForButton", Static, null, new[] { typeof(Command) }, null).Invoke(null, new object[] { command }); }
        catch (TargetInvocationException e) { throw e.InnerException ?? e; }
    }

    private sealed class ModVerb : Verb_Shoot
    {
    }
}
