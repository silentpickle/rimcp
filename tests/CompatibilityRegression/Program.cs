using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Web.Script.Serialization;
using RimWorld;
using Verse;

internal static partial class Program
{
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    private static Assembly mod;
    private static int passed;
    private static int failed;

    private static int Main(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine("Usage: CompatibilityRegression.exe <RimWorld 1.6 managed directory> <RiMCP.dll>");
            return 2;
        }
        string managed = Path.GetFullPath(args[0]);
        AppDomain.CurrentDomain.AssemblyResolve += (sender, e) =>
        {
            string path = Path.Combine(managed, new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        try
        {
            return Run(Path.GetFullPath(args[1]));
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return 2;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Run(string modPath)
    {
        mod = Assembly.LoadFrom(modPath);
        Console.WriteLine("Testing " + mod.GetName().Version + " with RimWorld " + typeof(Game).Assembly.GetName().Version);
        // All state belongs to this test process. No game startup, networking,
        // player config, or native Unity initialization is performed.
        Current.Game = null;
        Current.CreatingWorld = null;
        Current.ProgramState = ProgramState.Entry;
        typeof(DefOfHelper).GetField("bindingNow", Static).SetValue(null, true);
        SetAccess("full", AllGroups());
        ResearchProjectDef alpha = Project("RegressionAlpha");
        Project("RegressionBeta");
        Project("RegressionGamma");
        foreach (string suffix in new[] { "Alpha", "Beta", "Gamma" })
            DefDatabase<WorkTypeDef>.Add(new WorkTypeDef { defName = "RegressionWork" + suffix, label = "Regression work " + suffix });

        RegisterMainMenuChecks(alpha);
        RegisterHistoryChecks();
        RegisterDialogChecks();
        RegisterAgentLogChecks();
        RegisterLetterRevisionChecks();
        RegisterGameActionChecks();
        RegisterMainMenuWorldChecks();
        RegisterDefSearchChecks();
        RegisterDispatcherChecks();
        RegisterCallChecks();
        RegisterAdvanceWatcherChecks();
        RegisterHarnessFollowUpChecks();
        RegisterDangerChecks();
        RegisterCameraChecks();
        RegisterRouterJsonChecks();
        RegisterAdvanceChoiceChecks();
        RegisterAdvanceFireChecks();
        RegisterFirePlanChecks();
        RegisterGlanceChecks();
        RegisterNotificationChecks();
        RegisterFaithBuildingChecks();
        RegisterAdvanceGroupChecks();
        RegisterAdvanceHostileChecks();
        RegisterAdvanceColonistChecks();
        RegisterEventBudgetChecks();
        RegisterRescueRaceChecks();
        RegisterSaveSettingsChecks();
        RegisterErrorClarityChecks();
        RegisterBuildingPlanChecks();
        RegisterReadCoreChecks();
        RegisterLineOpeningChecks();
        RegisterPartitionColumnChecks();
        RegisterConstructionChecks();
        RegisterPlannedRouteChecks();
        RegisterPowerRemovalChecks();
        RegisterPlanStageChecks();
        RegisterTestIncidentChecks();
        RegisterAgentLogEndChecks();
        RegisterTradePreviewChecks();
        RegisterTradeCommitChecks();
        RegisterTradeGiftChecks();
        RegisterTradeWindowChecks();
        RegisterCaravanCargoChecks();
        RegisterTradeFavorChecks();
        RegisterCaravanOrderChecks();
        RegisterMechGroupChecks();
        RegisterPawnOrderChecks();
        RegisterSurgeryChecks();
        RegisterOverlordChecks();
        RegisterRitualDialogChecks();
        RegisterNamingInputChecks();
        RegisterNewGameSetupChecks();
        RegisterSetupPinChecks();
        RegisterChoiceWindowChecks();
        RegisterFightPlanChecks();
        RegisterBridgeServerChecks();
        RegisterZoneRecordChecks();
        RegisterRectangleRefusalChecks();
        RegisterPlanPreviewChecks();
        RegisterHealthPinChecks();
        RegisterZonePinChecks();
        RegisterDesignationRefusalChecks();
        RegisterDesignationTargetChecks();
        RegisterCellMarkChecks();
        RegisterOrderNameChecks();
        RegisterOrderRunChecks();
        RegisterOrderStateChecks();
        RegisterOrderMenuChecks();
        RegisterPlaceOutcomeChecks();
        RegisterGrowingSummaryChecks();
        RegisterIdeoligionEditChecks();
        RegisterPenPreviewChecks();
        RegisterMapSymbolChecks();
        RegisterBillSettingsChecks();
        RegisterBillWorkerChecks();
        RegisterAutonomousBillChecks();
        RegisterToolListChecks();
        RegisterFoodFlowChecks();
        RegisterAnomalyChecks();
        RegisterReferenceCatalogChecks();
        RegisterAreaStoragePinChecks();
        RegisterAreaKindChecks();
        RegisterPrisonerModeChecks();
        RegisterPawnCriteriaChecks();
        RegisterCaravanArrivalChecks();
        RegisterThoughtLabelChecks();
        RegisterWorldDistanceChecks();
        RegisterHostileSiteChecks();
        RegisterDangerGapChecks();
        RegisterPawnSettingChecks();
        RegisterPlacingChecks();
        RegisterAnyWindowChecks();
        RegisterInspectTabChecks();
        RegisterStayChecks();
        RegisterJoiningChecks();
        RegisterAdvanceRunChecks();
        RegisterLoadGuardChecks();
        RegisterToolGroupChecks();
        RegisterOperationChecks();
        RegisterSaveFileChecks();
        RegisterBusyOperationChecks();
        RegisterSetupRuleChecks();
        RegisterToolAccessChecks();
        RegisterOperationStopChecks();
        RegisterTimeRevocationChecks();
        RegisterCellListChecks();
        RegisterReceiptChecks();
        RegisterStorageChecks();
        RegisterGrowingReadChecks();
        RegisterMapProjectionChecks();
        RegisterMapSurveyChecks();
        RegisterOrderRuleChecks();
        RegisterFoodTrendChecks();
        RegisterBillStateChecks();
        RegisterStorageEditChecks();
        RegisterIngredientKindChecks();
        RegisterAdvanceSeverityChecks();
        RegisterBillRepeatChecks();
        RegisterColonyReadChecks(alpha);
        RegisterReplyBudgetChecks();
        RegisterInfoCardChecks();
        RegisterWarDeclarationChecks();
        RegisterCaravanSettleChecks();
        RegisterLaunchChecks();
        RegisterCommsCallChecks();
        RegisterHiddenEventChecks();
        RegisterGameQuestionChecks();
        RegisterVisibleChecks();
        RegisterFamilyChecks();
        RegisterPlayerSightChecks();
        RegisterAimedPressChecks();
        RegisterPressRuleChecks();
        RegisterOwnerChecks();
        RegisterBedChecks();
        RegisterAccessChecks();
        RegisterRoomReadChecks();
        RegisterGuardedReadChecks();
        RegisterRefactorPinChecks();
        RegisterDecisionPinChecks();
        RegisterAnimalOrderChecks();
        Console.WriteLine(passed + " passed; " + failed + " failed.");
        return failed == 0 ? 0 : 1;
    }

    private static ResearchProjectDef Project(string name)
    {
        var project = new ResearchProjectDef { defName = name, label = name, baseCost = 100f, description = "Regression research metadata" };
        DefDatabase<ResearchProjectDef>.Add(project);
        return project;
    }

    // A delegate of a type naming the mod's internal types, calling body with its arguments.
    private static Delegate Typed(Type delegateType, Func<object[], object> body)
    {
        MethodInfo invoke = delegateType.GetMethod("Invoke");
        ParameterExpression[] parameters = invoke.GetParameters().Select(parameter => Expression.Parameter(parameter.ParameterType)).ToArray();
        Expression call = Expression.Invoke(Expression.Constant(body), Expression.NewArrayInit(typeof(object), parameters.Select(parameter => (Expression)Expression.Convert(parameter, typeof(object)))));
        Expression result = invoke.ReturnType == typeof(void) ? call : Expression.Convert(call, invoke.ReturnType);
        return Expression.Lambda(delegateType, result, parameters).Compile();
    }

    private static object New(string type, params object[] fields)
    {
        object value = Activator.CreateInstance(mod.GetType("RiMCP.Command." + type, true), true);
        for (int i = 0; i < fields.Length; i += 2) value.GetType().GetField((string)fields[i]).SetValue(value, fields[i + 1]);
        return value;
    }

    private static T Field<T>(object value, string name)
    {
        return (T)value.GetType().GetField(name).GetValue(value);
    }

    private static string[] AllGroups()
    {
        return (string[])mod.GetType("RiMCP.Shared.ToolGroups", true).GetField("All").GetValue(null);
    }

    private static void SetAccess(string preset, string[] groups)
    {
        Invoke("RiMCP.Bridge.BridgeRuntime", "ApplyAccess", preset, groups, Array.Empty<string>(), Array.Empty<string>());
    }

    private static object Tool(string name)
    {
        return ((IEnumerable)mod.GetType("RiMCP.Shared.ToolManifest", true).GetProperty("McpTools", Static).GetValue(null)).Cast<object>().Single(tool => Field<string>(tool, "Name") == name);
    }

    private static Dictionary<string, object> ToolProperties(object spec)
    {
        return (Dictionary<string, object>)Field<Dictionary<string, object>>(spec, "InputSchema")["properties"];
    }

    // Constructing a category def loads its icon, which needs the game's content, so tests build
    // categories without running constructors.
    private static ThingCategoryDef Category(string name, params ThingDef[] defs)
    {
        ThingCategoryDef category = (ThingCategoryDef)FormatterServices.GetUninitializedObject(typeof(ThingCategoryDef));
        category.defName = name;
        category.childThingDefs = defs.ToList();
        category.childCategories = new List<ThingCategoryDef>();
        return category;
    }

    private static ThingDef PlainDef(string name)
    {
        ThingDef def = (ThingDef)FormatterServices.GetUninitializedObject(typeof(ThingDef));
        def.defName = name;
        def.virtualDefs = new List<ThingDef>();
        return def;
    }

    private static void ExpectCommandError(int status, Action action)
    {
        ExpectError("RiMCP.Command.CommandException", status, action);
    }

    private static void ExpectBridgeError(int status, Action action)
    {
        ExpectError("RiMCP.Bridge.BridgeException", status, action);
    }

    private static void ExpectError(string type, int status, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            if (e is TargetInvocationException && e.InnerException != null) e = e.InnerException;
            Check(e.GetType().FullName == type, "expected a controlled " + type + ", got " + e.GetType().Name + ": " + e.Message);
            Check((int)e.GetType().GetField("StatusCode").GetValue(e) == status, "expected status " + status + ", got " + e.GetType().GetField("StatusCode").GetValue(e));
            return;
        }
        throw new Exception("expected status " + status + " but the call succeeded");
    }

    private static object Detail(string name) => Enum.Parse(mod.GetType("RiMCP.Read.ReadDetail", true), name);
    private static object Request(string path, string method = "GET", string body = null) =>
        Activator.CreateInstance(mod.GetType("RiMCP.Bridge.BridgeRequest", true), new object[] { method, new Uri("http://127.0.0.1" + path), body });
    private static object Route(string key = null, string value = null)
    {
        var values = new Dictionary<string, string>();
        if (key != null) values[key] = value;
        return Activator.CreateInstance(mod.GetType("RiMCP.Bridge.RouteMatch", true), new object[] { values });
    }
    private static Dictionary<string, object> Call(string service, string method, string path, string key = null, string value = null, string ns = "RiMCP.Read.")
    {
        object response = Invoke(ns + service, method, Request(path), Route(key, value));
        Check((int)response.GetType().GetField("StatusCode").GetValue(response) == 200, "endpoint did not return status 200");
        return Envelope(response);
    }
    private static Dictionary<string, object> Envelope(object response) => Json.Deserialize<Dictionary<string, object>>((string)response.GetType().GetField("Body").GetValue(response));
    private static object Invoke(string type, string method, params object[] args)
    {
        try { return mod.GetType(type, true).GetMethod(method, Static).Invoke(null, args); }
        catch (TargetInvocationException e) { throw e.InnerException ?? e; }
    }
    private static Dictionary<string, object> Data(Dictionary<string, object> envelope) => (Dictionary<string, object>)envelope["data"];
    private static ArrayList Rows(object value) => (ArrayList)value;
    private static void Check(bool condition, string reason)
    {
        if (!condition) throw new Exception(reason);
    }
    private static void Test(string name, Action test)
    {
        try
        {
            test();
            passed++;
            Console.WriteLine("PASS " + name);
        }
        catch (Exception e)
        {
            while (e is TargetInvocationException && e.InnerException != null) e = e.InnerException;
            failed++;
            Console.WriteLine("FAIL " + name + ": " + e.GetType().Name + ": " + e.Message);
            if (Environment.GetEnvironmentVariable("RIMCP_TRACE") != null) Console.WriteLine(e);
        }
    }
}
