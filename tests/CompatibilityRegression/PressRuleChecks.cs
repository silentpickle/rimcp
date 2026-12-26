using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.Serialization;
using RimWorld;
using RimWorld.Planet;
using Verse;

// What a press does around the button itself: the facing it places with, the tool it leaves the player,
// what it warns of first, and whose switch it goes by. The game's own classes stand in wherever they can
// be built without a game.
internal static partial class Program
{
    private const string InstallingType = "RiMCP.Command.Installing";

    private static void RegisterPressRuleChecks()
    {
        Test("PR1_install_turned", CheckInstallTurned);
        Test("PR2_inherited_button", CheckInheritedButton);
        Test("PR3_tool_kept", CheckToolKept);
        Test("PR4_brush_returned", CheckBrushReturned);
        Test("PR5_borrowed_switch", CheckBorrowedSwitch);
        Test("PR6_borrowed_names", CheckStandInNames);
        Test("PR7_mech_weapon", CheckMechWeapon);
        Test("PR8_landing_tile", CheckLandingTile);
        Test("PR9_landing_war", CheckLandingWar);
        Test("PR10_development_labels", CheckDebugLabels);
        Test("PR11_toggle_case", CheckToggleCase);
    }

    private static ThingDef SouthFacing()
    {
        ThingDef def = Bare<ThingDef>();
        def.rotatable = true;
        def.defaultPlacingRot = Rot4.South;
        return def;
    }

    private static void CheckInstallTurned()
    {
        InstallTool tool = Bare<InstallTool>();
        tool.Placing = SouthFacing();
        Invoke(InstallingType, "PutDown", tool, IntVec3.Zero, Rot4.East);
        Check(tool.TurnedTo == Rot4.South, "the game's own Select turns the tool to the usual facing");
        Check(tool.PlacedFacing == Rot4.East, "the building is put down facing the way that was checked: " + tool.PlacedFacing);
    }

    // The game's own code for the button, or the option, of every interactable part, bound to this one.
    private static Action InheritedButton(CompInteractable part)
    {
        MethodInfo press = typeof(CompInteractable).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic).First(method => method.Name.StartsWith("<CompGetGizmosExtra>", StringComparison.Ordinal));
        return (Action)Delegate.CreateDelegate(typeof(Action), part, press);
    }

    private static Action InheritedOption(CompInteractable part)
    {
        MethodInfo choose = typeof(CompInteractable).GetNestedTypes(BindingFlags.NonPublic)
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
            .First(method => method.Name.StartsWith("<CompFloatMenuOptions>", StringComparison.Ordinal));
        object closure = FormatterServices.GetUninitializedObject(choose.DeclaringType);
        choose.DeclaringType.GetFields().First(field => field.FieldType == typeof(CompInteractable)).SetValue(closure, part);
        return (Action)Delegate.CreateDelegate(typeof(Action), closure, choose);
    }

    private static string WarnedOf(Action code, bool option)
    {
        var chosen = (FloatMenuOption)FormatterServices.GetUninitializedObject(typeof(FloatMenuOption));
        chosen.action = code;
        object origin = option
            ? Invoke("RiMCP.Command.GameActions", "ForOption", new FloatMenuOptionProvider_FromThing(), chosen, null)
            : forButton(new Command_Action { action = code, defaultDesc = "It ends here." });
        return Field<string>(origin, "Irreversible");
    }

    private static void CheckInheritedButton()
    {
        CompInteractable[] permanent =
        {
            Bare<CompObeliskTriggerInteractor>(), Bare<CompObeliskDeactivationInteractor>(), Bare<CompObelisk_Labyrinth>(), Bare<CompDestroyHeart>(),
            Bare<CompDisableUnnaturalCorpse>(), Bare<CompGoldenCube>(), Bare<CompNociosphere>(), Bare<CompVoidStructure>()
        };
        foreach (CompInteractable part in permanent)
        {
            Check(WarnedOf(InheritedButton(part), false) == "It ends here.", part.GetType().Name + "'s button, whose code is in its base type, gives the game's warning");
            Check(WarnedOf(InheritedOption(part), true) != null, "so does its right-click option");
        }
        CompInteractable turret = Bare<CompInteractableFoamTurret>();
        Check(WarnedOf(InheritedButton(turret), false) == null && WarnedOf(InheritedOption(turret), true) == null, "a foam turret's needs no agreement");
        Check(WarnedOf(Expression.Lambda<Action>(Expression.Empty()).Compile(), false) == null, "code made while the game runs belongs to no type, and is still read");
    }

    private static object Held(DesignatorManager hand)
    {
        return Activator.CreateInstance(mod.GetType("RiMCP.Command.HeldTool", true), hand);
    }

    private static string GiveBack(object held, bool sameMap)
    {
        return (string)held.GetType().GetMethod("GiveBack").Invoke(held, new object[] { sameMap });
    }

    private static DesignatorManager Hand(Designator tool)
    {
        var hand = new DesignatorManager();
        typeof(DesignatorManager).GetField("selectedDesignator", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(hand, tool);
        return hand;
    }

    // The game's Install tool reads the selected thing whenever it is taken up, and fails without one.
    private static void CheckToolKept()
    {
        FieldInfo facing = typeof(Designator_Place).GetField("placingRot", BindingFlags.Instance | BindingFlags.NonPublic);
        Designator_Install tool = Bare<Designator_Install>();
        facing.SetValue(tool, Rot4.East);
        DesignatorManager hand = Hand(tool);
        object held = Held(hand);
        hand.Deselect();
        Check(GiveBack(held, true) == null && hand.SelectedDesignator == tool, "the player's tool is back in their hand, whatever is selected");
        Check((Rot4)facing.GetValue(tool) == Rot4.East, "facing as they had turned it");
        hand.Deselect();
        Check(GiveBack(held, false) == null && hand.SelectedDesignator == null, "on another map it stays away, as the game has it");
        Check(GiveBack(Held(hand), true) == null && hand.SelectedDesignator == null, "an empty hand stays empty");
    }

    private static void CheckBrushReturned()
    {
        InstallTool tool = Bare<InstallTool>();
        tool.Placing = SouthFacing();
        Designator_AreaAllowedExpand brush = Bare<Designator_AreaAllowedExpand>();
        brush.defaultLabel = "Expand allowed area";
        Area_Allowed theirs = Bare<Area_Allowed>();
        Area_Allowed other = Bare<Area_Allowed>();
        Action<DesignatorManager> press = pressed =>
        {
            Designator_AreaAllowed.selectedArea = other;
            pressed.Select(brush);
        };
        Designator_AreaAllowed.selectedArea = theirs;
        try
        {
            DesignatorManager hand = Hand(tool);
            object held = Held(hand);
            press(hand);
            Check(GiveBack(held, true) == brush.defaultLabel && hand.SelectedDesignator == tool, "a brush the press handed over is put away and named, and the player's tool is back");
            hand = Hand(null);
            held = Held(hand);
            press(hand);
            Check(GiveBack(held, true) == brush.defaultLabel && hand.SelectedDesignator == null, "an empty hand is empty again");
            hand = Hand(brush);
            held = Held(hand);
            press(hand);
            Check(GiveBack(held, true) == brush.defaultLabel && hand.SelectedDesignator == brush && Designator_AreaAllowed.SelectedArea == theirs, "the player's own brush paints their area again, not the one pressed");
        }
        finally
        {
            Designator_AreaAllowed.selectedArea = null;
        }
    }

    private static void SetToolsOff(params string[] tools)
    {
        MethodInfo apply = mod.GetType("RiMCP.Bridge.BridgeRuntime", true).GetMethod("ApplyAccess", Static, null, new[] { typeof(string), typeof(IEnumerable<string>), typeof(IEnumerable<string>), typeof(IEnumerable<string>) }, null);
        apply.Invoke(null, new object[] { "custom", AllGroups(), Array.Empty<string>(), tools });
    }

    // The game's own code for a button of this part, bound to one of its type.
    private static object PartButton(Type written, object part)
    {
        MethodInfo press = written.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic).First(method => method.ReturnType == typeof(void) && method.Name.StartsWith("<CompGetGizmosExtra>", StringComparison.Ordinal));
        return forButton(new Command_Action { action = (Action)Delegate.CreateDelegate(typeof(Action), part, press) });
    }

    private static void CheckBorrowedSwitch()
    {
        FloatMenuOption ritual = (FloatMenuOption)FormatterServices.GetUninitializedObject(typeof(FloatMenuOption));
        var origins = new Dictionary<string, object>
        {
            { "loading pods", forButton(new Command_LoadToTransporter()) },
            { "unloading them", PartButton(typeof(CompTransporter), Bare<CompTransporter>()) },
            { "replanting, a kind of installing,", forButton(Bare<Designator_Replant>()) },
            { "a hitching spot's caravan", PartButton(typeof(CompHitchingSpot), Bare<CompHitchingSpot>()) },
            { "a thermostat", PartButton(typeof(CompTempControl), Bare<CompTempControl>()) },
            { "a ritual's option", Invoke("RiMCP.Command.GameActions", "ForOption", new FloatMenuOptionProvider_StartRitual(), ritual, null) }
        };
        try
        {
            SetToolsOff("commit_launch", "place_blueprint", "commit_caravan_draft", "set_target_temperature", "start_ritual");
            foreach (KeyValuePair<string, object> each in origins)
            {
                Check(((string)Invoke("RiMCP.Command.GameActions", "Barred", each.Value) ?? "").Contains("off in RimMCP settings"), each.Key + " is listed as switched off with its tool");
                ExpectCommandError(Forbidden, () => Invoke("RiMCP.Command.Press", "Check", each.Value));
            }
            object ordinary = forButton(new Command_Action { action = Log.Clear });
            Invoke("RiMCP.Command.Press", "Check", ordinary);
            SetToolsOff("designate");
            foreach (KeyValuePair<string, object> each in origins)
            {
                Check(Invoke("RiMCP.Command.GameActions", "Barred", each.Value) == null, each.Key + " can be pressed while its tool is on");
                Invoke("RiMCP.Command.Press", "Check", each.Value);
            }
        }
        finally
        {
            SetAccess("full", AllGroups());
        }
    }

    // A type or a tool that was renamed would leave its button unguarded without a sound.
    private static void CheckStandInNames()
    {
        var pairs = (Dictionary<string, string>)mod.GetType("RiMCP.Command.GameActions", true).GetField("StandIns", Static).GetValue(null);
        var tools = new HashSet<string>(((IEnumerable)mod.GetType("RiMCP.Shared.ToolManifest", true).GetProperty("McpTools").GetValue(null)).Cast<object>().Select(tool => Field<string>(tool, "Name")));
        HashSet<string> types = GameTypeNames();
        Check(pairs.Keys.All(types.Contains), "every type is in the game: " + pairs.Keys.FirstOrDefault(name => !types.Contains(name)));
        Check(pairs.Values.All(tools.Contains), "every tool is in the manifest: " + pairs.Values.FirstOrDefault(name => !tools.Contains(name)));
    }

    private static Pawn Armed(Thing weapon)
    {
        Pawn pawn = Bare<Pawn>();
        Pawn_EquipmentTracker equipment = (Pawn_EquipmentTracker)FormatterServices.GetUninitializedObject(typeof(Pawn_EquipmentTracker));
        var held = new ThingOwner<ThingWithComps>();
        ((List<ThingWithComps>)typeof(ThingOwner<ThingWithComps>).GetField("innerList", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(held)).Add((ThingWithComps)weapon);
        typeof(Pawn_EquipmentTracker).GetField("equipment", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(equipment, held);
        pawn.equipment = equipment;
        return pawn;
    }

    private static void CheckMechWeapon()
    {
        ThingWithComps rifle = Bare<ThingWithComps>();
        ThingWithComps builtIn = Bare<ThingWithComps>();
        Pawn mech = Armed(builtIn);
        Pawn prisoner = Armed(rifle);
        prisoner.guest = (Pawn_GuestTracker)FormatterServices.GetUninitializedObject(typeof(Pawn_GuestTracker));
        prisoner.guest.guestStatusInt = GuestStatus.Prisoner;
        var found = ((IEnumerable<Thing>)Invoke("RiMCP.Command.CaravanGear", "WornBy", (object)new[] { mech, prisoner })).ToList();
        Check(found.Count == 1 && ReferenceEquals(found[0], rifle), "only what people hold can be moved, not a mech's own gun: " + found.Count);
    }

    // The game's own closure for a landing in a launch menu, which knows the tile and the kind of arrival.
    private static Action LandingOption(Type arrival, PlanetTile tile)
    {
        MethodInfo land = typeof(TransportersArrivalActionUtility).GetNestedTypes(BindingFlags.NonPublic)
            .Where(type => type.IsGenericTypeDefinition && type.GetField("destinationTile") != null && type.Name.Contains("DisplayClass"))
            .Select(type => type.MakeGenericType(arrival))
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic))
            .First(method => method.Name.StartsWith("<GetFloatMenuOptions>", StringComparison.Ordinal));
        object closure = FormatterServices.GetUninitializedObject(land.DeclaringType);
        land.DeclaringType.GetField("destinationTile").SetValue(closure, tile);
        return (Action)Delegate.CreateDelegate(typeof(Action), closure, land);
    }

    // A toggle is found by its label in any case, on the building asked for and on the one a mod puts in its place.
    private static void CheckToggleCase()
    {
        var toggle = Blank<Command_Toggle>();
        toggle.defaultLabel = "for guests";
        Func<string, bool> named = label => (bool)Invoke("RiMCP.Command.GizmoService", "IsNamed", toggle, label);
        Check(named("For guests") && named("for GUESTS"), "case does not matter");
        Check(!named("For prisoners"), "another label is another toggle");
    }

    private static void CheckLandingTile()
    {
        var tile = new PlanetTile(WorldPlace, NoLayer);
        Action visit = LandingOption(typeof(TransportersArrivalAction_VisitSite), tile);
        Check((Type)Invoke(FlightType, "ArrivalType", visit) == typeof(TransportersArrivalAction_VisitSite), "a menu's landing at a site is read as one");
        Check(Equals(Invoke(FlightType, "ArrivalTile", visit), tile), "with the tile the site is on");
        Check(Invoke(FlightType, "ArrivalTile", (Action)(() => { })) == null && Invoke(FlightType, "ArrivalTile", (object)null) == null, "an option that keeps no tile has none");
        Check(Invoke(IrreversibleType, "SiteLanding", LandingOption(typeof(TransportersArrivalAction_GiveGift), tile)) == null, "only a landing at a site is judged by the site");
        string cost = (string)Invoke(WarType, "Cost", RegressionWar(true));
        Check(cost.Contains("war with Rivertown") && !cost.Contains("declareWar"), "the warning gives the cost, and leaves how to agree to the tool that asks: " + cost);
    }

    private static void SetHidden(object owner, Type declared, string field, object value)
    {
        declared.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).SetValue(owner, value);
    }

    private static Faction TestFaction(string name, bool player)
    {
        Faction faction = Bare<Faction>();
        faction.def = Bare<FactionDef>();
        faction.def.isPlayer = player;
        SetHidden(faction, typeof(Faction), "name", name);
        SetHidden(faction, typeof(Faction), "relations", new List<FactionRelation>());
        return faction;
    }

    // A game whose world has one site, of a faction neither hostile nor able to change its goodwill.
    private static Game NeutralSiteGame(PlanetTile tile)
    {
        Faction player = TestFaction("Colony", true);
        Faction owner = TestFaction("Rivertown", false);
        owner.def.permanentEnemy = true;
        ((List<FactionRelation>)typeof(Faction).GetField("relations", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(owner)).Add(new FactionRelation(player, FactionRelationKind.Neutral));
        ((List<FactionRelation>)typeof(Faction).GetField("relations", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(player)).Add(new FactionRelation(owner, FactionRelationKind.Neutral));
        Site site = Bare<Site>();
        site.customLabel = "Outpost";
        SitePart part = Bare<SitePart>();
        part.def = Bare<SitePartDef>();
        part.def.considerEnteringAsAttack = true;
        site.parts = new List<SitePart> { part };
        SetHidden(site, typeof(WorldObject), "factionInt", owner);
        SetHidden(site, typeof(WorldObject), "tile", tile);
        var world = (World)FormatterServices.GetUninitializedObject(typeof(World));
        world.worldObjects = (WorldObjectsHolder)FormatterServices.GetUninitializedObject(typeof(WorldObjectsHolder));
        SetHidden(world.worldObjects, typeof(WorldObjectsHolder), "sites", new List<Site> { site });
        world.factionManager = (FactionManager)FormatterServices.GetUninitializedObject(typeof(FactionManager));
        SetHidden(world.factionManager, typeof(FactionManager), "ofPlayer", player);
        world.factionManager.goodwillSituationManager = new GoodwillSituationManager();
        SetHidden(world.factionManager.goodwillSituationManager, typeof(GoodwillSituationManager), "cachedData", new Dictionary<Faction, List<GoodwillSituationManager.CachedSituation>> { { owner, new List<GoodwillSituationManager.CachedSituation>() } });
        var game = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
        SetHidden(game, typeof(Game), "worldInt", world);
        game.tickManager = new TickManager();
        return game;
    }

    private const string NotAnEnemy = "Rivertown is not your enemy.";

    // The game's language with the one text the warning is made of, already colored as the game caches it.
    private static LoadedLanguage PlainLanguage()
    {
        var language = new LoadedLanguage("Plain");
        SetHidden(language, typeof(LoadedLanguage), "workerInt", new LanguageWorker_Default());
        SetHidden(language, typeof(LoadedLanguage), "dataIsLoaded", true);
        language.keyedReplacements.Add("ConfirmAttackFriendlyFaction", new LoadedLanguage.KeyedReplacement { key = "ConfirmAttackFriendlyFaction", value = "{1} is not your enemy." });
        ((Dictionary<string, string>)typeof(ColoredText).GetField("cache", Static).GetValue(null))[NotAnEnemy] = NotAnEnemy;
        return language;
    }

    private static object LandingMenu(FakeDialog fake, Action landing)
    {
        object adapter = FakeAdapter(fake);
        Type type = adapter.GetType();
        type.GetField("Kind").SetValue(adapter, "menu");
        type.GetField("Callback").SetValue(adapter, Typed(type.GetField("Callback").FieldType, args => landing));
        return adapter;
    }

    private static void CheckLandingWar()
    {
        Type runner = mod.GetType("RiMCP.Command.Interactions", true);
        var tile = new PlanetTile(WorldPlace, NoLayer);
        LoadedLanguage spoken = LanguageDatabase.activeLanguage;
        LanguageDatabase.activeLanguage = PlainLanguage();
        Current.Game = NeutralSiteGame(tile);
        try
        {
            var fake = new FakeDialog();
            object menu = LandingMenu(fake, LandingOption(typeof(TransportersArrivalAction_VisitSite), tile));
            object dialog = runner.GetMethod("Start", Static).Invoke(null, new object[] { "order_caravan", "a caravan's button", menu, null, null });
            string id = Field<string>(dialog, "Id");
            Func<string, object> answer = more => Invoke("RiMCP.Command.DecisionCommandService", "AnswerDialog",
                Request("/v1/interactions/" + id + "/answer", "POST", "{\"page\":" + Field<int>(dialog, "Page") + ",\"option\":\"1\"" + more + "}"), Route("interactionId", id));
            ExpectCommandError(Conflict, () => answer(""));
            Check(fake.Chosen.Count == 0, "landing at a site whose faction would go to war is not chosen without agreement");
            answer(",\"irreversible\":true");
            Check(fake.Chosen.Count == 1, "with it the landing goes ahead");
        }
        finally
        {
            Current.Game = null;
            LanguageDatabase.activeLanguage = spoken;
            runner.GetMethod("Reset", Static).Invoke(null, null);
        }
    }

    // The game's own labels, as its research, quest, health, gear and gene code writes them.
    private static void CheckDebugLabels()
    {
        Func<string, bool> development = label => (bool)Invoke("RiMCP.Command.GameActions", "DevelopmentOnly", label);
        string[] tools =
        {
            "DEV: Accept instantly", "Dev: Cooldown Spit", "(Debug) Fill", "Debug: Finish now", "Debug: Apply techprint", "Debug: Finish psychic ritual", "Dev tool...", "Devtool...",
            "Send signal", "Send defined signal...", "Copy debug to clipboard", "Generate random subquest", "AddQuest RelicHunt", "End QuestPart_Delay (quest.id=4, index=7)"
        };
        string missed = tools.FirstOrDefault(label => !development(label));
        Check(missed == null, "a development tool is not offered to agents: " + missed);
        string[] ordinary = { "Accept quest", "Research", "Develop", "End ritual", "Send", "Device", null };
        string taken = ordinary.FirstOrDefault(label => development(label));
        Check(taken == null, "the game's ordinary buttons are: " + taken);
    }
}

// The game's install tool without a map: it is taken up by the game's manager and notes how it was put
// down.
internal sealed class InstallTool : Designator_Install
{
    internal ThingDef Placing { get; set; }
    internal Rot4 TurnedTo { get; private set; }
    internal Rot4 PlacedFacing { get; private set; }

    public override BuildableDef PlacingDef
    {
        get { return Placing; }
    }

    public override void ProcessInput(UnityEngine.Event ev)
    {
        new DesignatorManager().Select(this);
        TurnedTo = placingRot;
    }

    public override void DesignateSingleCell(IntVec3 c)
    {
        PlacedFacing = placingRot;
    }
}
