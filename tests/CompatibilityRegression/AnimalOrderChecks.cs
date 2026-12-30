using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;
using Verse.AI;

// Which animals designate_animal takes for each order, asked of the game's own tools, and what it says of the rest.
internal static partial class Program
{
    private const string AnimalService = "RiMCP.Command.AnimalCommandService";
    private const int AnimalPinId = 9300;
    private const string NotYours = "It is not your animal.";

    private static void RegisterAnimalOrderChecks()
    {
        Test("AD1_animals_taken", () => WithMarks(CheckAnimalsTaken));
        Test("AD2_animal_marked", () => WithMarks(CheckAnimalMarked));
        Test("AD3_faction_asked", () => WithMarks(CheckFactionAsked));
        Test("AD4_other_map", () => WithMarks(CheckOtherMap));
    }

    // Each kind of animal, and what tells it apart from a wild deer.
    private static readonly Dictionary<string, Action<SightGame, Pawn>> AnimalKindsPinned = new Dictionary<string, Action<SightGame, Pawn>>
    {
        { "wild", (sight, pawn) => { } },
        { "too wild", (sight, pawn) => WildnessWorker.Wild.Add(pawn) },
        { "scaria", (sight, pawn) => AddHediffs(pawn, OfDef(Wound(false, 1f), HediffDefOf.Scaria)) },
        { "of insects", (sight, pawn) => SetSightField(pawn, "factionInt", sight.Meet(new FactionDef { humanlikeFaction = false }, false)) },
        { "of a tribe", (sight, pawn) => SetSightField(pawn, "factionInt", sight.Meet(new FactionDef { humanlikeFaction = true }, false)) },
        { "ours", (sight, pawn) => Own(sight, pawn, true) },
        { "ours, stays", (sight, pawn) => Own(sight, pawn, false) },
        { "ours, raging", (sight, pawn) => { Own(sight, pawn, true); Enrage(pawn); } },
        { "wild person", (sight, pawn) => { pawn.def.race.intelligence = Intelligence.Humanlike; pawn.kindDef = PawnKindDefOf.WildMan; } }
    };

    private static void CheckAnimalsTaken()
    {
        WithAnimalGame((sight, map) =>
        {
            string[] rows = AnimalKindsPinned.SelectMany((kind, index) =>
            {
                Pawn pawn = OrderPawn(map, 0);
                pawn.thingIDNumber = AnimalPinId + index;
                pawn.mindState.mentalStateHandler = Blank<MentalStateHandler>();
                kind.Value(sight, pawn);
                return AnimalTools().Select(tool => kind.Key + ", " + tool.Key + ": " + (tool.Value.CanDesignateThing(pawn).Accepted ? "yes" : "no") + " | " + (Invoke(AnimalService, "Refusal", AnimalOrderNamed(tool.Key), tool.Value, pawn) ?? "taken"));
            }).ToArray();
            CheckGolden(string.Join("\n", rows), string.Join("\n", AnimalsGolden), "which animals each order takes");
        });
    }

    // Whether the game takes the order, and what the command says.
    private static readonly string[] AnimalsGolden =
    {
        "wild, hunt: yes | taken",
        "wild, tame: yes | taken",
        "wild, slaughter: no | Pawn is not a colony animal.",
        "wild, release: no | Pawn is not a colony animal.",
        "too wild, hunt: yes | taken",
        "too wild, tame: no | Animal cannot be tamed.",
        "too wild, slaughter: no | Pawn is not a colony animal.",
        "too wild, release: no | Pawn is not a colony animal.",
        "scaria, hunt: yes | taken",
        "scaria, tame: no | Animals with scaria cannot be tamed.",
        "scaria, slaughter: no | Pawn is not a colony animal.",
        "scaria, release: no | Pawn is not a colony animal.",
        "of insects, hunt: yes | taken",
        "of insects, tame: yes | taken",
        "of insects, slaughter: no | Pawn is not a colony animal.",
        "of insects, release: no | Pawn is not a colony animal.",
        "of a tribe, hunt: no | Animal belongs to another faction; hunting it would harm relations.",
        "of a tribe, tame: no | Animal cannot be tamed.",
        "of a tribe, slaughter: no | Pawn is not a colony animal.",
        "of a tribe, release: no | Pawn is not a colony animal.",
        "ours, hunt: no | Colony animals cannot be designated for hunting; use slaughter instead.",
        "ours, tame: no | Colony animals are already tamed.",
        "ours, slaughter: yes | taken",
        "ours, release: yes | taken",
        "ours, stays, hunt: no | Colony animals cannot be designated for hunting; use slaughter instead.",
        "ours, stays, tame: no | Colony animals are already tamed.",
        "ours, stays, slaughter: yes | taken",
        "ours, stays, release: no | The game does not let this kind of animal be released to the wild.",
        "ours, raging, hunt: no | Colony animals cannot be designated for hunting; use slaughter instead.",
        "ours, raging, tame: no | Colony animals are already tamed.",
        "ours, raging, slaughter: no | Animal is in an aggressive mental state.",
        "ours, raging, release: yes | taken",
        "wild person, hunt: yes | taken",
        "wild person, tame: yes | taken",
        "wild person, slaughter: no | Pawn is not a colony animal.",
        "wild person, release: no | Pawn is not a colony animal.",
    };

    private static object AnimalOrderNamed(string action)
    {
        return ((IEnumerable)mod.GetType(AnimalService, true).GetField("Orders", Static).GetValue(null)).Cast<object>().Single(order => Field<string>(order, "Action") == action);
    }

    // The whole command with this tool for the order's own, since the game's throw dust as they mark.
    private static string AnimalReply(string action, Designator tool, Pawn pawn, string more = "")
    {
        object order = AnimalOrderNamed(action);
        FieldInfo made = order.GetType().GetField("Tool");
        object before = made.GetValue(order);
        made.SetValue(order, (Func<Designator>)(() => tool));
        try
        {
            object reply = Invoke(AnimalService, "SetDesignation", Request("/v1/animals/x/designation", "PUT", "{\"action\":\"" + action + "\"" + more + "}"), Route("pawnId", pawn.ThingID));
            Dictionary<string, object> data = Data(Envelope(reply));
            return Field<bool?>(reply, "Changed") + " was " + string.Join(",", ((IEnumerable)data["previousDesignations"]).Cast<object>()) + ", is " + ((Dictionary<string, object>)data["designation"])["defName"];
        }
        catch (Exception e) when (e.GetType().Name == "CommandException")
        {
            return Field<int>(e, "StatusCode") + " " + e.Message;
        }
        finally
        {
            made.SetValue(order, before);
        }
    }

    private static void CheckAnimalMarked()
    {
        WithAnimalGame((sight, map) =>
        {
            ThingTool tool = NewThingTool(map, DesignationDefOf.Hunt, sight.Deer);
            CheckGolden(AnimalReply("hunt", tool, sight.Deer), "True was , is Hunt", "a mark");
            CheckGolden(AnimalReply("hunt", tool, sight.Deer), "False was Hunt, is Hunt", "the same again");
            Check(tool.Calls.Count == 1, "the game's tool marked it once: " + string.Join(",", tool.Calls));
            ThingTool deaf = NewThingTool(map, DesignationDefOf.Tame);
            CheckGolden(AnimalReply("tame", deaf, sight.Deer), "409 Animal cannot be tamed.", "a refusal the game doesn't explain");
            deaf.Refuses = thing => "<color=red>Too proud.</color>";
            CheckGolden(AnimalReply("tame", deaf, sight.Deer), "409 Too proud.", "the game's own words come first");
            ThingTool odd = NewThingTool(map, DesignationDefOf.Slaughter);
            Own(sight, sight.Deer, true);
            CheckGolden(AnimalReply("slaughter", odd, sight.Deer), "409 The game does not allow this order here, and does not say why.", "a refusal nobody can explain");
        });
    }

    // The game's tool would mark a lodger's animal without a word; the command asks first, and only for an order it can give.
    private static void CheckFactionAsked()
    {
        WithAnimalGame((sight, map) =>
        {
            Own(sight, sight.Deer, true);
            sight.Lodge(sight.Deer);
            LanguageDatabase.activeLanguage.keyedReplacements.Add("AnimalSlaughterConfirm", new LoadedLanguage.KeyedReplacement { key = "AnimalSlaughterConfirm", value = NotYours });
            ((Dictionary<string, string>)typeof(ColoredText).GetField("cache", Static).GetValue(null))[NotYours] = NotYours;
            ThingTool none = NewThingTool(map, DesignationDefOf.Slaughter);
            CheckGolden(AnimalReply("slaughter", none, sight.Deer, ",\"accept\":true"), "409 The game does not allow this order here, and does not say why.", "accepting doesn't overrule the game");
            ThingTool tool = NewThingTool(map, DesignationDefOf.Slaughter, sight.Deer);
            string asked = AnimalReply("slaughter", tool, sight.Deer);
            Check(asked.StartsWith("409 ", StringComparison.Ordinal) && asked.Contains(NotYours) && asked.Contains("accept") && tool.Calls.Count == 0, "it asks and marks nothing: " + asked);
            CheckGolden(AnimalReply("slaughter", tool, sight.Deer, ",\"accept\":true"), "True was , is Slaughter", "accepted");
        });
    }

    // The game's tools act on the map shown. The animal's own map stands in for it during the call, refused or not.
    private static void CheckOtherMap()
    {
        WithAnimalGame((sight, map) =>
        {
            Map shown = Blank<Map>();
            SetSightField(sight.Game, "maps", new List<Map> { map, shown });
            map.uniqueID = 1;
            shown.uniqueID = 2;
            sight.Game.currentMapIndex = 1;
            ThingTool tool = NewThingTool(map, DesignationDefOf.Hunt, sight.Deer);
            tool.Takes = thing => Find.CurrentMap == map;
            CheckGolden(AnimalReply("hunt", tool, sight.Deer, ",\"mapId\":\"1\""), "True was , is Hunt", "an animal on another map");
            Check(Find.CurrentMap == shown, "the player's map is shown again");
            tool.Takes = thing => false;
            tool.Leaves = DesignationDefOf.Tame;
            CheckGolden(AnimalReply("tame", tool, sight.Deer, ",\"mapId\":\"1\""), "409 Animal cannot be tamed.", "a refusal there");
            Check(Find.CurrentMap == shown, "and after a refusal");
        });
    }

    private static Dictionary<string, Designator> AnimalTools()
    {
        return new Dictionary<string, Designator>
        {
            { "hunt", Bare<Designator_Hunt>() }, { "tame", Bare<Designator_Tame>() }, { "slaughter", Bare<Designator_Slaughter>() }, { "release", Bare<Designator_ReleaseAnimalToWild>() }
        };
    }

    private static void Own(SightGame sight, Pawn pawn, bool goesWild)
    {
        SetSightField(pawn, "factionInt", sight.Player);
        pawn.def.race.canReleaseToWild = goesWild;
    }

    private static void Enrage(Pawn pawn)
    {
        var state = Blank<MentalState_Manhunter>();
        state.def = new MentalStateDef { category = MentalStateCategory.Aggro };
        SetSightField(pawn.mindState.mentalStateHandler, "curStateInt", state);
    }

    private static Hediff OfDef(Hediff hediff, HediffDef def)
    {
        hediff.def = def;
        return hediff;
    }

    // An order game whose animals can be tamed or not, with the defs the game's tools ask about.
    private static void WithAnimalGame(Action<SightGame, Map> action)
    {
        StatDef wildness = StatDefOf.Wildness;
        HediffDef scaria = HediffDefOf.Scaria;
        PawnKindDef wildMan = PawnKindDefOf.WildMan;
        StatDefOf.Wildness = new StatDef { defName = "Wildness" };
        var worker = new WildnessWorker();
        worker.InitSetStat(StatDefOf.Wildness);
        SetSightField(StatDefOf.Wildness, "workerInt", worker);
        HediffDefOf.Scaria = new HediffDef { defName = "Scaria" };
        PawnKindDefOf.WildMan = new PawnKindDef { defName = "RegressionWildMan" };
        try
        {
            WithOrderGame((sight, map) =>
            {
                sight.Deer.Name = new NameSingle("Deer");
                sight.Deer.mindState.mentalStateHandler = Blank<MentalStateHandler>();
                action(sight, map);
            });
        }
        finally
        {
            StatDefOf.Wildness = wildness;
            HediffDefOf.Scaria = scaria;
            PawnKindDefOf.WildMan = wildMan;
            WildnessWorker.Wild.Clear();
        }
    }
}

// Wildness by name of the animal rather than from the game's defs.
internal sealed class WildnessWorker : StatWorker
{
    internal static readonly HashSet<Thing> Wild = new HashSet<Thing>();

    public override float GetValueUnfinalized(StatRequest req, bool applyPostProcess = true)
    {
        return Wild.Contains(req.Thing) ? 1f : 0f;
    }

    public override void FinalizeValue(StatRequest req, ref float val, bool applyPostProcess)
    {
    }
}
