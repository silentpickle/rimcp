using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using RimWorld.Planet;
using Verse;

// set_pawn_assignment's prisoner mode checks (PawnAssignmentCommandService.ValidateInteractionMode) on a pawn and
// modes built in the test, for the refusals the replay save cannot reach: a non-exclusive mode, a prisoner who cannot
// be recruited, and classic ideoligion mode. Each case's mode refuses at every check from one point on, so the
// message shows which check comes first. A mode that passes every check here would next read the game's mod config,
// which fails under Mono for the rest of the run; so passing modes, the hemogenic check and the Anomaly checks stay
// with the prisoner_interaction replay suite, and no case here sets the hemogenic flag.
internal static partial class Program
{
    private const BindingFlags PrisonerFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const string PrisonerService = "RiMCP.Command.PawnAssignmentCommandService";
    private const string PrisonerColonistTime = "RegressionColonistTime";
    private const float PrisonerColonistTicks = 1f;
    private const string PrisonerNonExclusive = "CommandException 409 Non-exclusive prisoner interactions are not supported by this command.";
    private const string PrisonerWild = "CommandException 409 RegressionMode is not available for wild people: they are tamed, not recruited. Use designate_animal with action tame, and a colonist with Handling on tames them in their cell.";
    private const string PrisonerUnrecruitable = "CommandException 409 Interaction mode is not available for non-recruitable prisoners.";
    private const string PrisonerClassic = "CommandException 409 Interaction mode is not available in classic ideoligion mode.";

    private static void RegisterPrisonerModeChecks()
    {
        Test("X8_mode_order", CheckPrisonerModeOrder);
        Test("X8_recruitable_prisoners", CheckRecruitablePrisoners);
    }

    // The checks in order: each case's mode also fails every check after its own, and the first one refuses. A
    // bloodfeeder mode on a prisoner off any map skips the bloodfeeder check, as the game does.
    private static void CheckPrisonerModeOrder()
    {
        PawnKindDef wild = new PawnKindDef { defName = "RegressionWildMan" };
        PawnKindDef plain = new PawnKindDef { defName = "RegressionPrisoner" };
        var cases = new List<KeyValuePair<string, Func<string>>>
        {
            PrisonerCase("nonExclusive", () => PrisonerRefusal(PrisonerMode(nonExclusive: true, wildAllowed: false, recruitOnly: true), PrisonerPawn(wild, false, 0f))),
            PrisonerCase("wild", () => PrisonerRefusal(PrisonerMode(wildAllowed: false, recruitOnly: true), PrisonerPawn(wild, false, 0f))),
            PrisonerCase("unrecruitable", () => PrisonerRefusal(PrisonerMode(recruitOnly: true, bloodfeeders: true), PrisonerPawn(plain, false, 0f))),
            PrisonerCase("bloodfeederOffMap", () => PrisonerRefusal(PrisonerMode(bloodfeeders: true), PrisonerPawn(plain, false, 0f))),
            PrisonerCase("classic", () => PrisonerRefusal(PrisonerMode(), PrisonerPawn(plain, false, 0f))),
        };
        string actual = WithPrisonerGame(wild, true, () => string.Join(" || ", cases.Select(entry => entry.Key + "=" + entry.Value()).ToArray()));
        string expected = "nonExclusive=" + PrisonerNonExclusive
            + " || wild=" + PrisonerWild
            + " || unrecruitable=" + PrisonerUnrecruitable
            + " || bloodfeederOffMap=" + PrisonerClassic
            + " || classic=" + PrisonerClassic;
        CheckGolden(actual, expected, "prisoner mode refusals in order");
    }

    // Who the recruit-only check lets through: a wild person allowed the mode, a prisoner who was a colonist, and
    // any prisoner when prisoners are not unwavering. Each then meets the classic mode refusal behind it; a prisoner
    // whose recruitable flag is off is refused.
    private static void CheckRecruitablePrisoners()
    {
        PawnKindDef wild = new PawnKindDef { defName = "RegressionWildMan" };
        PawnKindDef plain = new PawnKindDef { defName = "RegressionPrisoner" };
        PrisonerInteractionModeDef recruitOnly = PrisonerMode(recruitOnly: true);
        string unwavering = WithPrisonerGame(wild, true, () => string.Join(" || ", new[]
        {
            "wildAllowed=" + PrisonerRefusal(recruitOnly, PrisonerPawn(wild, false, 0f)),
            "everColonist=" + PrisonerRefusal(recruitOnly, PrisonerPawn(plain, false, PrisonerColonistTicks)),
            "neverColonist=" + PrisonerRefusal(recruitOnly, PrisonerPawn(plain, false, 0f)),
            "flagged=" + PrisonerRefusal(recruitOnly, PrisonerPawn(plain, true, 0f)),
        }));
        string wavering = WithPrisonerGame(wild, false, () => "wavering=" + PrisonerRefusal(recruitOnly, PrisonerPawn(plain, false, 0f)));
        string expected = "wildAllowed=" + PrisonerClassic
            + " || everColonist=" + PrisonerClassic
            + " || neverColonist=" + PrisonerUnrecruitable
            + " || flagged=" + PrisonerClassic
            + " | wavering=" + PrisonerClassic;
        CheckGolden(unwavering + " | " + wavering, expected, "recruit-only refusals");
    }

    private static KeyValuePair<string, Func<string>> PrisonerCase(string name, Func<string> run) => new KeyValuePair<string, Func<string>>(name, run);

    // A mode allowed in classic ideoligion mode never reaches the mod config read only if an earlier check refuses,
    // so every mode here refuses in classic mode.
    private static PrisonerInteractionModeDef PrisonerMode(bool nonExclusive = false, bool wildAllowed = true, bool recruitOnly = false, bool bloodfeeders = false)
    {
        return new PrisonerInteractionModeDef
        {
            defName = "RegressionMode",
            isNonExclusiveInteraction = nonExclusive,
            allowOnWildMan = wildAllowed,
            hideIfNotRecruitable = recruitOnly,
            hideIfNoBloodfeeders = bloodfeeders,
            allowInClassicIdeoMode = false,
        };
    }

    // An unspawned prisoner of the given kind with its recruitable flag and time as a colonist.
    private static Pawn PrisonerPawn(PawnKindDef kind, bool recruitable, float colonistTicks)
    {
        var pawn = (Pawn)FormatterServices.GetUninitializedObject(typeof(Pawn));
        typeof(Thing).GetField("mapIndexOrState", PrisonerFields).SetValue(pawn, (sbyte)-1);
        pawn.kindDef = kind;
        var guest = (Pawn_GuestTracker)FormatterServices.GetUninitializedObject(typeof(Pawn_GuestTracker));
        typeof(Pawn_GuestTracker).GetField("pawn", PrisonerFields).SetValue(guest, pawn);
        typeof(Pawn_GuestTracker).GetField("recruitable", PrisonerFields).SetValue(guest, recruitable);
        pawn.guest = guest;
        RecordDef colonistTime = PrisonerColonistRecord();
        pawn.records = new Pawn_RecordsTracker(pawn);
        var records = (DefMap<RecordDef, float>)typeof(Pawn_RecordsTracker).GetField("records", PrisonerFields).GetValue(pawn.records);
        records[colonistTime] = colonistTicks;
        return pawn;
    }

    private static RecordDef PrisonerColonistRecord()
    {
        RecordDef existing = DefDatabase<RecordDef>.GetNamedSilentFail(PrisonerColonistTime);
        if (existing != null) return existing;
        var made = new RecordDef { defName = PrisonerColonistTime, type = RecordType.Time };
        DefDatabase<RecordDef>.Add(made);
        return made;
    }

    // A game in classic ideoligion mode with unwavering prisoners or not, where the given kind is the wild man kind
    // and the record made here is time as a colonist. The game's own defs are put back afterwards.
    private static string WithPrisonerGame(PawnKindDef wildKind, bool unwavering, Func<string> run)
    {
        var game = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
        var storyteller = (Storyteller)FormatterServices.GetUninitializedObject(typeof(Storyteller));
        var difficulty = (Difficulty)FormatterServices.GetUninitializedObject(typeof(Difficulty));
        difficulty.unwaveringPrisoners = unwavering;
        storyteller.difficulty = difficulty;
        game.storyteller = storyteller;
        var world = (World)FormatterServices.GetUninitializedObject(typeof(World));
        world.ideoManager = (IdeoManager)FormatterServices.GetUninitializedObject(typeof(IdeoManager));
        world.ideoManager.classicMode = true;
        typeof(Game).GetField("worldInt", PrisonerFields).SetValue(game, world);
        FieldInfo wildField = typeof(PawnKindDefOf).GetField("WildMan", Static);
        FieldInfo recordField = typeof(RecordDefOf).GetField("TimeAsColonistOrColonyAnimal", Static);
        object oldWild = wildField.GetValue(null);
        object oldRecord = recordField.GetValue(null);
        wildField.SetValue(null, wildKind);
        recordField.SetValue(null, PrisonerColonistRecord());
        Current.Game = game;
        try
        {
            return run();
        }
        finally
        {
            Current.Game = null;
            wildField.SetValue(null, oldWild);
            recordField.SetValue(null, oldRecord);
        }
    }

    // The status and message ValidateInteractionMode refuses with, or accepted.
    private static string PrisonerRefusal(PrisonerInteractionModeDef mode, Pawn pawn)
    {
        try
        {
            Invoke(PrisonerService, "ValidateInteractionMode", pawn, mode);
            return "accepted";
        }
        catch (Exception e) when (e.GetType().GetField("StatusCode") != null)
        {
            return e.GetType().Name + " " + e.GetType().GetField("StatusCode").GetValue(e) + " " + e.Message;
        }
    }
}
