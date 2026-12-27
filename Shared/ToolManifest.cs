#nullable disable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace RiMCP.Shared
{
    internal sealed class ToolSpec
    {
        public readonly string HandlerId;
        // Access group from ToolGroups; null for bridge routes that are always reachable.
        public readonly string Group;
        public readonly string Name;
        public readonly string Description;
        public readonly string Method;
        public readonly string PathTemplate;
        public readonly string[] QueryKeys;
        public readonly string[] BodyKeys;
        public readonly Dictionary<string, object> InputSchema;
        public readonly Dictionary<string, object> Annotations;
        public readonly bool ExposeAsMcp;

        public ToolSpec(string handlerId, string group, string name, string description, string method, string pathTemplate, string[] queryKeys, string[] bodyKeys, Dictionary<string, object> inputSchema, Dictionary<string, object> annotations, bool exposeAsMcp)
        {
            HandlerId = handlerId;
            Group = group;
            Name = name;
            Description = description;
            Method = method;
            PathTemplate = pathTemplate;
            QueryKeys = queryKeys ?? new string[0];
            BodyKeys = bodyKeys ?? new string[0];
            InputSchema = inputSchema ?? new Dictionary<string, object>();
            Annotations = annotations ?? new Dictionary<string, object>();
            ExposeAsMcp = exposeAsMcp;
        }

        public bool ReadsOnly
        {
            get { return Annotations.TryGetValue(ToolManifest.ReadOnlyHint, out object hint) && hint is true; }
        }

        public Dictionary<string, object> ToDto()
        {
            return J(
                F("handlerId", HandlerId),
                F("group", Group),
                F("name", Name),
                F("description", Description),
                F("method", Method),
                F("pathTemplate", PathTemplate),
                F("queryKeys", QueryKeys),
                F("bodyKeys", BodyKeys),
                F("inputSchema", InputSchema),
                F("annotations", Annotations),
                F("exposeAsMcp", ExposeAsMcp));
        }

        private static KeyValuePair<string, object> F(string name, object value)
        {
            return new KeyValuePair<string, object>(name, value);
        }

        private static Dictionary<string, object> J(params KeyValuePair<string, object>[] fields)
        {
            Dictionary<string, object> dto = new Dictionary<string, object>();
            foreach (KeyValuePair<string, object> field in fields)
            {
                dto[field.Key] = field.Value;
            }
            return dto;
        }
    }

    internal sealed class ToolProperty
    {
        public readonly string Name;
        public readonly Dictionary<string, object> Schema;

        public ToolProperty(string name, Dictionary<string, object> schema)
        {
            Name = name;
            Schema = schema;
        }
    }

    // Players enable tools by group. A tool added later inherits its group's setting.
    internal static class ToolGroups
    {
        public const string Observe = "observe";
        public const string Diagnostics = "diagnostics";
        public const string Time = "time";
        public const string Administration = "administration";
        public const string Orders = "orders";
        public const string PawnControl = "pawnControl";
        public const string Decisions = "decisions";
        public const string GameSettings = "gameSettings";
        public const string GameSetup = "gameSetup";
        // What viewers see: the camera now, and later overlays and captions for streams. It changes
        // the view, never the colony.
        public const string Presentation = "presentation";

        public static readonly string[] All = { Observe, Diagnostics, Time, Administration, Orders, PawnControl, Decisions, GameSettings, GameSetup, Presentation };

        public static string Label(string group)
        {
            switch (group)
            {
                case Observe: return "Observe";
                case Diagnostics: return "Diagnostics";
                case Time: return "Time";
                case Administration: return "Administration";
                case Orders: return "Orders";
                case PawnControl: return "Pawn control";
                case Decisions: return "Decisions";
                case GameSettings: return "Game settings";
                case GameSetup: return "Game setup";
                case Presentation: return "Presentation";
                default: return group;
            }
        }

        public static string Description(string group)
        {
            switch (group)
            {
                case Observe: return "Read the colony, pawns, map, defs, and time status.";
                case Diagnostics: return "Read loaded mods, the game log, and game options; export reference data; with Test incidents on, fire test incidents.";
                case Time: return "Pause, set the speed, and advance time.";
                case Administration: return "Change work priorities, assignments, policies, bills, research, and animal training.";
                case Orders: return "Map orders: forbid, haul, cut, harvest, mine, deconstruct, and cancel; animal designations; blueprints; caravans; and trade.";
                case PawnControl: return "Draft pawns and give them direct orders: equip, wear, move, attack, rescue, and tend.";
                case Decisions: return "Answer letters and quest offers: who joins the colony, what comes to it, and which rewards.";
                case GameSettings: return "Change the storyteller, difficulty, and global game options.";
                case GameSetup: return "Save, load, and leave games, and set up new ones. It can abandon a colony or overwrite a save, so only Full control includes it.";
                case Presentation: return "Move the camera and show captions, cards and clean shots, so viewers see what agents are doing. It changes the view, never the colony, and waits while the player moves the camera.";
                default: return "";
            }
        }
    }

    internal static class ReadShape
    {
        public const string BatchPathId = "~batch";
        public const int MaxIds = 32;
        private static readonly string[] Common = { "id", "def", "cell" };
        public static readonly string[] BuildingFields = Common.Concat(new[] {
            "ids", "position", "label", "hitPoints", "maxHitPoints", "faction", "stuff", "size",
            "passability", "power", "battery", "fuel", "billGiver", "rotation", "temperatureControl", "contents", "pen", "inspectText",
            "ownership", "bed", "freeFor", "open", "heldOpen"
        }).ToArray();
        public static readonly string[] ThingFields = Common.Concat(new[] {
            "label", "x", "z", "count", "forbidden", "inStorage", "storage", "distance", "hitPoints", "maxHitPoints", "quality", "inspectText"
        }).ToArray();
        public static readonly string[] PlantFields = Common.Concat(new[] {
            "label", "x", "z", "growth", "harvestable", "canYield", "isTree", "isStump",
            "harvestProduct", "baseHarvestYield", "designations"
        }).ToArray();
        public static readonly string[] PawnFields = Common.Concat(new[] {
            "ids", "name", "label", "role", "kindDef", "faction", "gender", "ageBiologicalYears", "downed",
            "dead", "drafted", "position", "heldBy", "mentalState", "currentJob", "queuedJobs", "ideoligion", "prisoner", "slave", "stay", "joins", "needs",
            "mood", "health", "skills", "traits", "work", "schedule", "assignments", "training", "gear", "inventory", "relations", "inspectText",
            "incapable", "incapableTags", "thoughts", "bio", "log", "animal", "away", "owns"
        }).ToArray();
        public static readonly string[] PawnFilters =
        {
            "core", "colony", "colonist", "colonists", "slave", "slaves", "prisoner", "prisoners",
            "guest", "guests", "babies", "children", "colonyAnimal", "colonyAnimals", "animals",
            "colonyMech", "colonyMechs", "mechs", "ghoul", "ghouls", "wildAnimal", "wildAnimals", "wildlife",
            "hostile", "hostiles", "threats", "entity", "entities", "held", "staying", "other", "others", "all"
        };
        // Who list_buildings' freeFor finds a bed for, besides one pawn by id.
        public static readonly string[] SleeperKinds = { "colonist", "slave", "prisoner", "baby", "animal", "patient" };
        public static readonly string[] GizmoFields = Common.Concat(new[] { "thing", "revision", "gizmos", "steppers" }).ToArray();
    }

    // What one edit_setup_ideoligion call may change, as the ideoligion screen allows.
    internal static class IdeoligionEditShape
    {
        public const int MaxStyles = 3;
        public const int MaxPreceptEdits = 40;
    }

    // A change's optional requestId, for safe retries.
    internal static class RequestIdShape
    {
        public const int MaxLength = 100;
    }

    // A save's name. GenText.IsValidFilename refuses longer names, so the game's save dialog does too.
    internal static class SaveShape
    {
        public const int MaxNameLength = 40;
    }

    // How much of the planet a new world covers, in percent. The world screen offers the smallest only
    // in development mode; generating it needs nothing else.
    internal static class WorldShape
    {
        public static readonly int[] Coverages = { 5, 30, 50, 100 };
    }

    internal static class AimShape
    {
        // What any call that presses something takes for the targets it goes on to ask for.
        public static readonly string[] Fields = { "aimId", "aimX", "aimZ", "aim2Id", "aim2X", "aim2Z", "aimWorldObjectId", "aimTile", "irreversible" };
    }

    internal static class GizmoShape
    {
        public const int MaxTimes = 20;
    }

    internal static class MapViewShape
    {
        public const string Roof = "roof";
        public const string Designations = "designations";
        public const string Grid = "grid";
        public const string Counts = "counts";
        public const string Cells = "cells";
        public const int MaxDetailedCells = 64;
        public static string[] Layers => new[] { Roof, Designations, "terrain", "fertility", "passable", "zone", "area", "room",
            "temperature", "building", "blueprint", "item", "plant", "pawn", "effects", "soilPatch", "ore", "buildSite", "reach", "chokepoints",
            "light", "beauty", "pathCost", "snow", "gas", "pollution", "filth", "plan" };
        public const int DefaultGridSize = 32;
        public const int MaxFineGridSize = 40;
        public const int MaxCoarseGridSize = 48;
        public const int MaxCellSpan = 400;
        public const int MaxScale = 16;
        public const int SurveyTileSize = 32;
        public const int DefaultRegionsPerClass = 1;
        public const int MaxRegionsPerClass = 3;
        public const int DefaultSurveyGroups = 4;
        public const int MaxSurveyGroups = 12;
    }

    // What set_area and the area reads call the game's own areas.
    internal static class AreaShape
    {
        public const string Home = "home";
        public const string BuildRoof = "buildRoof";
        public const string NoRoof = "noRoof";
        public const string SnowClear = "snowClear";
        public const string PollutionClear = "pollutionClear";
        public static string[] Names => new[] { Home, BuildRoof, NoRoof, SnowClear, PollutionClear };
    }

    // preview_fight's caps, shared by the manifest's schema and the bridge's checks.
    internal static class FightPlanShape
    {
        public const int MaxPawns = 6;
        public const int MaxCells = 6;
        public const int MaxTargets = 12;
        public const int DefaultTargets = 6;
    }

    // What a caravan can be sent to do, and what can be previewed for one.
    internal static class CaravanActions
    {
        public static readonly string[] Orders = { "enter", "visit", "visitSite", "attack", "peaceTalks", "giveGifts", "travel" };
        public static readonly string[] Previews = Orders.Concat(new[] { "settle" }).ToArray();
    }
    // set_operation's caps in the schema; the game's own body and list set the real ones.
    internal static class OperationShape
    {
        public const int MaxPart = 1000;
        public const int MaxBooked = 15;
    }

    // set_mech_group's caps, shared by the manifest's schema and the bridge's checks.
    internal static class MechGroupShape
    {
        public const int MaxGroups = 50;
        public const int MaxMechs = 50;
    }

    // set_caption's limits, shared by the manifest's schema and the bridge's checks.
    internal static class CaptionShape
    {
        public const int MaxLength = 160;
        public const int DefaultSeconds = 20;
        public const int MaxSeconds = 300;
    }

    // hide_interface's limits, shared by the manifest's schema and the bridge's checks.
    internal static class CleanShotShape
    {
        public const int DefaultSeconds = 10;
        public const int MaxSeconds = 60;
    }

    // show_pawn_card's limits, shared by the manifest's schema and the bridge's checks.
    internal static class PawnCardShape
    {
        public const int DefaultSeconds = 15;
        public const int MaxSeconds = 120;
    }

    // follow_camera's cap, shared by the manifest's schema and the bridge's checks.
    internal static class FollowShape
    {
        public const int MaxTargets = 30;
    }

    // play_tour's limits, shared by the manifest's schema and the bridge's checks.
    internal static class TourShape
    {
        public const int MaxShots = 20;
        public const int MinHold = 1;
        public const int DefaultHold = 5;
        public const int MaxHold = 60;
    }

    // get_history's caps, shared by the manifest's schema and the bridge's checks.
    internal static class HistoryShape
    {
        public const int MaxPoints = 12;
        public const int MaxDays = 10000;
    }

    internal static class ReplyLimits
    {
        public const string Argument = "maxBytes";
        public const int MinBytes = 1024;
        public const int DefaultBytes = 4096;
        public const int MaxBytes = 32768;
    }

    internal static class ToolManifest
    {
        public const string Version = "1";
        public const string ReadOnlyHint = "readOnlyHint";

        public static readonly string[] SharedReadKeys = { "mapId", "detail", "include", "limit", "cursor", "idsOnly" };

        // The shared keys only some reads act on: sent only when the tool's schema offers them, so the rest refuse them.
        private static readonly string[] PagingKeys = { "limit", "cursor", "idsOnly" };

        private static readonly string[] OperationKeys = { "pawnId", "action" };
        private static readonly string[] MechGroupKeys = { "mechanitorId", "group" };

        // Fields the specs read must be declared above this line.
        private static readonly ToolSpec[] specs = Create();

        public static IEnumerable<ToolSpec> All
        {
            get { return specs; }
        }

        public static IEnumerable<ToolSpec> McpTools
        {
            get { return specs.Where(spec => spec.ExposeAsMcp); }
        }

        public static Dictionary<string, object> ToDto()
        {
            return J(
                F("manifestVersion", Version),
                F("tools", specs.Select(spec => spec.ToDto()).ToArray()));
        }

        // Names this exact tool list. The proxy keeps the one it was built with and compares it with
        // the running mod's, so an old proxy knows its list is out of date.
        public static readonly Lazy<string> Fingerprint = new Lazy<string>(ComputeFingerprint);

        private static string ComputeFingerprint()
        {
            StringBuilder text = new StringBuilder();
            WriteCanonical(text, McpTools.Select(tool => tool.ToDto()));
            using (SHA256 sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString()))).Replace("-", "");
            }
        }

        private static void WriteCanonical(StringBuilder text, object value)
        {
            Dictionary<string, object> map = value as Dictionary<string, object>;
            IEnumerable items = value is string ? null : value as IEnumerable;
            if (map != null)
            {
                WriteFields(text, map);
            }
            else if (items != null)
            {
                WriteItems(text, items);
            }
            else
            {
                text.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
            }
            text.Append('\n');
        }

        private static void WriteFields(StringBuilder text, Dictionary<string, object> map)
        {
            foreach (KeyValuePair<string, object> field in map)
            {
                text.Append(field.Key).Append('=');
                WriteCanonical(text, field.Value);
            }
        }

        private static void WriteItems(StringBuilder text, IEnumerable items)
        {
            foreach (object item in items)
            {
                WriteCanonical(text.Append('['), item);
            }
        }

        public static void Validate(IEnumerable<string> knownHandlerIds)
        {
            List<string> errors = new List<string>();
            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> routes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> handlers = knownHandlerIds == null
                ? null
                : new HashSet<string>(knownHandlerIds, StringComparer.Ordinal);

            foreach (ToolSpec spec in specs)
            {
                string routeKey = spec.Method + " " + spec.PathTemplate;
                if (!routes.Add(routeKey))
                {
                    errors.Add("Duplicate route " + routeKey);
                }
                if (handlers != null && !handlers.Contains(spec.HandlerId))
                {
                    errors.Add("Unknown handlerId " + spec.HandlerId + " for " + routeKey);
                }
                if (!spec.ExposeAsMcp)
                {
                    continue;
                }
                if (string.IsNullOrWhiteSpace(spec.Name))
                {
                    errors.Add("Missing MCP name for " + routeKey);
                }
                if (!ToolGroups.All.Contains(spec.Group))
                {
                    errors.Add("Unknown access group '" + spec.Group + "' for " + spec.Name);
                }
                else if (!names.Add(spec.Name))
                {
                    errors.Add("Duplicate MCP tool " + spec.Name);
                }
                foreach (string capture in PathCaptures(spec.PathTemplate))
                {
                    if (!SchemaHasProperty(spec.InputSchema, capture))
                    {
                        errors.Add("Path capture {" + capture + "} is missing from input schema for " + spec.Name);
                    }
                }
            }

            if (errors.Count > 0)
            {
                throw new InvalidOperationException("Invalid RimMCP tool manifest: " + string.Join("; ", errors.ToArray()));
            }
        }

        private static ToolSpec[] Create()
        {
            return new[]
            {
                Get(ToolGroups.Observe, "game-context", "get_game_context", "Game-wide context: the current map and map ids, time, pause and speed (blockedBy lists windows holding the game paused; one with dialog is answered with answer_dialog, needsPlayer means the player has it open or must answer it), storyteller and difficulty, loaded expansions and mod count, build identity, and play metrics for the loaded game; include=[\"mods\"] lists every mod, and list_mods has more.", "/v1/game-context", Input(MapId(), Include("mods"))),
                Get(ToolGroups.Diagnostics, "mods", "list_mods", "Loaded mods in load order (positions from 0), or scope=installed for every installed mod, with the game version, pending changes, and the game's warnings about the mod list.", "/v1/mods", Input(Limit(), Cursor(), IdsOnly(),Prop("scope", EnumString("Mod inventory to inspect. Defaults to loaded.", "loaded", "installed")), Prop("query", Str("Optional search text for mod name or package id."))), "scope", "query"),
                Get(ToolGroups.Diagnostics, "mod", "get_mod", "One mod's metadata, dependencies, compatibility, assemblies, and settings panel names (not its settings values).", "/v1/mods/{packageId}", RequiredOnly(Prop("packageId", Str("Exact package id from list_mods, preserving any suffix distinguishing local and Workshop copies.")))),
                PostAnyGame(ToolGroups.Diagnostics, "export-reference", "export_reference", "Write the loaded buildings, research (with what each project unlocks), setup lists, trait degrees, work types and xenotypes as JSON under RimWorld's save-data folder. Returns the new local path and record counts.", "/v1/debug/reference", RequiredOnly(), Mutation(false, true), Body()),
                Get(ToolGroups.Diagnostics, "game-log", "get_game_log", "Recent in-game log entries, newest first (not the full Player.log). include=[\"stackTrace\"] or detail=full adds stack traces. The cursor is an offset into the current history.", "/v1/debug/log", Input(Detail(), Include("stackTrace"), Limit(), Cursor(), Prop("level",EnumString("Severity filter. Defaults to all.", "all", "message", "warning", "error")), Prop("query", Str("Optional case-insensitive search in messages and stack traces."))), "level", "query"),
                Get(ToolGroups.Diagnostics, "game-settings", "get_game_settings", "Global game options and the colony's storyteller and difficulty, with the choices. Global options work without a colony.", "/v1/settings", RequiredOnly()),
                Put(ToolGroups.GameSettings, "set-game-settings", "set_game_settings", "Change global options or the colony's storyteller or difficulty preset; only the fields given change. Changing only the storyteller keeps a custom difficulty.", "/v1/settings", GameSettingsInput(), IdempotentMutation(), Body("storytellerDefName", "difficultyDefName", "runInBackground", "pauseOnLoad", "automaticPauseMode", "autosaveIntervalDays", "volumeMaster", "volumeMusic")),
                Get(ToolGroups.Observe, "colony-status", "get_colony_status", "Colony dashboard: topRisks are the colony's dangers (the same rows as list_threats' dangers) plus blocked bills, worst first, each with a severity and a drill-down hint; mood gives each pawn's mental break risk by the game's own thresholds; and food: stored meals and raw nutrition, daily use at the fed rate (drainNowPerDay is the current, hunger-lowered drain), days left at the fed rate, the daily trend over up to three days, and medicineDays (all medicine on the map, stored or loose, at 0.2 a colonist a day). Only stored food counts, and food in prison cells, which colonists will not eat, is left out (prisonCellNutrition).", "/v1/colony-status", Input(MapId())),
                Get(ToolGroups.Observe, "turn-digest", "get_turn_digest", "A map's compact turn read in at most 2 KiB: pause, blocking windows and available decisions in blockingDetails, immediate risks (downed, bleeding, urgently hungry, mental break risk by level, heatstroke or hypothermia and pawns outside their safe temperature, vital work nobody can do now, threats with fires in the home area, more: the other danger rows by code, severity and count, and closest: the threat nearest the base, its cellsFromBase and trend), onScreen (the game's own urgent alerts and conditions, as the player reads them), top movers, food (meals, raw and medicineDays), recent letters, and the latest advance's outcomes. If blockingDetails is omitted for size, read get_game_context.", "/v1/turn-digest", Input(MapId())),
                Get(ToolGroups.Observe, "pawns", "list_pawns", "Pawns by filter: people, animals, mechs, ghouls, entities, babies, hostiles and more. A pawn inside something is listed too, with heldBy. stay marks someone here only for a quest: what they are to it (as), whose they are, what ends the stay and, when the game says, in how many ticks. joins marks an outsider: whether they would join ifRescued, ifRecruited and so on (yes, maybe or no), and captureAngers when taking them turns their faction hostile. include=[\"assignments\"] adds Assign-tab settings, and include=[\"assignmentOptions\"] the valid choices for them. fields=[\"id\",\"name\",\"owns\"] shows who has no bed.", "/v1/pawns", Input(MapId(), Detail(), Include(PawnSections.Concat(new[] { "assignmentOptions" }).ToArray()), Limit(), Cursor(), IdsOnly(), Prop("filter", PawnFilter())), "filter"),
                Get(ToolGroups.Observe, "pawn", "get_pawn", "One pawn by ThingID or load id, on the map, in a player caravan, carried by someone or lent to a faction (away says where; for one on loan only that and who they are): needs, mood, health, skills, traits, backstory, work it can never do (incapable), ideoligion with its certainty, the bed, throne, grave, meditation spot and deathrest casket it owns (owns), a prisoner's recruitment state, a slave's mode, suppression and days between rebellions, and stay and joins as in list_pawns. include adds thoughts (every mood thought as the Needs tab groups them, situational ones included, worst first), work, assignments, training, gear (with frayed or tattered apparel and the safe and comfortable temperature ranges), or relations (with opinions of the colony's other people, and theirs of this pawn); detail=full adds them all. Two more come only by name, not with full: log, the latest 20 entries of the Log tab, social and combat, as it words them; and bio, with title, royal title, royalty (honor, next title, heir, the permits of the colony's own people, and what the title demands of the throne room and bedroom), xenotype and active genes, certainty in its ideoligion, abilities, inspiration, a child's growth tier, guilt, and life records such as kills. Needs and mood change by the hour; gear, backstory and traits change only when something happens, so read those once per pawn and again after a change. animal gives an animal's row in the Animals or Wildlife tab: life stage, pregnancy, order, bond, master and following, or the chance it takes revenge and the handling skill it needs. For someone dead (by their id or the corpse's) it gives dead: true and corpse: its id, where it lies, and in: the grave or whatever holds it; include health (as at death), skills, gear, relations, bio or log for what the corpse's tabs show.", "/v1/pawns/{id}", Required(Prop("id", Str("Pawn ThingID or load id.")), MapId(), Detail(), Include(PawnSections))),
                Get(ToolGroups.Observe, "resources", "list_resources", "Map resources grouped by def, with food, medicine, stack, forbidden, roof, and rot details. Fogged items are hidden.", "/v1/resources", Input(MapId(), Detail(), Limit(), Cursor(), IdsOnly())),
                Get(ToolGroups.Observe, "things", "find_things", "Find haulable items (resources, food, medicine, weapons, apparel, chunks, corpses, minified buildings) with id, position, count, forbidden, and storage. Filter by def, category, excludeCategory, label, forbidden, inStorage, or distance from x and z, which sorts by distance. Unexplored areas are not searched.", "/v1/things", Input(MapId(), Detail(), Include("inspectText"), Limit(), Cursor(), IdsOnly(),Prop("def", Str("Exact ThingDef defName, such as Steel or MealSimple.")), Prop("category", Str("ThingCategoryDef defName, such as Foods, Medicine, Weapons, or ResourcesRaw.")), Prop("excludeCategory", J(F("type", "array"), F("items", J(F("type", "string"))), F("description", "ThingCategoryDef defNames to leave out, subcategories included."))), Prop("query", Str("Text to find in the item label or defName.")), Prop("forbidden", Bool("Only forbidden (true) or only allowed (false) items.")), Prop("inStorage", Bool("Only items in storage that accepts them (true), or only items outside it (false).")), Prop("x", Int("Search centre x.", 0, 1000)), Prop("z", Int("Search centre z.", 0, 1000)), Prop("radius", Int("Search radius in cells around x and z.", 1, 500))), "def", "category", "excludeCategory", "query", "forbidden", "inStorage", "x", "z", "radius"),
                Get(ToolGroups.Observe, "map-survey", "get_map_survey", "Whole-map priority overview, connected regions, and stable tile names. Include movers for visible groups and heading, and notable for visible landmarks and ore. Set overview=false for just the requested parts. Fog hides unseen contents.", "/v1/map/survey", SurveyInput(), "regionsPerClass", "overview", "moverLimit", "notableLimit"),
                Get(ToolGroups.Observe, "map-view", "get_map_view", "Map view of a rectangle in game cells. A grid runs north to south from the rectangle's north edge, with columns west to east. Each symbol shows the top feature. ? means unexplored. scale combines cells into tiles by most common symbol. as=counts returns exact counts by symbol without grid rows. layers adds roof or designations.", "/v1/map/view", MapViewInput(), "x", "z", "width", "height", "layers", "scale", "as", "tile", "effectThingId", "refreshDerived"),
                Get(ToolGroups.Observe, "check-placement", "check_placement", "Check whether a building fits at x and z, or find where it fits in an area up to 20x20, with the game's build checks. Returns fitting positions (nearest the middle first) with footprint and interaction cell offsets, rejections grouped by reason, the cost, and blockers such as missingMaterial or noConstructor. Changes nothing; uses the map shown in game.", "/v1/placement", InputWithOptionalMap(true, new[] { "x", "z" }, Prop("thingId", Str("Instead of def: a packed or standing building, to find where it could be installed or moved.")), Prop("def", Str("Building defName, such as Campfire, FueledStove, ButcherSpot, or Wall. Required without thingId.")), Prop("stuff", Str("Material defName for buildings made from one, such as WoodLog or Steel. Defaults to the game's choice. Ignored, with a note, for a building made of no material.")), Prop("rotation", EnumString("Facing. Defaults to the building's usual facing.", "north", "east", "south", "west")), Prop("effects", Bool("Capture supported stock effects at one explored cell.")), Prop("x", Int("Position x, or the west edge of the positions to check.", 0, 1000)), Prop("z", Int("Position z, or the south edge of the positions to check.", 0, 1000)), Prop("width", Int("Positions to check west to east, 1 to 20. Defaults to 1.", 1, 20)), Prop("height", Int("Positions to check south to north, 1 to 20. Defaults to 1.", 1, 20))), "thingId", "def", "stuff", "rotation", "x", "z", "width", "height", "effects"),
                Get(ToolGroups.Observe, "construction", "get_construction", "Why outstanding blueprints and frames are or are not being built, one verdict each: building (someone is on it), ready, needsMaterial, materialUnusable (enough on the map but forbidden or unreachable from the site), clearing (builders remove what is in the way first: an item, plant, the colony's own building, or rock when someone mines), blocked (blockedBy needs an order or another faction's consent), forbidden, or noBuilder (refusals give the game's own reasons). builders counts colonists able to start now; a blocked site gives constructors (colonists with Construction on) and buildersNote instead, since the blocker refuses everyone. needs counts what is left, usable at the site (counted until it covers what is left), and onMap. byVerdict and shortfalls sum every outstanding site, so read them first. A building being installed or moved is listed too, with moves (the packed item or building, and where it is now). Frames first; ids narrows to some.", "/v1/construction", Input(MapId(), Prop("ids", J(F("type", "array"), F("items", J(F("type", "string"), F("description", "Blueprint or frame ThingID."))), F("maxItems", 32), F("description", "Only these sites. Defaults to every outstanding one."))), Prop("limit", Int("Page size; defaults to 10.", 1, 200)), Cursor()), "ids"),
                Get(ToolGroups.Observe, "work", "list_work", "List work priorities, current jobs, draft state, schedules, and allowed-area context for core pawns. sweep gives a routine review's view: each pawn's job, patient when in bed rest, mental break risk, work priorities (or only workTypes), and schedule as hour blocks.", "/v1/work", Input(MapId(), Detail(), Include("schedule", "suggestions"), Limit(), Cursor(), Prop("sweep", Bool("Per pawn: job, work as defName to priority (0 unassigned), incapable among workTypes, schedule as {assignment, from, to} hour blocks (to is exclusive; to < from crosses midnight; 0 to 0 is all day), and allowedArea when restricted. Omits the work type catalog, detail, and include.")), Prop("workTypes", J(F("type", "array"), F("items", J(F("type", "string"), F("description", "WorkTypeDef defName, such as Construction."))), F("maxItems", 32), F("description", "With sweep: report only these work types. Defaults to every active one.")))), "sweep", "workTypes"),
                Get(ToolGroups.Observe, "production", "list_production", "Production bills, each with a state (active, suspended, done, paused, or targetReached) and, when active, what blocks it: missingIngredients, noWorker, needsFuel, or workbenchUnusable. detail=normal adds the usable ingredients needed and available. Reserved ingredients still count.", "/v1/production", Input(MapId(), Detail(), Limit(), Cursor())),
                Get(ToolGroups.Observe, "bill", "get_bill", "One bill by id: state, blockers, and the usable ingredients it needs and has (allowed, unforbidden, in its radius, reachable).", "/v1/bills/{id}", Required(Prop("id", Str("Bill id returned by list_production.")), MapId())),
                Put(ToolGroups.Administration, "set-bill", "set_bill", "Update (mode=update) or delete (mode=delete) a bill by id. search_defs lists bill mode defs; list_zones gives stockpile ids for SpecificStockpile.", "/v1/bills/{id}", SetBillInput(), IdempotentDestructiveMutation(), Body("mapId", "mode", "suspended", "repeatModeDefName", "repeatCount", "targetCount", "pauseWhenSatisfied", "unpauseWhenYouHave", "ingredientSearchRadius", "allowedSkillMin", "allowedSkillMax", "storeModeDefName", "storeZoneId", "worker", "requestId")),
                Get(ToolGroups.Observe, "workshops", "list_workshops", "Workbenches that take bills, with bill and recipe counts. include=[\"recipes\"] or detail=full adds the recipes that can be added.", "/v1/workshops", Input(MapId(), Detail(), Include("recipes"), Limit(), Cursor())),
                Get(ToolGroups.Observe, "workshop", "get_workshop", "Get one workshop by ThingID or load id, including current bills and available recipes that can be added at that bench.", "/v1/workshops/{id}", Required(Prop("id", Str("Workshop ThingID or load id from list_workshops.")), MapId())),
                Post(ToolGroups.Administration, "add-bill-to-workshop", "add_bill_to_workshop", "Add a bill for a recipe; duplicates are allowed. As in game, it does the recipe once unless repeatModeDefName is Forever, or TargetCount with targetCount. search_defs lists bill mode defs; list_zones gives stockpile ids for SpecificStockpile.", "/v1/workshops/{workshopId}/bills", AddBillToWorkshopInput(), AdditiveMutation(), Body("mapId", "recipeDefName", "suspended", "repeatModeDefName", "repeatCount", "targetCount", "pauseWhenSatisfied", "unpauseWhenYouHave", "ingredientSearchRadius", "allowedSkillMin", "allowedSkillMax", "storeModeDefName", "storeZoneId", "worker", "requestId")),
                Get(ToolGroups.Observe, "zones", "list_zones", "Stockpiles, growing zones, and areas. An area's areaId is the name set_area takes (an allowed area goes by its id), and cellsLeft counts its explored cells still to roof, unroof or clear. Stockpiles show priority and accepts: the top-level categories taken fully (all), partly (some), or not at all (none), counting special filters that are off, and hit point and quality ranges when narrowed. include=[\"plans\"] adds the planning marks on the map.", "/v1/zones", Input(MapId(), Detail(), Include("plans"), Limit(), Cursor())),
                Get(ToolGroups.Observe, "zone", "get_zone", "Get full details for one zone or area by id.", "/v1/zones/{id}", Required(Prop("id", Str("Id from list_zones, or an area's name: " + string.Join(", ", AreaShape.Names) + ".")), MapId())),
                Get(ToolGroups.Observe, "environment", "get_environment", "Weather, season, conditions, hazards, and rooms with role, size, bounds (of the cells inside; the walls and doors stand one cell outside), unroofed cells, temperature, openToOutdoors and roofed. hazards gives pollution and every visible fire on the map grouped into blazes, worst first: stage (inside, atBase, near or far, as in preview_fire), fires, homeFires (those in the home area, which colonists fight), bounds and nearestColonyBuilding with its distance. The outdoors is listed only where colony beds stand (openToOutdoors true, with beds and roofedCells and no id), so a bedroom or barracks opened to the outdoors is reported rather than dropped; summary.roomsOpenToOutdoors counts these. Rooms under fog are not listed. include=[\"roomStats\"] adds how the game rates each room (impressiveness, wealth, space, beauty, cleanliness) and whose bedroom it is.", "/v1/environment", Input(MapId(), Include("roomStats"), Limit(), Cursor())),
                Get(ToolGroups.Observe, "power", "get_power", "Get power grid, stored energy, generation/consumption, and powered component context.", "/v1/power", Input(MapId(), Detail(), Limit(), Cursor())),
                Get(ToolGroups.Observe, "threats", "list_threats", "Active threats (hostiles, manhunters, predators hunting the colony's people or animals, hostile sites, and fires in the home area, as the game's alert counts them; summary.firesMapWide counts every visible fire; fogged ones are hidden), and dangers: every danger to the colony worst first, with severity, examples (examplesOmitted when a small maxBytes leaves no room; the least severe go first) and what to read next. hostilesPresent and animalThreats give each group's cellsFromBase, stage and trend (closing, holding or leaving, against cellsThen some hours ago). Dangers cover downed people (named, in bed or not, and how far from the base) and bleeding pawns, illness (whether immunity or death comes first at today's pace, in days), inMentalBreak, cutOff (colonists who can't get to food, a bed or the way out: cannotReach gives outsideAllowedArea, forbidden, forbiddenDoor, foodPolicy, lockedDoor or unreachable for each), mental break risk by the game's own thresholds, heatstroke and hypothermia, pawns outside their safe temperature, uncomfortableBeds (beds too hot or cold for their owners, with indoorCoolers that blow their heat into a closed room), hunger, threats, hostileSites, fires (in or near the base, or growing far from it, with their stage and change: plan with preview_fire), kidnapRisk (a hostile carrying a colony pawn), low or rotting food, foodOnlyInPrison, medicineDays, vital work (firefighting, doctoring, cooking, harvesting) needed now that nobody can do, unarmedFighter, leftDrafted (standing drafted with nobody left to fight), repeatSubdue (melee on someone hurt or downed within a day), fuelShort (too little of a fuel on the map to refill what burns it), powerLoss, fuelOut and offGrid power faults, mechsNotCharging, rechargersFull (of wastepacks), workMismatch (a recent botched construction, food poisoning from an incompetent cook or failed taming by someone other than the best-skilled pawn), billSkillFloor (a bill whose skill range leaves out every worker), and noResearchProject. A hostileSite is one entry for a mechanoid cluster, turret nest, hive or patch of insect cocoons, asleep or awake: state (dormant, countdown with ticksLeft, active, disabled), turretRange, wakesWithin (how close someone may come before it wakes), inReach (colonists its awake turrets can hit where they stand), bounds, nearestColonyBuilding, and contents by kind with cells; detail=full lists each thing with its id. The digest and get_colony_status count the same dangers.", "/v1/threats", Input(MapId(), Detail(), Limit(), Cursor())),
                Get(ToolGroups.Observe, "research", "get_research", "Current research, what stops it (noProject, missingResearchBench, or noResearcher), and the projects that can start now, each a short row. availableOnly=false lists every project; detail=normal adds prerequisites, bench and description.", "/v1/research", Input(Detail(), Limit(), Cursor(), Prop("availableOnly",Bool("Only projects that can be started now. On by default with a colony loaded; false lists every project."))), "availableOnly"),
                Get(ToolGroups.Observe, "ideoligions", "list_ideoligions", "Ideoligions with identity, memes, culture, and mode flags; active=false and an empty list without Ideology.", "/v1/ideoligions", Input()),
                Get(ToolGroups.Observe, "ideoligion", "get_ideoligion", "Get an ideoligion by id from list_ideoligions. Default view gives description and precepts. The rituals view gives roles, holders, ritual IDs, and active rituals on the selected map.", "/v1/ideoligions/{id}", InputWithOptionalMap(true, new[] { "id" }, Prop("id", Str("Ideoligion id returned by list_ideoligions.")), Prop("view", EnumString("Optional focused view for preview_ritual and start_ritual.", "rituals"))), "view"),
                Get(ToolGroups.Observe, "preview-ritual", "preview_ritual", "Preview a player ideoligion ritual at a visible thing or cell. Other rituals (bestowing, psychic rituals, anima linking, childbirth, speeches) start from their own button: use_gizmo opens the ritual window, which answer_dialog shows and answers. Shows the native cast, readiness and blockers. For a role change, give pawnId and roleId from the get_ideoligion rituals view (or none to remove the role).", "/v1/rituals/{ritualId}/preview", RitualInput(false), "targetId", "x", "z", "pawnId", "roleId", "rolePawns", "spectatorIds"),
                Post(ToolGroups.Administration, "start-ritual", "start_ritual", "Start the previewed Ideology ritual without opening the ritual window. Rechecks the target and cast. A role change takes effect if the ceremony succeeds. Give requestId to safely retry.", "/v1/rituals/{ritualId}/start", RitualInput(true), Mutation(false, true), Body("mapId", "targetId", "x", "z", "pawnId", "roleId", "rolePawns", "spectatorIds", "requestId")),
                Get(ToolGroups.Observe, "quests", "list_quests", "Quests as the Quests tab lists them, hidden ones left out; tab picks available, active, or historical (with dismissed ones). An available quest shows canAccept (else reason and unmetRequirements), expiresInTicks, rewardChoices (each with index, value, and needsAccepter), and accepters: the colonists who can accept it. An accepted quest shows its accepter, the reward chosen and timers: the countdowns the tab draws, urgent when the quest runs out with one. detail=normal adds the description and parts.", "/v1/quests", Input(Detail(), Limit(), Cursor(), Prop("tab",EnumString("Quests tab. Defaults to all three.", "available", "active", "historical"))), "tab"),
                Post(ToolGroups.Decisions, "answer-letter", "answer_letter", "Answer a letter waiting (letterId) as its dialog does, by option and revision from get_events; refused if its options changed since. dismiss: true dismisses it where the game allows. open: true opens a letter answered in its own window, such as a growth moment, and gives the window in dialogs. Shown in game. If the answer leads to another question, dialogs has it for answer_dialog.", "/v1/letters/{letterId}/answer", AnswerLetterInput(), Mutation(false, true), Body("option", "revision", "dismiss", "open", "requestId")),
                Post(ToolGroups.Decisions, "clear-notifications", "clear_notifications", "Clear what piles up on the player's screen in one call: every letter that asks nothing, as right-clicking each does, and the learning helper's lessons on show, as Mark learned does. A letter that waits for an answer always stays and is listed in kept, for answer_letter. Nothing is lost: letters stay in the History tab and get_events history, and quests in the Quests tab. A lesson marked learned stays learned in every colony. preview: true counts what would go and changes nothing.", "/v1/notifications/clear", ClearNotificationsInput(), Mutation(true, true), Body("what", "keepHours", "preview", "requestId")),
                Post(ToolGroups.Presentation, "focus-camera", "focus_camera", "Move the game's camera to a thing (targetId: a pawn, building or item) or a cell (x and z), to show viewers what is happening. Pans smoothly by default (seconds sets the pan for long moves; shorter moves take less), or cut jumps at once; zoom picks the game's zoom level. Changing maps, or leaving the world view, always cuts. Things in fog are not found. For a few seconds after the player moves the camera, it stays where they put it: the reply says held, with retryAfterSeconds. previous gives where the camera was, to cut back. targetId also takes a zone, and worldObjectId shows a caravan, settlement or site in the world view. inspect selects the target and opens one of the inspect tabs the game shows for it, as clicking it does: a pawn's needs, health, gear, social, character, log, training, prisoner or guest, a workbench's bills, a shelf's storage and so on, by name or by the label on the tab. If the tab is not there, inspectTabs lists those that are. inspect none closes the pane; inspect none alone (no targetId or cell) closes it without moving the camera, even during the hold. Not shown in the agent log.", "/v1/camera/focus", FocusCameraInput(), IdempotentMutation(), Body("mapId", "targetId", "x", "z", "zoom", "motion", "seconds", "inspect", "worldObjectId")),
                Post(ToolGroups.Presentation, "follow-camera", "follow_camera", "Keep the game's camera on a thing as it moves (targetIds: one pawn, or a group on one map, shown whole), or on a caravan in the world view (worldObjectId). It goes on after the reply and ends when the target is gone, focus_camera looks elsewhere, stop is true, or the player moves the camera or changes the view, which holds agent moves for a few seconds as in focus_camera. get_screen's follow says what is followed and why the last one ended. focus_camera with inspect on the one followed keeps following.", "/v1/camera/follow", FollowCameraInput(), IdempotentMutation(), Body("targetIds", "worldObjectId", "zoom", "stop")),
                Post(ToolGroups.Presentation, "set-caption", "set_caption", "Show viewers your current plan as a subtitle over the game, under your name, until seconds pass or you send another; clear=true takes it away. It is not a message: it makes no sound, stops nothing and is not kept. Use tell_player for what the player must see.", "/v1/caption", SetCaptionInput(), IdempotentMutation(), Body("text", "seconds", "clear")),
                Post(ToolGroups.Presentation, "hide-interface", "hide_interface", "Hide the game's interface for a clean shot, for a set number of seconds. It comes back by itself when the time is up, at the player's first key or click, or when a window needs an answer; show=true brings it back at once. Captions and inspect tabs are hidden with it. Refused while a window is waiting.", "/v1/interface/hide", HideInterfaceInput(), IdempotentMutation(), Body("seconds", "show")),
                Post(ToolGroups.Presentation, "pawn-card", "show_pawn_card", "Show viewers a small card about one person: portrait, mood, worst injury, weapon and strongest tie. It closes after seconds, when another is shown, or with hide=true, and never pauses the game. The reply gives the lines on it.", "/v1/pawn-card", PawnCardInput(), IdempotentMutation(), Body("pawnId", "seconds", "hide")),
                Post(ToolGroups.Decisions, "tell-player", "tell_player", "Tell the player something in game, in your own words: a plan, a warning, or something to look at. It shows as a message labelled as yours; attention: true sends a letter instead, which pauses the game if the player's options say so. Up to 280 characters; one note every 10 seconds, and 3 letters per in-game day. The agent log shows notes apart from what agents did.", "/v1/notes", TellPlayerInput(), Mutation(false, false), Body("text", "about", "x", "z", "attention", "requestId")),
                Post(ToolGroups.Decisions, "respond-to-quest", "respond_to_quest", "Accept a quest offer as the Quests tab does, or dismiss or restore a quest. An offer with rewardChoices is accepted for one (reward, its index), and one that needs an accepter takes accepter, one of its accepters in list_quests. If the game asks first, as before giving royal favor, dialogs has the question for answer_dialog. Shown in game.", "/v1/quests/{questId}/response", RespondToQuestInput(), Mutation(false, true), Body("action", "reward", "accepter", "requestId")),
                Post(ToolGroups.Observe, "answer-dialog", "answer_dialog", "Answer a dialog an agent's call opened (interactionId) by page and option id, as clicking it does, under the same rules as the call that opened it; cancel: true closes it as Escape does, where allowed. Refused once that page is no longer showing: the player answered or closed it, or it moved on or changed, which makes a new page to read. A naming window takes your own names with names, and a window that lists choices takes picks. A ritual window shows its cast, blockers and expected quality in fields: change the cast with option cast, then choose begin. An answer that goes on to ask for a target, such as where a royal permit lands, takes one as in use_gizmo. Any other window, a mod's included, has kind window: option is a control's id from options or fields, label its exact text, and set the value for one that is not a button; it does what a click does, at once, so press nothing that deletes unless you mean to. The reply gives changes and the new page. Needs the tool that opened it to be on.", "/v1/interactions/{interactionId}/answer", AnswerDialogInput(), Mutation(false, true), Aimed("page", "option", "value", "cancel", "names", "picks", "rolePawns", "spectatorIds", "label", "set", "requestId")),
                Post(ToolGroups.Administration, "assign-owner", "assign_owner", "Assign a pawn to a bed, throne, or other building with owners, or unassign one, with the Assign dialog's checks (who it takes, bed size and kind, ideoligion). Assigning to a full bed replaces an owner, as in game; unassigned lists who lost it. list_buildings with freeFor finds a place for someone.", "/v1/buildings/{buildingId}/owners", AssignOwnerInput(), Mutation(false, true), Body("mapId", "pawnId", "action", "requestId")),
                Get(ToolGroups.Observe, "pawn-actions", "list_pawn_actions", "The right-click menu a player pawn gets on a thing (targetId) or a cell (x and z), as the game builds it: each option's id, text, disabled, origin (the mod, for mod content), asksTarget when choosing it needs an aim, caution with what it will do when the game says, irreversible with what it does when that can't be undone, and unsupported with why. A comms console lists every faction and ship to call and any boss to summon. A thing gives its own options and its cell's; a cell gives everything there. Uses the map shown in game.", "/v1/pawns/{pawnId}/actions", InputWithOptionalMap(true, new[] { "pawnId" }, Prop("pawnId", Str("Pawn ThingID or load id.")), Prop("targetId", Str("A thing's or pawn's ThingID or load id.")), Prop("x", Int("Cell x.", 0, 1000)), Prop("z", Int("Cell z.", 0, 1000))), "targetId", "x", "z"),
                Post(ToolGroups.PawnControl, "choose-pawn-action", "choose_pawn_action", "Choose an option from list_pawn_actions (its revision and option, with the same target) as clicking it does; refused if the menu changed since. An option that asks for a target (asksTarget), such as whom to dress in apparel, takes aimId, or aimX and aimZ, checked by the game's or the mod's own rules; without one the reply says what it takes. An option with irreversible needs irreversible: true. dialogs has any question that follows, for answer_dialog. warnings and waitsBehind are as for order_pawn. A call to a faction opens its conversation (traders, military aid and the rest) when the pawn reaches the console, and a call to a ship its trade window, which commit_trade then deals in: that ends the advance_time run, whose reply has the dialog.", "/v1/pawns/{pawnId}/actions", ChoosePawnActionInput(), Mutation(false, true), Aimed("mapId", "targetId", "x", "z", "revision", "option", "requestId")),
                Get(ToolGroups.Observe, "gizmos", "list_gizmos", "The buttons a building or pawn (thingId) shows when selected: id, label, kind (toggle with on, action, or target with what it takes), asksTarget when an action goes on to ask for one, irreversible with what it does when that can't be undone, disabledReason, origin, unsupported with why, and the tool that presses it. A mechanitor's control groups are in list_mech_groups instead. detail=normal adds descriptions.", "/v1/things/{thingId}/gizmos", InputWithOptionalMap(true, new[] { "thingId" }, Prop("thingId", Str("The building's or pawn's ThingID or load id.")), Prop("detail", EnumString("Defaults to summary.", "summary", "normal", "full")))),
                Post(ToolGroups.Administration, "set-building-toggle", "set_building_toggle", "Turn one of the game's building toggles on or off (gizmo and revision from list_gizmos), such as a power switch, a door held open, a medical bed, or a turret's hold fire. A power switch changes once a colonist flicks it; pending says so.", "/v1/buildings/{buildingId}/toggles", SetBuildingToggleInput(), IdempotentMutation(), Body("mapId", "gizmo", "revision", "on", "requestId")),
                Put(ToolGroups.Administration, "set-building-toggles", "set_building_toggles", "Set one toggle, named by its label from list_gizmos (such as For guests or For prisoners), on up to 50 buildings in one call, without reading each building's gizmos first. The game's toggles are set as set_building_toggle does and a mod's are pressed as use_gizmo does. Each building reports on, alreadySatisfied, or refused with the reason. When a mod replaces the building to apply it, replacedBy gives the new building and its toggle state.", "/v1/batch/building-toggles", BuildingTogglesInput(), IdempotentMutation(), Body("mapId", "buildingIds", "toggle", "on", "requestId")),
                Put(ToolGroups.Administration, "set-target-temperature", "set_target_temperature", "Set a heater's, cooler's or other thermostat's target temperature in °C directly, as its gizmos would step to it. get_building shows temperatureControl: the target and, for a cooler, its cooledCell and exhaustCell with their current temperatures.", "/v1/buildings/{buildingId}/temperature", RequiredWithMap(Prop("buildingId", Str("Building ThingID or load id from list_buildings.")), Prop("targetC", J(F("type", "number"), F("minimum", -273.15), F("maximum", 1000), F("description", "Target temperature in degrees Celsius."))), Prop("requestId", SafeRetry())), IdempotentMutation(), Body("mapId", "targetC", "requestId")),
                Get(ToolGroups.Observe, "operations", "list_operations", "Surgery and drugs given by a doctor, as the Health tab's Operations list. With pawnId: booked operations in order (id, part, missingIngredients, doctor with successPercent, or noDoctor), whether the patient is in a medical bed, and offered: what can be booked now, each with recipe, parts, successPercent for the best doctor and the best allowed medicine, or disabledReason. An implant or drug that isn't on the map is left out, as in game. Without pawnId: every patient with something booked. get_operation is about saves and loads, not surgery.", "/v1/surgery", Input(MapId(), Prop("pawnId", Str("The patient's ThingID or load id: colonist, slave, prisoner, guest or animal.")), Limit(), Cursor()), "pawnId"),
                Put(ToolGroups.Administration, "set-operation", "set_operation", "Book, cancel, reorder, suspend or resume an operation on a patient: surgery, or a drug a doctor gives. action add takes recipe and part from list_operations; the others take id, and move takes position. preview true checks an add and changes nothing: it gives warnings and the best doctor's successPercent. An add that angers a faction, kills, or can't be undone is refused until accept is true.", "/v1/surgery/{pawnId}", SetOperationInput(), IdempotentDestructiveMutation(), Body("mapId", "action", "id", "recipe", "part", "position", "preview", "accept", "requestId")),
                Get(ToolGroups.Observe, "screen", "get_screen", "What is on the player's screen now: view (map, world or menu); the map's center, room, zoom and visible rectangle, with the pawns, fires and human corpses in it; or the world objects in view; what is selected, its inspectTabs and the one open (inspectTab); the main tab and windows open; and how long ago the player moved the camera. Things under fog are left out. detail=normal adds what each pawn is doing and how the game rates the room in the middle (roomStats). include=[\"readouts\"] adds the readouts at the edge of the screen as the player reads them: date, hour, season, weather, outdoor temperature, conditions, a raid countdown and the alerts.", "/v1/screen", Input(Detail(), Include("readouts"))),
                Get(ToolGroups.Observe, "colony-log", "get_colony_log", "What people said and did to each other, and every blow and shot, as the Log tab words them, for the whole colony, oldest first: tick, kind (social or combat), text, pawnIds, and the battle's name on its first entry. Without since, the latest entries; with since (cursor from the last call), those after it, with more if another page follows. minorHidden counts misses and the like the tab hides until Show all; showAll=true adds them. reset means since was from another load, and incomplete that the game may have dropped some between. One pawn's own log is get_pawn include log.", "/v1/colony-log", ObjectSchema(J(F("since", Str("cursor from the previous call.")), F("limit", Int("Entries; defaults to 30.", 1, 100)), F("kind", EnumString("Only these entries.", "social", "combat")), F("showAll", Bool("Include minor combat entries, as the tab's Show all does.")))), "since", "limit", "kind", "showAll"),
                Get(ToolGroups.Observe, "mech-groups", "list_mech_groups", "Each mechanitor on the map with bandwidth, cannotControl (why, when it cannot give orders now), and its control groups: number, workMode, the energy at which the group's mechs go to recharge and stop (rechargeBelowPercent, rechargeToPercent) and mechs with energyPercent. A mech low on energy has notRecharging: why (noRecharger for its kind, with the def it needs; fullOfWastepacks; noPower; outsideAllowedArea; forbidden; unreachable; waitingForRecharger; rechargerFree; escortMode; dormantMode; aboveGroupChargeRange; drafted; notControlled) and rechargers, how many are stopped by what. workModes lists the modes a group can take.", "/v1/mech-groups", Input(MapId())),
                Get(ToolGroups.Observe, "anomaly", "get_anomaly", "With the Anomaly expansion: the void monolith's level, what the next one needs and whether it can be activated; the entities discovered; dark research; and on this map each holding platform with what it holds, its containment, escape risk and study, and other things that can be studied. include=[\"studyNotes\"] adds the Study notes tab's text for each.", "/v1/anomaly", Input(MapId(), Include("studyNotes"))),
                Put(ToolGroups.PawnControl, "set-mech-group", "set_mech_group", "Set a mechanitor's control group: its workMode, mechs to move into it (mechIds, from any of its other groups), or both; mechs move first. Only mechs in an Escort group follow their mechanitor. A caravan draft takes mechs by pawnIds, in any workMode; Escort does not add them. Refused when the mechanitor is downed, a prisoner, or in a mental state.", "/v1/mechanitors/{mechanitorId}/groups/{group}", SetMechGroupInput(), IdempotentMutation(), Body("mapId", "workMode", "mechIds")),
                Post(ToolGroups.PawnControl, "set-stepper", "set_stepper", "Set a discovered stepper to a numeric target in its displayed units. Uses the fewest available signed button presses up to 20 and checks the inspect value after every press.", "/v1/things/{thingId}/stepper", StepperInput(), IdempotentMutation(), Body("mapId", "revision", "stepper", "target", "inspectLabel", "requestId")),
                Post(ToolGroups.PawnControl, "use-gizmo", "use_gizmo", "Press a button from list_gizmos (gizmo and revision) as a click does (when a mod replaces the thing to apply it, replacedBy gives the new one): an action, a toggle on a pawn or from a mod (on), or one that asks for a target. aimId, or aimX and aimZ, is who does it (hack, seal, activate, wear an outfit), what it is aimed at, or where; aim2Id, or aim2X and aim2Z, the second target if it asks again (an ability's destination); aimWorldObjectId or aimTile a place on the world map. The game's own rules decide, and a refusal gives its reason; without a target the reply says what it takes. Install and Reinstall take the cell as aimX and aimZ, and rotation. targetId, x, z, destinationX and destinationZ are other names for the first two. A button with irreversible needs irreversible: true. Use times to repeat an untargeted action up to 20 times and return its inspect text. dialogs has any question that follows, for answer_dialog.", "/v1/things/{thingId}/gizmos", UseGizmoInput(), Mutation(false, true), Aimed("mapId", "gizmo", "revision", "on", "rotation", "targetId", "x", "z", "destinationX", "destinationZ", "times", "requestId")),
                Get(ToolGroups.Observe, "events", "get_events", "What the game is telling the player: alerts (with culprits: the pawns, things, or places they concern, up to 10 of culpritCount), letters waiting (text, expiry, quest, and a choice letter's options), and the History tab's letters and messages. Without since, history has the latest entries; with since (history.cursor from the last call), the entries after it, oldest first, with more if another page follows. repeated lists messages the game repeated since; reset means since was from another load, and incomplete that some entries may have been dropped. detail=normal adds alert explanations and letter texts in history. When the reply would pass maxBytes, each section shows fewer rows: pass lettersNext as lettersAfter for more letters, and history.cursor as since for more history. letters=waiting lists only letters that wait for an answer.", "/v1/events", ObjectSchema(J(F("since", Str("history.cursor from the previous call.")), F("limit", Int("History entries; defaults to 20.", 1, 100)), F("letters", EnumString("all (default), waiting: only those that wait for an answer, from you or the player, or none.", "all", "waiting", "none")), F("lettersAfter", J(F("type", "integer"), F("minimum", 0), F("description", "lettersNext from the previous call: letters after that one."))), F("detail", EnumString("Defaults to summary.", "summary", "normal", "full")))), "since", "letters", "lettersAfter"),
                Get(ToolGroups.Observe, "buildings", "list_buildings", "Colony buildings by default. scope=map includes visible map buildings and exposed ore; detail=normal adds size, passability, power, battery, fuel, billGiver, and whether a door is open and heldOpen (set_building_toggles changes that). category filters by production, power, bed, storage, or a defName substring; include=[\"contents\"] adds storage contents. category=bed and freeFor add who owns each (ownership) and who a bed is for (bed), as detail=normal does.", "/v1/buildings", Input(MapId(), Prop("scope", EnumString("colony (default) or visible buildings across the map.", "colony", "map")), Detail(), Include("contents", "inspectText"), Limit(), Cursor(), Prop("category", BuildingCategory()), Prop("defNames", BuildingDefs()), Prop("excludeDefs", BuildingDefs()), Prop("freeFor", FreeForInput()), Prop("x", Int("West edge of building anchor rectangle.", 0, 1000)), Prop("z", Int("South edge.", 0, 1000)), Prop("width", Int("Rectangle width.", 1, 1001)), Prop("height", Int("Rectangle height.", 1, 1001))), "category", "defNames", "excludeDefs", "freeFor", "x", "z", "width", "height", "scope"),
                Get(ToolGroups.Observe, "building", "get_building", "One building by ThingID or load id: size, passability, rotation, power, fuel, bills, storage contents, its owners and who a bed is for, whether a door is open and heldOpen, a thermostat's target with a cooler's cooled and exhaust cells, and a pen marker's enclosure and nutrition.", "/v1/buildings/{id}", Required(Prop("id", Str("Building ThingID or load id from list_buildings.")), MapId(), Include("inspectText"))),
                Get(ToolGroups.Observe, "preview-rescue", "preview_rescue", "Preview the game's rescue option for a rescuer and patient on the shown map, including the bed and its ambient temperature. joins says whether the patient would stay, as in list_pawns. bleedOut gives the patient's ticks and hours to bleed out (left out, with bleeding false, when not bleeding), the rescuer's walk to the patient and on to the bed by path cost, and whether that walk beats the bleed-out (tending time not included).", "/v1/pawns/{pawnId}/rescue", RequiredWithMap(Prop("pawnId", Str("Player rescuer's ThingID or load id.")), Prop("targetId", Str("Downed patient's ThingID or load id."))), "targetId"),
                Get(ToolGroups.Observe, "plants", "list_plants", "Visible plants with cell, growth, harvestability, yield availability, base yield and designations. Use x and z for nearest-first, radius=0 for one cell, and canYield=true for productive harvest targets. Use returned ids with designate.", "/v1/plants", Input(MapId(), Limit(), Cursor(), IdsOnly(), Prop("def", Str("Exact plant ThingDef name.")), Prop("harvestable", Bool("Filter by current harvestability.")), Prop("canYield", Bool("Filter by whether the plant can yield a product now.")), Prop("tree", Bool("Filter by the game's tree flag.")), Prop("stump", Bool("Use false to exclude tree stumps.")), Prop("x", Int("Cell x.", 0, 1000)), Prop("z", Int("Cell z.", 0, 1000)), Prop("radius", Int("Maximum cell distance from x and z.", 0, 1500))), "def", "harvestable", "canYield", "tree", "stump", "x", "z", "radius"),
                Get(ToolGroups.Observe, "world", "list_world", "List factions and world objects. Hidden factions are left out, as in the Factions tab. Each faction gives its goodwill toward the colony (left out for a temporary one) and whether it is defeated (no bases left). Each object gives tilesFromHome, the straight-line distance to the nearest home map; preview_caravan_route gives travel time. Filter objects by kind for campaign planning. include=[\"factionTies\"] adds what each faction's row in the Factions tab shows: leader, relation with the colony, the goodwill it drifts to (naturalGoodwill, left out for a permanent enemy), and which other factions are its enemies.", "/v1/world", Input(Include("factionTies"), Limit(), Cursor(), Prop("kind", EnumString("Optional world object filter.", "settlement", "hostileSettlement", "home", "site"))), "kind"),
                Get(ToolGroups.Observe, "caravans", "list_caravans", "Player caravans on the world map with members, current route, movement blockers, food estimate, and mass used and capacity in kg (over capacity it cannot move), and travel: tilesPerDay, visibility (higher draws more ambushes) and food foraged per day. include=[\"inventory\"] adds each kind of cargo with id, count and mass, heaviest first; \"gear\" what each person holds and wears, with ids; \"buttons\" the buttons it shows where it is now, such as handing over goods a settlement asked for, making camp, or calling royal aid.", "/v1/caravans", Input(Include("inventory", "gear", "buttons"), Limit(), Cursor())),
                Get(ToolGroups.Observe, "caravan-candidates", "get_caravan_candidates", "List the native caravan pawn or supplies groups on an origin map. Each supply id represents an interchangeable group. On an encounter map, shows native reform defaults.", "/v1/caravans/candidates", Input(MapId(), Limit(), Cursor(), Prop("view", EnumString("Candidates to list. Defaults to pawns.", "pawns", "supplies"))), "view"),
                Post(ToolGroups.Observe, "preview-caravan-draft", "preview_caravan_draft", "Preview the party, supply counts, carry capacity, and route estimates using the native form or reform dialog's data. Reuse the submitted selection and returned revision to commit.", "/v1/caravans/draft/preview", CaravanDraftInput(false), ReadOnly(), Body("mapId", "pawnIds", "supplies", "targetId")),
                Post(ToolGroups.Orders, "commit-caravan-draft", "commit_caravan_draft", "Commit the previewed form or reform selection. The home map starts native packing jobs. On an encounter map RimWorld reforms directly when allowed. Supply and route estimates are approximate. Use requestId for safe retries.", "/v1/caravans/draft", CaravanDraftInput(true), Mutation(true, true), Body("mapId", "pawnIds", "supplies", "targetId", "expectedRevision", "requestId")),
                Get(ToolGroups.Observe, "preview-caravan-route", "preview_caravan_route", "Check an existing caravan's route to a world object (targetId) or, with action travel, a tile. Action settle says whether a colony can be founded on tile (default: where the caravan stands), the game's warnings, and canSettleNearby when it can't. Returns game acceptance and estimated travel ticks from the current tile. Attacking a faction that is not hostile adds war: the goodwill it costs.", "/v1/caravans/{id}/route", CaravanRouteInput(false), "targetId", "action", "tile"),
                Put(ToolGroups.Orders, "set-caravan-route", "set_caravan_route", "Order an existing caravan to enter a loaded map, visit a settlement or site, attack a settlement, bring gifts to a hostile one, hold peace talks, or just travel to a tile, on the same surface layer. Attacking a faction that is not hostile means war and needs declareWar. Rechecks the route. Pass requestId for safe retries.", "/v1/caravans/{id}/route", CaravanRouteInput(true), Mutation(true, true), Body("targetId", "action", "tile", "declareWar", "requestId")),
                Post(ToolGroups.Orders, "settle-caravan", "settle_caravan", "Found a colony on the tile where a caravan stands, as the game's Settle button does (an operation; see get_operation). The caravan ends, and its people and goods are put on a new map; the result has its mapId. Check first with preview_caravan_route action settle. Refused without confirm true, and by the game's own rules and its limit on colonies." + OperationRetries, "/v1/caravans/{id}/settle", SettleInput(), Mutation(false, true), Body("confirm", "requestId"), "waitSeconds"),
                Post(ToolGroups.Observe, "preview-launch", "preview_launch", "Transport pods and shuttles on a map. Without podIds, lists them: state (empty, loading, loaded), mass, fuel, rangeTiles, and why one can't load or launch. A shuttle called with a royal permit is one of them. With caravanId: the shuttle that caravan travels with. With podIds: view lists the pawns or supplies that can go aboard; pawnIds and supplies check a load against capacity; targetId or tile checks the flight, and once loaded gives arrivals, the game's own choices there (land, attack, gift, form a caravan), with war or loses when one can't be taken back.", "/v1/launch/preview", LaunchInput(false), ReadOnly(), Body("mapId", "podIds", "caravanId", "view", "pawnIds", "supplies", "targetId", "tile"), "limit", "cursor"),
                Post(ToolGroups.Orders, "commit-launch", "commit_launch", "Load, launch or unload pods or a shuttle from preview_launch. load gives the game's loading order for exactly the pawnIds and supplies named, all podIds as one group; colonists then carry it aboard as time passes. A load already begun is not added to: load is refused until cancel. launch flies the group, or with caravanId a caravan and its shuttle, to targetId or tile and does arrival on landing. cancel stops loading and puts everything back out. dialogs has any question the game asks first, for answer_dialog. Pods are used up; a shuttle is not.", "/v1/launch", LaunchInput(true), Mutation(true, true), Body("mapId", "podIds", "caravanId", "action", "pawnIds", "supplies", "targetId", "tile", "arrival", "x", "z", "leaveBehind", "loseContents", "declareWar", "requestId")),
                Get(ToolGroups.Observe, "defs-search", "search_defs", "Search loaded defs by kind (any Def type without the Def suffix, aliases such as research, or all), query, and category. architect lists instead what one category of the Architect menu offers to build now, each with its cost, and under orders what designate takes as kind there; Orders adds those shown only on a selected thing. sourceMod is the defining mod, not later patchers.", "/v1/defs/search", Input(Limit(), Cursor(), Prop("kind",DefKind()), Prop("query", Str("Search text for defName, label, or description.")), Prop("category", Str("Optional category filter.")), Prop("architect", Str("An Architect category, such as Structure or Furniture; a wrong one is refused with the list. Takes query, limit and cursor."))), "kind", "query", "category", "architect"),
                Get(ToolGroups.Observe, "info", "get_info", "Info-card stats for a visible thing or a definition, with research prerequisites and component classes. Filter stats by label or stat defName with query. include=[\"explanations\"] adds the game's stat reports, and \"art\" what an artwork depicts and who made it, or a book's title and text.", "/v1/info",
                    Input(MapId(), Include("explanations", "inspectText", "buttons", "art"), Limit(), Cursor(), Prop("thingId", Str("Visible thing ID.")), Prop("defName", Str("Def name from search_defs.")),
                        Prop("kind", DefKind()), Prop("stuff", Str("Optional compatible material for a ThingDef.")), Prop("query", Str("Match a stat label or defName."))),
                    "thingId", "defName", "kind", "stuff", "query"),
                Get(ToolGroups.Observe, "def", "get_def", "One def by defName, optionally of a kind as in search_defs. sourceMod is the defining mod, not later patchers.", "/v1/defs/{defName}", Required(Prop("defName", Str("Def name to retrieve.")), Prop("kind", DefKind())), "kind"),
                Put(ToolGroups.PawnControl, "set-pawn-drafted", "set_pawn_drafted", "Draft or undraft one player-controlled pawn by ThingID or load id.", "/v1/pawns/{pawnId}/drafted", RequiredWithMap(Prop("pawnId", Str("Pawn ThingID or load id.")), Prop("drafted", Bool("Whether the pawn should be drafted."))), IdempotentMutation(), Body("mapId", "drafted")),
                Put(ToolGroups.Administration, "set-pawn-work-priority", "set_pawn_work_priority", "Set a player pawn's priority for a work type: 0 disables it, 1 is highest, 4 lowest.", "/v1/pawns/{pawnId}/work/{workTypeDefName}", RequiredWithMap(Prop("pawnId", Str("Pawn ThingID or load id.")), Prop("workTypeDefName", Str("WorkTypeDef defName.")), Prop("priority", Int("Priority from 0 to 4.", 0, 4))), IdempotentMutation(), Body("mapId", "priority")),
                Put(ToolGroups.Administration, "set-pawn-assignment", "set_pawn_assignment", "Set one Assign-style pawn setting: schedule, policy, medical care, self-tend, hostility response, allowed area, carried medicine, or what wardens do with a prisoner or slave; an animal's master, following, digging and foraging, and its species' auto-slaughter limits (named by any animal of it); clear forced apparel, so a pawn goes back to its apparel policy after a wear order; banish a free colonist on a map, or any member of a caravan; what is done with an entity on a holding platform; or who feeds a baby and with what. A pawn takes what the game's own tabs offer for it, so a guest takes medical care and a colonist in a mental break takes everything; a refusal names what can be set. allowedArea says whether the pawn respects it now.", "/v1/pawns/{pawnId}/assignments/{assignmentKind}", PawnAssignmentInput(), IdempotentDestructiveMutation(), Body("mapId", "assignments", "policyKind", "policyId", "care", "enabled", "mode", "areaId", "count", "medicineDefName", "interactionModeDefName", "ideoligionId", "masterId", "limits", "feederId", "foodDefName", "accept")),
                Put(ToolGroups.Administration, "set-pawn-assignments", "set_pawn_assignments", "Give one setting to many pawns at once, named by pawnIds or by a list_pawns filter, such as one allowed area for every colonist. Takes set_pawn_assignment's fields. The reply names who changed, and groups who was refused by reason; a refusal does not stop the rest.", "/v1/batch/pawn-assignments", PawnAssignmentsInput(), IdempotentDestructiveMutation(), Body("mapId", "pawnIds", "filter", "assignmentKind", "assignments", "policyKind", "policyId", "care", "enabled", "mode", "areaId", "count", "medicineDefName", "interactionModeDefName", "ideoligionId", "masterId", "limits", "feederId", "foodDefName", "accept", "requestId")),
                Put(ToolGroups.Orders, "designate-animal", "designate_animal", "Mark one animal to be hunted, tamed, slaughtered or released to the wild, or clear its mark. Wild people can be tamed or hunted, as with the game's designators. warning says when the animal is bonded to someone. Sterilizing is an operation: set_operation with recipe Sterilize.", "/v1/animals/{pawnId}/designation", DesignateAnimalInput(), IdempotentDestructiveMutation(), Body("mapId", "action", "accept")),
                Put(ToolGroups.Administration, "set-animal-training", "set_animal_training", "Set desired training flags for one colony animal by TrainableDef defName.", "/v1/animals/{pawnId}/training", RequiredWithMap(Prop("pawnId", Str("Colony animal pawn ThingID or load id.")), Prop("assignments", TrainingAssignments())), IdempotentMutation(), Body("mapId", "assignments")),
                Put(ToolGroups.Administration, "set-research-current", "set_research_project", "Set the current research project by ResearchProjectDef defName. Returns blockers that would stop it progressing, such as a missing research bench.", "/v1/research/current", RequiredOnly(Prop("projectDefName", Str("ResearchProjectDef defName."))), IdempotentMutation(), Body("projectDefName")),
                Put(ToolGroups.Administration, "set-work-priorities", "set_work_priorities", "Set several Work-tab priorities in one call (up to 100 entries of pawnId, workType and priority 0-4), each checked as set_pawn_work_priority does. Each entry is applied, alreadySatisfied, or rejected with the reason; a rejection does not stop the rest.", "/v1/batch/work-priorities", WorkPrioritiesInput(), IdempotentMutation(), Body("mapId", "entries", "requestId")),
                Post(ToolGroups.PawnControl, "order-pawns", "order_pawns", "Give up to 20 order_pawn orders in one call, in order, each with order_pawn's checks and result. A refused entry does not stop the rest: refusals names the refused pawns and the game's reason, one row per reason, with orders giving their places in the list. waiting counts orders not given yet, whose result has a question in dialogs for answer_dialog. warnings names the orders that go within reach of hostiles. An item claimed by an earlier equip or wear entry is refused for later ones, so two pawns are never sent for the same item.", "/v1/batch/pawn-orders", OrderPawnsInput(), Mutation(false, true), Body("mapId", "orders", "requestId")),
                Put(ToolGroups.Orders, "designate", "designate", "Order things by thingIds or by cell rectangles, optionally of one defName: forbid, unforbid, haul, cut, harvest, chopWood, mine, deconstruct, uninstall (pack a building up to move or sell), or cancel. Uses the game's checks; each target is applied, alreadySatisfied, or rejected with the reason. haul marks things not hauled automatically; cut leaves grown trees, which chopWood fells; harvest takes ripe crops and wild plants. Unexplored cells are never mined. kind also takes any other order the Architect menu or a selected thing offers, a mod's included, by the names search_defs lists with architect. RemoveFloor takes up a laid floor; cancel takes back a planned one, and place_floor over an old floor replaces it by itself. warnings says when taking something down cuts power to other buildings. Acts on the map shown in game.", "/v1/designations", DesignateInput(), Mutation(true, true), Body("mapId", "kind", "thingIds", "rects", "defName", "color")),
                Post(ToolGroups.Orders, "smooth-walls", "smooth_walls", "Smooth natural rock walls in rectangles with the game's Smooth Walls order. Preview or submit. Construct mixed-material walls using place_blueprint.", "/v1/walls/smooth", SurfaceInput(false), IdempotentMutation(), Body("mapId", "rects", "preview", "verdicts", "requestId")),
                Post(ToolGroups.Orders, "build-roof", "build_roof", "Preview or designate a Build Roof area with completed or queued structural supports. Colonists perform the roofing. Use get_map_view with the roof layer to check completion. set_area takes a roof off again (areaId noRoof, add) or stops the roofing (areaId buildRoof, remove).", "/v1/roof/build", SurfaceInput(false), IdempotentMutation(), Body("mapId", "rects", "preview", "verdicts", "requestId")),
                Post(ToolGroups.Orders, "place-floor", "place_floor", "Lay floors, build bridges, smooth natural stone, or mix finishes in a single request using sections. Reports new cells, existing floors or plans, and refusals.", "/v1/floors", SurfaceInput(true), IdempotentMutation(), Body("mapId", "def", "smooth", "rects", "sections", "preview", "verdicts", "requestId")),
                Post(ToolGroups.Orders, "place-blueprint", "place_blueprint", "Preview or place up to 50 entries (individual buildings, straight lines or rectangular perimeters), up to 256 expanded placements, with the game's build tool, so research and placement rules apply. A placement with thingId instead of def installs a packed building or moves a standing one in one order, keeping its quality. Each is applied, alreadySatisfied (with what is there: blueprint, frame, or built), or rejected with the reason; blockers lists missing materials or builders, and warnings flags a cooler with a blocked side, a powered building that will get no power, a plan that shuts a room, bed, person or stockpile in, and a move that cuts power where the building stands now (cutsPower). designate cancel on the returned id takes an order back. check_placement finds spots. Acts on the map shown in game.", "/v1/blueprints", PlaceBlueprintInput(), IdempotentMutation(), Body("mapId", "placements", "preview", "verdicts", "effects", "stages", "requestId")),
                Put(ToolGroups.Administration, "set-zone", "set_zone", "Create (kind and add, with requestId), grow, shrink, rename, or delete (by zoneId) a stockpile or growing zone. Cells are checked as the game's zone tools do; rejected cells are listed with reasons. A zone grows only into touching cells and keeps its connected part after removals. set_storage changes what a stockpile takes. kind plan draws planning marks instead, which order nothing; change or delete one by its id from list_zones include plans. Marks that don't touch are plans of their own, listed in alsoCreated. Acts on the map shown in game.", "/v1/zones", SetZoneInput(), Mutation(false, true), Body("mapId", "zoneId", "kind", "add", "remove", "delete", "label", "color", "requestId")),
                Put(ToolGroups.Administration, "set-storage", "set_storage", "Set a stockpile's or storage building's priority and what it accepts. allow and disallow take category or thing names (such as FoodMeals or MealSimple), after allowAll or disallowAll; each entry is applied, alreadySatisfied, or rejected. Special filters (such as AllowRotten) change only when named; specialFiltersOff lists those still refusing part of an allowed entry, and fixedSpecialFiltersOff those the building refuses whatever its settings. accepts summarises the result as list_zones does.", "/v1/storage", SetStorageInput(), IdempotentMutation(), Body("mapId", "zoneId", "buildingId", "priority", "allowAll", "disallowAll", "allow", "disallow")),
                Put(ToolGroups.Administration, "set-growing-zone", "set_growing_zone", "Set a growing zone's crop (one the game's crop menu offers) and whether to sow it and cut other plants. Returns its growing state: sowableCells, sown, harvestable, averageGrowth, notGrowing with reasons (resting is the normal night rest, about 19:00 to 6:00; tooDark; temperature; other), and blockers such as noPlantableCells, outOfSeason, or noGrower.", "/v1/growing", SetGrowingZoneInput(), IdempotentMutation(), Body("mapId", "zoneId", "plant", "allowSow", "allowCut")),
                Put(ToolGroups.Administration, "set-area", "set_area", "Paint rectangles into or out of an area: Home, the roof areas, where to clear snow or pollution, or an allowed area. Rename or delete an allowed area, or create one by leaving out areaId (with requestId). noRoof takes roofs off and keeps the place open, also against the automatic roofing of new rooms, so take the cells out again afterwards if a roof is wanted later. A cell added to noRoof leaves buildRoof, and the reverse (takenFrom).", "/v1/areas", SetAreaInput(), Mutation(false, true), Body("mapId", "areaId", "label", "add", "remove", "delete", "requestId")),
                Post(ToolGroups.PawnControl, "order-pawn", "order_pawn", "Order one player pawn with the game's right-click checks: equip or wear (targetId of an item), move to x and z (to a standable cell nearby, given as destination), attack (targetId; falls back to the game's melee option inside minimum firing range), rescue a downed pawn, or tend a pawn. move, attack, and tend need a drafted pawn. The order replaces the current job; equip and wear can queue behind it instead, like shift-click. waitsBehind means the order could not start: it names the job in the way and why. Returns jobIssued, alreadySatisfied, rejected with the game's reason, or awaitingInput when the game asks to confirm, with the question in dialogs for answer_dialog. warnings says when the order ends or passes within reach of a hostile turret, mortar, shooter or sleeper, or close enough to wake one, with distances and ranges; the order is still given. Acts on the map shown in game.", "/v1/pawns/{pawnId}/orders", OrderPawnInput(), Mutation(true, true), Body("mapId", "order", "targetId", "x", "z", "queue", "requestId")),
                Put(ToolGroups.Time, "set-game-speed", "set_game_speed", "Pause the game or set its speed. Also ends any running advance_time.", "/v1/time/speed", RequiredOnly(Prop("speed", EnumString("Game speed. Ultrafast needs development mode.", "Paused", "Normal", "Fast", "Superfast", "Ultrafast"))), IdempotentMutation(), Body("speed")),
                Post(ToolGroups.Time, "advance-time", "advance_time", "Run up to 24 in-game hours or set untilStopped and omit hours to keep playing until a watcher stops time. Use digest for a compact turn reply. It pauses on a stopOn condition, and reports what happened and why it ended. One run at a time; a requestId retry returns the existing run (the last 32 are kept). waitSeconds waits for the result; otherwise follow with get_advance. A window that pauses the game, such as research completion or a mod prompt, ends the run and reports blockedBy; answer it with answer_dialog (or let the player) before the next run. Cancelling the call does not stop the run; set_game_speed does.", "/v1/time/advance", AdvanceTimeInput(), Mutation(false, false), Body("hours", "untilStopped", "digest", "speed", "stopOn", "watch", "requestId"), "waitSeconds"),
                Get(ToolGroups.Observe, "get-advance", "get_advance", "The game's tick and speed, and an advance_time run (the latest, or runId): its status, what happened, and why it ended. waitSeconds waits for it to end. digest returns the 2 KiB turn read for that run instead.", "/v1/time/advance", InputWithOptionalMap(false, new string[0], Prop("runId", J(F("type", "integer"), F("minimum", 1), F("description", "Run id returned by advance_time. Defaults to the most recent run."))), Prop("waitSeconds", WaitSeconds()), Prop("digest", J(F("type", "boolean"), F("description", "Return the bounded turn digest for this run. data.advance keeps the run's end reason, endTick and blockedAtStop; blockedBy and blockingDetails describe the game at the reply's tick. If blockingDetails is omitted for size, read get_game_context.")))), "runId", "waitSeconds", "digest"),
                Get(ToolGroups.Observe, "get-operation", "get_operation", "An operation by operationId (a save, load, world generation, site search, and so on): its state (queued, running, awaitingConfirmation, succeeded, failed, unverified, declined, cancelled, revoked, or interruptedByChange), step, the game's pending question, and result. Works while RimWorld loads and across game changes. Running operations and the last 32 finished are kept, and requestIds of the last 1,000 requests. waitSeconds waits for it to finish.", "/v1/operations/{operationId}", InputWithOptionalMap(false, new[] { "operationId" }, Prop("operationId", Str("Operation id returned by the tool that started it.")), Prop("waitSeconds", OperationWaitSeconds())), "waitSeconds"),
                PostAnyGame(ToolGroups.Observe, "cancel-operation", "cancel_operation", "Stop an operation at its next safe step, keeping what it did; an uninterruptible step such as loading finishes first. Needs the tool that started it to be on. Works while RimWorld loads.", "/v1/operations/{operationId}/cancel", RequiredOnly(Prop("operationId", Str("Operation id returned by the tool that started it."))), IdempotentMutation(), Body()),
                Get(ToolGroups.Observe, "list-saves", "list_saves", "Save files, newest first: name, time, size, game version, whether its mods match the running ones, and commitment mode. loadedColony says whether the loaded colony is in commitment mode. Works at the main menu.", "/v1/saves", PagedInput()),
                Post(ToolGroups.GameSetup, "save-game", "save_game", "Save the colony under a name (an operation; see get_operation). It succeeds only when verified, since the game hides its own save errors: the file is complete and nothing was logged as an error while saving. failed or unverified means don't rely on it. overwrite replaces an existing save. Not in commitment mode." + OperationRetries, "/v1/saves", SaveGameInput(), Mutation(false, true), Body("name", "overwrite", "requestId"), "waitSeconds"),
                Post(ToolGroups.GameSetup, "load-game", "load_game", "Load a save (an operation; see get_operation). With a colony loaded, give saveFirst (a save name) or discardUnsaved: true; saving first pauses and holds the game until it is replaced, and a failed save stops the load. If the save's version or mods differ, the game asks first and the operation waits (awaitingConfirmation), for the player or, with unattended setup, answer_confirmation: accept loads it anyway. Not while a commitment-mode game is loaded." + OperationRetries, "/v1/session/load", ReplaceInput(true), Mutation(false, true), Body("name", "saveFirst", "discardUnsaved", "overwrite", "requestId"), "waitSeconds"),
                Post(ToolGroups.GameSetup, "leave-game", "leave_game", "Return to the main menu (an operation; see get_operation). Give saveFirst (a save name) or discardUnsaved: true; saving first pauses and leaves in the same moment, and a failed save stops it. Commitment-mode games save to their own slot, as in game, and take neither." + OperationRetries, "/v1/session/leave", ReplaceInput(false), Mutation(false, true), Body("saveFirst", "discardUnsaved", "overwrite", "requestId"), "waitSeconds"),
                Get(ToolGroups.Observe, "preview-scenario", "preview_scenario", "Read a scenario's starting pawn counts, declared supplies, animals and setup support before opening new-game setup. Works at the main menu or with a colony loaded.", "/v1/setup/scenario-preview", Required(Prop("scenario", Str("Scenario name from list_scenarios.")), Prop("category", Str("Category from list_scenarios, to disambiguate names."))), "scenario", "category"),
                Get(ToolGroups.Observe, "list-scenarios", "list_scenarios", "Scenarios for a new game, as the scenario screen lists them, and whether RimMCP can set each up (supported); manualScreens lists screens to finish in game. Works at the main menu.", "/v1/setup/scenarios", PagedInput()),
                Get(ToolGroups.Observe, "get-setup", "get_setup", "The new game being set up: its screen (stage), revision, choices, and options. Setup commands take this revision as expectedRevision and are refused if anyone, such as the player, changed the setup since (lastChangeExternal); handoff says when to finish a screen in game. At the customIdeoligion stage it shows the ideoligion, each precept's id and box options, the meme catalog, and blocksNext.", "/v1/setup", ObjectSchema(J(F("include", J(F("type", "array"), F("items", J(F("type", "string"), F("enum", A("preceptOptions")))), F("description", "preceptOptions adds every option the custom ideoligion screen's Add buttons offer, allowed or with the reason.")))))),
                PostAnyGame(ToolGroups.Observe, "find-starting-sites", "find_starting_sites", "Search the world for settleable starting tiles (an operation; see get_operation), longest growing period first, by biome, hilliness, river, road, coast, temperature, rainfall, growing days, and distance to other factions' settlements, optionally leaving out tiles that would cost goodwill. Each site names its nearest counted settlement and any it encroaches on. Needs the starting site screen." + OperationRetries, "/v1/setup/sites/search", SiteSearchInput(), ReadOnly(), Body("biomes", "hilliness", "river", "road", "coastal", "minTemperature", "maxTemperature", "minRainfall", "maxRainfall", "minGrowingDays", "minSettlementDistance", "maxSettlementDistance", "settlementRelations", "avoidEncroaching", "limit", "requestId"), "waitSeconds"),
                Post(ToolGroups.GameSetup, "start-setup", "start_setup", "Start setting up a new game from a scenario (an operation; see get_operation), opening the game's setup screens as New colony does. With a colony loaded, give saveFirst or discardUnsaved, as for leave_game. Then: set_setup_storyteller, generate_world, choose_starting_site, set_setup_ideoligion (Ideology), set_starting_pawns, and start_game." + OperationRetries, "/v1/setup", StartSetupInput(), Mutation(false, true), Body("scenario", "category", "saveFirst", "discardUnsaved", "overwrite", "requestId"), "waitSeconds"),
                PostAnyGame(ToolGroups.GameSetup, "cancel-setup", "cancel_setup", "Abandon the new game being set up, dropping its world and colonists, and return to the main menu (an operation; see get_operation)." + OperationRetries, "/v1/setup/cancel", ObjectSchema(J(F("requestId", RequestIdProperty()), F("waitSeconds", OperationWaitSeconds()))), Mutation(false, true), Body("requestId"), "waitSeconds"),
                PostAnyGame(ToolGroups.GameSetup, "setup-back", "setup_back", "Go back one setup screen, as its Back button does. Choices made on later screens may be lost, as in game.", "/v1/setup/back", RevisionInput(), Mutation(false, false), Body("expectedRevision")),
                PostAnyGame(ToolGroups.GameSetup, "set-setup-storyteller", "set_setup_storyteller", "Choose the storyteller, difficulty, and commitment mode, then go on to the world screen. For the custom difficulty, custom sets the panel's controls: base is the preset to start from (default: the current custom values, or Rough), and settings sets controls by name, within their own ranges and steps, as get_setup lists them.", "/v1/setup/storyteller", StorytellerSetupInput(), Mutation(false, false), Body("storyteller", "difficulty", "commitmentMode", "custom", "expectedRevision")),
                PostAnyGame(ToolGroups.GameSetup, "generate-world", "generate_world", "Set the world screen's options and generate the world (an operation; see get_operation), ending at the starting site screen. Options left out keep their values. Other requests wait while it generates." + OperationRetries, "/v1/setup/world", WorldSetupInput(), Mutation(false, false), Body("seed", "coverage", "rainfall", "temperature", "population", "landmarkDensity", "pollution", "expectedRevision", "requestId"), "waitSeconds"),
                PostAnyGame(ToolGroups.GameSetup, "choose-starting-site", "choose_starting_site", "Choose the starting tile, and optionally map size and season, then go on (an operation; see get_operation). The game's checks apply; settling near another faction makes the game ask (awaitingConfirmation), for the player or, with unattended setup, answer_confirmation." + OperationRetries, "/v1/setup/site", SiteSetupInput(), Mutation(false, false), Body("tileId", "mapSize", "startingSeason", "expectedRevision", "requestId"), "waitSeconds"),
                PostAnyGame(ToolGroups.GameSetup, "set-setup-ideoligion", "set_setup_ideoligion", "Choose the ideoligion (Ideology). classic and preset (with an optional structure meme) go on to the next screen; saved loads a file (an operation, since the game may ask about its version or mods); customFixed and customFluid create one from structure and memes under the meme dialogs' rules (one structure; 1 to 4 memes, exactly 1 if fluid; none excluding another), for edit_setup_ideoligion to change.", "/v1/setup/ideoligion", IdeoligionSetupInput(), Mutation(false, false), Body("mode", "preset", "structure", "memes", "file", "expectedRevision", "requestId"), "waitSeconds"),
                PostAnyGame(ToolGroups.GameSetup, "edit-setup-ideoligion", "edit_setup_ideoligion", "Edit the custom ideoligion with the screen's rules. Parts apply in order, each applied, alreadySatisfied, or rejected with the game's reason: randomize; structure and memes (precepts, styles, and description then regenerate, so give memes first; a rejection stops the rest); culture; styles; precepts (add an option an Add button offers, or by id replaceWith, regenerate, rename, or remove, as its box allows; new ids carry through the request); names. done runs the screen's Next. Refused while a dialog is open. With no ideoligion yet, structure and memes create one.", "/v1/setup/ideoligion/edit", EditIdeoligionInput(), Mutation(false, true), Body("randomize", "structure", "memes", "culture", "styles", "precepts", "name", "adjective", "memberName", "done", "expectedRevision")),
                PostAnyGame(ToolGroups.GameSetup, "set-starting-pawns", "set_starting_pawns", "Arrange, reroll, and rename starting colonists (an operation; see get_operation), in order: order (as dragging does; the first startingCount start), preferences (age and xenotype with Biotech, rerolling the slot), rerolls (Randomize until a colonist meets its criteria or maxAttempts runs out), then names. Slots refer to the new order. The result says what matched and what is missing, with the roster. Stops if anyone else changes the setup." + OperationRetries, "/v1/setup/pawns", PawnsSetupInput(), Mutation(false, true), Body("order", "preferences", "rerolls", "names", "expectedRevision", "requestId"), "waitSeconds"),
                PostAnyGame(ToolGroups.GameSetup, "start-game", "start_game", "Start the colony from the last setup screen (an operation; see get_operation); the result has the new loadId. The player approves this exact setup in game first (awaitingConfirmation) unless unattended setup is on, and a change while asking withdraws it. The game also asks if no colonist can do a required job." + OperationRetries, "/v1/setup/start", RevisionInput(true), Mutation(false, false), Body("expectedRevision", "requestId"), "waitSeconds"),
                PostAnyGame(ToolGroups.GameSetup, "answer-confirmation", "answer_confirmation", "Answer the game's question during an operation, by confirmationId from get_operation, such as settling near a faction or loading a save made with other mods. Only with unattended setup on; otherwise the player answers in game. Refused once the question is stale.", "/v1/operations/{operationId}/answer", AnswerInput(), Mutation(false, false), Body("confirmationId", "accept")),
                Get(ToolGroups.Observe, "preview-fight", "preview_fight", "Plan a fight on the shown map. For each colonist (pawnIds; default the drafted ones, else every core colonist able to fight now, not downed or in a mental state): weapon with range, minRange, warmupSec, cooldownSec and melee, and outrangedBy (targets whose weapon reaches farther). from lists the pawn's own cell (here: true) and each candidate cell, with canHit and one shot per target: distance and hitPercent (the game's estimate, with cover, light, weather and smoke), smoke: true when blind smoke is on the line, or reason: outOfRange, tooClose (inside minRange), noLineOfSight (blockedBy names the first wall or thing on the straight line, with x and z; leaning around it was tried too), apparelBlocks (a shield belt), noWeapon (unarmed and not adjacent) or incapable. A colonist without a ranged weapon has melee: the chance that a blow lands on each target, after its dodge, once they are adjacent. targets (default the visible hostiles still standing, nearest first) gives each one's position, weapon and range, and outranges (colonists it outreaches). Changes nothing.", "/v1/fight/preview", FightInput(), "pawnIds", "cells", "targetIds"),
                Get(ToolGroups.Observe, "preview-fire", "preview_fire", "Plan the answer to a fire on a map: its worst stage (inside the base, atBase within 10 cells of a colony building or in the home area, near within 35, far), fires, firesToFight (atBase or inside) and change over the last hours. burningRooms gives each room on fire with its temperature and people, to get out first. homeArea counts the fires to fight that lie outside the home area, where colonists leave them alone, and add has the patches to give set_area (areaId home, add) so they are fought. firefighters lists who is ready, nearest first, with now for those already fighting (or on their way) or asleep, and who is notReady with why: downed, mentalBreak, drafted, inCeremony (a ritual holds them until it ends), firefightingOff, bedRest or allowedArea; those who never can are left out. To send one out by hand, use list_pawn_actions on a burning cell. rain says whether it falls, and whether the fire is big enough that the game makes it likely. include=[\"firebreak\"] adds the wild plants within 3 cells of the base on the side facing the fire, healroot and berries left out: ids for designate, kind cut and kind chopWood. Changes nothing.", "/v1/fire/preview", Input(MapId(), Include("firebreak"))),
                RouteOnly("tools", "GET", "/v1/tools"),
                RouteOnly("access", "GET", "/v1/access"),
                RouteOnly("agent-log", "GET", "/v1/agent-log"),
                Post(ToolGroups.Diagnostics, "spawn-test-incident", "spawn_test_incident", "Test fixtures only: fire an incident now with the game's own worker, forced, on a map: orbitalTrader (optional traderKind), traderCaravan (optional traderKind), raid or kidnapRaid (optional points), fire (at x and z, or a random home-area cell), solarFlare, wandererJoin (a joiner's choice letter, for the choiceLetter stop), incident (any IncidentDef by incidentDef, such as MechCluster, on the map or on caravanId, with optional points), mentalBreak (pawnId, optional stateDef) or wound (pawnId: bleeding cuts). Other kinds put in what a check needs: thing (def, optional stuff, count and cell: a finished, fueled building of the colony's, or a stack), pawn (a PawnKindDef as def, optional age and cell: the colony's own), quest (a QuestScriptDef as def, optional count as points), birthday (pawnId), favor (pawnId, count of honor), need (pawnId, a NeedDef as def, count as percent), hediff (pawnId, a HediffDef as def, optional severity as count, in percent) or title (pawnId, a RoyalTitleDef as def). Needs development mode and the Test incidents setting, off by default. Returns whether it fired, its letterIds, and for orbitalTrader the traderId for preview_trade.", "/v1/debug/incident", SpawnTestIncidentInput(), Mutation(false, true), Body("mapId", "kind", "traderKind", "points", "x", "z", "incidentDef", "caravanId", "pawnId", "stateDef", "def", "stuff", "count", "age", "requestId")),
                Get(ToolGroups.Observe, "preview-trade", "preview_trade", "Preview trading with a ship in orbit (needs a powered comms console and orbital trade beacon), a trader pawn on the map, a settlement a colony caravan is visiting, or whoever an open trade window is with, such as a caravan met on the road. Without traderId, lists the traders and what blocks each. With it: the negotiator (the best by trade price improvement unless negotiatorId is given), colony and trader silver (for a trader that pays royal favor, royalFavor with who gets it), and each tradeable's id, def, counts on each side, and buy and sell price each. With gift true it lists who can take a gift instead, including a hostile settlement a caravan waits at, and with traderId the faction's goodwill and what the colony can give, with the value of each. Opens no window; use commit_trade to trade or give.", "/v1/trade", TradePreviewInput(), "traderId", "negotiatorId", "query", "gift"),
                Post(ToolGroups.Orders, "drop-caravan-cargo", "drop_caravan_cargo", "Drop cargo from a caravan on the world map to lighten it. The game DESTROYS what is dropped: it cannot be picked up again. Each line names goods (def or id from list_caravans with include inventory) and how many. Without destroy true nothing is dropped, and the refusal says what would be lost and the load after. Answers the load and speed before and after. Items only: people and animals stay. Use requestId for safe retries.", "/v1/caravans/{id}/drop", DropCargoInput(), Mutation(true, true), Body("lines", "destroy", "requestId")),
                Post(ToolGroups.Orders, "order-caravan", "order_caravan", "Give a caravan on the world map one of its other orders. pause rests it where it is and resume goes on; stop ends its route. merge joins caravanIds, on the same tile, into one caravan. split sends pawnIds off as a new caravan with the cargo in lines; each side needs a standing colonist. press presses one of its buttons, such as handing over goods a settlement asked for or refueling its shuttle; one that asks where, such as a royal shuttle, takes aimTile or aimWorldObjectId. equip gives thing, from the cargo or another member, to pawnId, and what it replaces goes to the cargo; unequip puts thing in the cargo. To banish a member, use set_pawn_assignment. If the game asks first, as it does then, dialogs has the question for answer_dialog. Use requestId for safe retries.", "/v1/caravans/{id}/order", OrderCaravanInput(), Mutation(false, true), Aimed("action", "button", "caravanIds", "pawnIds", "pawnId", "thing", "accept", "lines", "requestId")),
                Post(ToolGroups.Orders, "commit-trade", "commit_trade", "Trade with a trader from preview_trade, at once and without the trade window: each line names a thing (def or id from preview_trade) and a count, positive to buy, negative to sell. Every line is checked as the window would, then refused unless both sides can pay. Answers what changed hands, silver before and after, and where goods land (drop pods by the beacons for a ship). If the trade window is open with that trader, the deal closes it, and blockingDetails gives any question still holding the clock. A trader that pays royal favor (honor) buys only: the favor goes to the negotiator for good, so negotiatorId is required, and it is rounded down. With gift true the lines are given away for goodwill, and answers goodwill before and after: about 1 goodwill for each 40 silver of value at 0 goodwill or less, falling to a quarter of that at 75 and above. A gift too small to earn 1 goodwill is refused. Use requestId for safe retries.", "/v1/trade", TradeCommitInput(), Mutation(false, true), Body("mapId", "traderId", "negotiatorId", "lines", "gift", "requestId")),
                Get(ToolGroups.Observe, "history", "get_history", "The History tab: this map's colony wealth (items, buildings, colonists and animals) and the colony's counts of major threats, raids, damage and deaths. include=[\"graphs\"] adds each graph's curves (wealth, population, mood) as up to " + HistoryShape.MaxPoints + " [day, value] points, and \"milestones\" the events marked along them; days keeps both to the last so many days.", "/v1/history", Input(MapId(), Include("graphs", "milestones"), Prop("days", Int("Days back to cover; the tab offers 30, 100 and 300. Defaults to the whole game.", 1, HistoryShape.MaxDays))), "days"),
                Post(ToolGroups.Presentation, "play-tour", "play_tour", "Show viewers a list of places one after another and return at once: each shot takes what focus_camera takes, a hold in seconds once the camera is there, and an optional caption. A pawn or caravan is followed while it is held; a target gone by its turn is passed over. The tour stops the moment the player pans, zooms or changes the view, and when focus_camera or follow_camera is called; stop=true ends it. With neither shots nor stop, or in get_screen's tour, read which shot is on, the seconds left, or how the last tour ended. New shots replace a tour going on.", "/v1/camera/tour", PlayTourInput(), IdempotentMutation(), Body("shots", "stop")),
                Get(ToolGroups.Observe, "dialog", "get_dialog", "Read one open dialog again by interactionId, whole: for one of kind window, every line it shows, scrolled-out rows included, a page at a time. options has the buttons that stand alone, and each of fields is a line with its text and controls: a button has just id and text; others a kind (radio or tab with on, tick with value on or off, text, slider with min and max, range as low~high). search keeps the lines that mention a word. unread says why the window could not be read.", "/v1/interactions/{interactionId}",
                    Required(Prop("interactionId", Str("The dialog's interactionId.")), Prop("search", Str("Only lines whose text, controls or values contain this.")), Limit(), Cursor()), "search"),
                Post(ToolGroups.Administration, "open-window", "open_window", "Open one of the game's own windows and get it as a dialog of kind window. tab opens a main tab by name (Work, Assign, Animals, Quests, Ideos, a mod's own), whose buttons lead to policies, auto-slaughter, medical defaults, reward preferences or reforming an ideoligion. thingId, zoneId, worldObjectId or tile with inspect opens an inspect tab the game shows for it, a mod's included: character renames a colonist or renounces a title, gear takes off or drops things, and others set a pen's animals and auto-cut or a fishing zone, empty a pod, bookcase or gene bank, or show a caravan's needs or a tile's terrain. thingId with card opens its information card, whose Permits tab spends a colonist's royal permit points. mechanitorId with group opens that control group's recharge settings. Read more with get_dialog, press with answer_dialog, and close it with cancel when done, which gives the player's selection back. betterTool names a tool that does what the tab does more directly. It shows on the player's screen and never moves their camera, so it is refused while they have a tab open, and an inspect tab opens only for what is on the map or world view shown; focus_camera goes there. Every tool for running the colony must be on, because these reach them all. The architect, inspect and menu main tabs stay the player's.", "/v1/windows", OpenWindowInput(), Mutation(false, false), Body("tab", "mechanitorId", "group", "thingId", "card", "rename", "zoneId", "worldObjectId", "tile", "inspect", "requestId"))
            };
        }

        // How long an operation's requestId is remembered: OperationRunner.MaxRequestRecords.
        private const string OperationRetries = " A requestId retry returns the original operation.";

        // An operation outlives the game it started in, so acting on it does not depend on which game
        // is loaded: no expectedLoadId.
        // Setup commands, likewise, act on the setup at a revision rather than on a loaded game.
        private static ToolSpec PostAnyGame(string group, string handlerId, string name, string description, string pathTemplate, Dictionary<string, object> inputSchema, Dictionary<string, object> annotations, string[] bodyKeys, params string[] queryKeys)
        {
            return new ToolSpec(handlerId, group, name, description, "POST", pathTemplate, queryKeys, bodyKeys, WithReplyLimit(inputSchema), annotations, true);
        }

        private static Dictionary<string, object> RequestIdProperty()
        {
            return J(F("type", "string"), F("maxLength", RequestIdShape.MaxLength), F("description", "Optional id for safe retries."));
        }

        private static Dictionary<string, object> ExpectedRevision()
        {
            return J(F("type", "integer"), F("minimum", 0), F("description", "get_setup's revision; refused if the setup changed since."));
        }

        private static Dictionary<string, object> StrArray(string description)
        {
            return J(F("type", "array"), F("items", J(F("type", "string"))), F("maxItems", 50), F("description", description));
        }

        private static Dictionary<string, object> FightInput()
        {
            return Input(MapId(), Cursor(),
                Prop("pawnIds", StringItems("Colonist ThingID or load id. Defaults to the drafted colonists, else every core colonist able to fight now, not downed or in a mental state.", FightPlanShape.MaxPawns)),
                Prop("cells", StringItems("Candidate cell as x:z, such as 120:85, to check besides where each pawn stands.", FightPlanShape.MaxCells)),
                Prop("targetIds", StringItems("Target ThingID or load id. Defaults to the " + FightPlanShape.DefaultTargets + " nearest visible hostiles still standing.", FightPlanShape.MaxTargets)));
        }

        private static Dictionary<string, object> SetOperationInput()
        {
            return InputWithOptionalMap(true, OperationKeys,
                Prop("pawnId", Str("The patient's ThingID or load id.")),
                Prop("action", EnumString("What to do.", "add", "remove", "move", "suspend", "resume")),
                Prop("recipe", Str("add: the recipe from an offered row.")),
                Prop("part", Int("add: the body part number from the offered row's parts. Leave out when the row has none.", 0, OperationShape.MaxPart)),
                Prop("id", Str("remove, move, suspend, resume: the id from a booked row.")),
                Prop("position", Int("move: the new place in the order, from 1.", 1, OperationShape.MaxBooked)),
                Prop("preview", Bool("add: only report the warnings and the best doctor.")),
                Prop("accept", Bool("add: go ahead although a warning has needsAccept.")),
                Prop("requestId", SafeRetry()));
        }

        private static Dictionary<string, object> SetMechGroupInput()
        {
            return InputWithOptionalMap(true, MechGroupKeys,
                Prop("mechanitorId", Str("The mechanitor's ThingID or load id.")),
                Prop("group", Int("The group's number from list_mech_groups, from 1.", 1, MechGroupShape.MaxGroups)),
                Prop("workMode", Str("MechWorkModeDef name from list_mech_groups, such as Work, Escort, Recharge or SelfShutdown.")),
                Prop("mechIds", StringItems("ThingID or load id of a mech this mechanitor oversees.", MechGroupShape.MaxMechs)));
        }

        private static Dictionary<string, object> StringItems(string itemDescription, int maxItems)
        {
            return J(F("type", "array"), F("items", J(F("type", "string"), F("description", itemDescription))), F("maxItems", maxItems));
        }

        private static Dictionary<string, object> OpenWindowInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["tab"] = Str("The main tab's name, such as Animals. An unknown name is refused with the list.");
            props["mechanitorId"] = Str("Instead of tab: the mechanitor whose control group's recharge settings to open.");
            props["group"] = Int("With mechanitorId: the group's number from list_mech_groups, from 1.", 1, MechGroupShape.MaxGroups);
            props["thingId"] = Str("Instead of tab: a thing or pawn, with inspect, card or rename. The card also opens for a colony member in a caravan.");
            props["card"] = Bool("With thingId: open its information card.");
            props["rename"] = Bool("With thingId: open the window that renames a mech, an animal, a pen, a shelf or storage group, or a gravship; answer_dialog takes the names.");
            props["zoneId"] = Str("Instead of tab: a zone from list_zones, with inspect.");
            props["worldObjectId"] = Int("Instead of tab: a caravan or other world object from list_caravans or list_world, with inspect, while the world view is on the screen.", 0, int.MaxValue);
            props["tile"] = Str("Instead of tab: a world tile's id, with inspect, such as terrain, while the world view is on the screen.");
            props["inspect"] = Str("The inspect tab by name or by the label on it, such as gear, character or fishing. Left out or unknown, the refusal lists those the game shows.");
            props["requestId"] = SafeRetry();
            return ObjectSchema(props);
        }

        private static Dictionary<string, object> RevisionInput(bool operation = false)
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["expectedRevision"] = ExpectedRevision();
            if (operation)
            {
                props["requestId"] = RequestIdProperty();
                props["waitSeconds"] = OperationWaitSeconds();
            }
            return ObjectSchema(props, "expectedRevision");
        }

        private static Dictionary<string, object> StartSetupInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["scenario"] = Str("Scenario name, as list_scenarios shows it, such as Crashlanded.");
            props["category"] = Str("The scenario's category from list_scenarios, such as FromDef for a built-in one or CustomLocal for the player's own. Needed only when two share a name.");
            props["saveFirst"] = SaveName("When a colony is loaded: save it under this name first. Give this or discardUnsaved.");
            props["discardUnsaved"] = Bool("When a colony is loaded: drop any unsaved changes. Give this or saveFirst.");
            props["overwrite"] = Bool("Let saveFirst replace an existing save with that name.");
            props["requestId"] = RequestIdProperty();
            props["waitSeconds"] = OperationWaitSeconds();
            return ObjectSchema(props, "scenario");
        }

        private static Dictionary<string, object> StorytellerSetupInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["storyteller"] = Str("StorytellerDef name, such as Cassandra, Phoebe, or Randy.");
            props["difficulty"] = Str("DifficultyDef name: a preset, such as Peaceful, Easy, Medium, Rough, Hard, or Extreme, or the custom difficulty.");
            props["custom"] = J(
                F("type", "object"),
                F("description", "With the custom difficulty: the panel's settings."),
                F("properties", J(
                    F("base", Str("A preset to start from, as the panel's Reset menu does.")),
                    F("settings", J(
                        F("type", "array"),
                        F("maxItems", 80),
                        F("items", J(
                            F("type", "object"),
                            F("properties", J(
                                F("setting", Str("The setting's name, as get_setup lists it, such as threatScale or allowMortars.")),
                                F("value", J(F("type", "number"), F("description", "A slider's value, in its range and steps."))),
                                F("enabled", Bool("A checkbox, as the panel shows it.")))),
                            F("required", A("setting")),
                            F("additionalProperties", false))))))),
                F("additionalProperties", false));
            props["commitmentMode"] = Bool("true for commitment mode (one save, kept as you play), false to save and reload any time.");
            props["expectedRevision"] = ExpectedRevision();
            return ObjectSchema(props, "storyteller", "difficulty", "commitmentMode", "expectedRevision");
        }

        private static Dictionary<string, object> WorldSetupInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["seed"] = Str("World seed.");
            props["coverage"] = J(F("type", "integer"), F("enum", WorldShape.Coverages), F("description", "Percent of the planet to generate. 5 is a small, quick world with few settlements."));
            props["rainfall"] = Str("Overall rainfall, as get_setup lists the options, such as Normal.");
            props["temperature"] = Str("Overall temperature, as get_setup lists the options, such as Normal.");
            props["population"] = Str("Overall population, as get_setup lists the options, such as Normal.");
            props["landmarkDensity"] = Str("Landmark density (Odyssey), as get_setup lists the options.");
            props["pollution"] = J(F("type", "number"), F("minimum", 0), F("maximum", 100), F("description", "Percent of the world polluted (Biotech)."));
            props["expectedRevision"] = ExpectedRevision();
            props["requestId"] = RequestIdProperty();
            props["waitSeconds"] = OperationWaitSeconds();
            return ObjectSchema(props, "expectedRevision");
        }

        private static Dictionary<string, object> SiteSearchInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["biomes"] = StrArray("BiomeDef names to accept, such as TemperateForest or AridShrubland.");
            props["hilliness"] = StrArray("Hilliness to accept: Flat, SmallHills, LargeHills, or Mountainous.");
            props["river"] = Bool("true for tiles with a river, false for tiles without.");
            props["road"] = Bool("true for tiles with a road, false for tiles without.");
            props["coastal"] = Bool("true for coastal tiles, false for inland ones.");
            props["minTemperature"] = J(F("type", "number"), F("description", "Lowest yearly average temperature, in C."));
            props["maxTemperature"] = J(F("type", "number"), F("description", "Highest yearly average temperature, in C."));
            props["minRainfall"] = J(F("type", "number"), F("minimum", 0), F("description", "Least rainfall, in mm a year."));
            props["maxRainfall"] = J(F("type", "number"), F("minimum", 0), F("description", "Most rainfall, in mm a year."));
            props["minGrowingDays"] = Int("Shortest growing period, in days of the 60-day year (60 is year-round).", 0, 60);
            props["minSettlementDistance"] = J(F("type", "number"), F("minimum", 0), F("description", "Least distance, in world tiles, to the nearest counted settlement."));
            props["maxSettlementDistance"] = J(F("type", "number"), F("minimum", 0), F("description", "Most distance, in world tiles, to the nearest counted settlement; a site needs one within it."));
            props["settlementRelations"] = StrArray("Which settlements count for the distances, by their faction's relation to the player: Ally, Neutral, or Hostile. All, when left out.");
            props["avoidEncroaching"] = Bool("Leave out tiles near enough to a settlement that its faction would lose goodwill, as the game warns.");
            props["limit"] = Int("Most sites to return. Defaults to 10.", 1, 50);
            props["requestId"] = RequestIdProperty();
            props["waitSeconds"] = OperationWaitSeconds();
            return ObjectSchema(props);
        }

        private static Dictionary<string, object> SiteSetupInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["tileId"] = J(F("type", "integer"), F("minimum", 0), F("description", "Surface tile id, as find_starting_sites gives it."));
            props["mapSize"] = J(F("type", "integer"), F("enum", A(200, 225, 250, 275, 300, 325)), F("description", "Map size in cells along each side. Defaults to the screen's choice."));
            props["startingSeason"] = Str("Starting season: Spring, Summer, Fall, Winter, or Undefined for the game's choice.");
            props["expectedRevision"] = ExpectedRevision();
            props["requestId"] = RequestIdProperty();
            props["waitSeconds"] = OperationWaitSeconds();
            return ObjectSchema(props, "tileId", "expectedRevision");
        }

        private static Dictionary<string, object> IdeoligionSetupInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["mode"] = EnumString("classic plays without ideoligion mechanics; preset starts from a preset; saved loads a saved ideoligion; customFixed and customFluid create one from structure and memes.", "classic", "preset", "saved", "customFixed", "customFluid");
            props["preset"] = Str("With mode preset: the IdeoPresetDef name, as get_setup lists them.");
            props["structure"] = Str("With mode preset: a structure MemeDef name, as get_setup lists them; defaults to the preset's own, or a random one. With a custom mode: the structure meme, required.");
            props["memes"] = StrArray("With a custom mode: the normal MemeDef names, 1 to 4 (exactly 1 for customFluid).");
            props["file"] = Str("With mode saved: the saved ideoligion's file name, as get_setup lists them.");
            props["requestId"] = RequestIdProperty();
            props["waitSeconds"] = OperationWaitSeconds();
            props["expectedRevision"] = ExpectedRevision();
            return ObjectSchema(props, "mode", "expectedRevision");
        }

        private static Dictionary<string, object> EditIdeoligionInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["randomize"] = EnumString("Randomize all, or only the precepts, as the screen's buttons do; applied first.", "all", "precepts");
            props["structure"] = Str("The structure MemeDef name.");
            props["memes"] = StrArray("The normal MemeDef names, replacing the current ones: 1 to 4, or exactly 1 on a new fluid ideoligion.");
            props["culture"] = Str("CultureDef name, as get_setup lists them.");
            props["styles"] = StrArray("Up to three StyleCategoryDef names, the most dominant first, as get_setup lists them.");
            props["precepts"] = J(
                F("type", "array"),
                F("maxItems", IdeoligionEditShape.MaxPreceptEdits),
                F("description", "Precept edits, in order. Each does one thing."),
                F("items", J(
                    F("type", "object"),
                    F("properties", J(
                        F("add", J(
                            F("type", "object"),
                            F("description", "Add an option an Add button offers, as get_setup with include preceptOptions lists it."),
                            F("properties", J(
                                F("precept", Str("PreceptDef name.")),
                                F("pattern", Str("RitualPatternDef name, for a ritual listed with one.")),
                                F("thing", Str("ThingDef name, for a building, apparel, or other thing choice.")),
                                F("weapons", Str("WeaponClassPairDef name, for noble and despised weapons.")),
                                F("xenotype", Str("XenotypeDef name, for a preferred xenotype.")))),
                            F("required", A("precept")),
                            F("additionalProperties", false))),
                        F("id", J(F("type", "integer"), F("description", "An existing precept's id, from get_setup."))),
                        F("replaceWith", Str("With id: another PreceptDef for the precept's issue, from its replaceWith.")),
                        F("regenerate", Bool("With id: regenerate it, where its box offers that.")),
                        F("rename", Str("With id: a new name, up to 32 letters, digits, spaces, apostrophes, and hyphens.")),
                        F("remove", Bool("With id: remove it, where its box offers that.")))),
                    F("additionalProperties", false))));
            props["name"] = Str("The ideoligion's name, up to 40 letters, digits, spaces, apostrophes, and hyphens.");
            props["adjective"] = Str("Its adjective, likewise.");
            props["memberName"] = Str("What a member is called, likewise.");
            props["done"] = Bool("After the edits, go on to the next screen, as Next does.");
            props["expectedRevision"] = ExpectedRevision();
            return ObjectSchema(props, "expectedRevision");
        }

        private static Dictionary<string, object> PawnsSetupInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["order"] = J(F("type", "array"), F("items", J(F("type", "integer"), F("minimum", 0))), F("maxItems", 50), F("description", "Every slot, once, in the new order, as get_setup's roster numbers them."));
            props["preferences"] = J(
                F("type", "array"),
                F("maxItems", 20),
                F("description", "Generation preferences per slot (Biotech). Changing one rerolls the colonist, except xenotype anyNonArchite."),
                F("items", J(
                    F("type", "object"),
                    F("properties", J(
                        F("slot", Int("Colonist slot, in the order after order.", 0, 50)),
                        F("stage", EnumString("Age stage.", "Adult", "Child", "Baby")),
                        F("xenotype", Str("XenotypeDef name, or anyNonArchite.")))),
                    F("required", A("slot")),
                    F("additionalProperties", false))));
            props["rerolls"] = J(
                F("type", "array"),
                F("maxItems", 20),
                F("description", "Colonists to reroll until they meet the criteria, in order."),
                F("items", J(
                    F("type", "object"),
                    F("properties", J(
                        F("slot", Int("Colonist slot, 0 first, as get_setup's roster shows it.", 0, 50)),
                        F("skills", J(
                            F("type", "array"),
                            F("maxItems", 12),
                            F("description", "Minimum skills."),
                            F("items", J(
                                F("type", "object"),
                                F("properties", J(
                                    F("skill", Str("SkillDef name, such as Shooting, Melee, Construction, Mining, Cooking, Plants, Animals, Crafting, Artistic, Medicine, Social, or Intellectual.")),
                                    F("min", Int("Lowest level.", 0, 20)),
                                    F("passion", EnumString("Least passion. Defaults to none.", "None", "Minor", "Major")))),
                                F("required", A("skill", "min")),
                                F("additionalProperties", false))))),
                        F("traits", StrArray("TraitDef names the colonist must have, such as Industriousness or Tough.")),
                        F("excludeTraits", StrArray("TraitDef names the colonist must not have, such as Pyromaniac.")),
                        F("canDo", StrArray("WorkTypeDef names the colonist must be able to do, such as Doctor, Hunting, or Firefighter.")),
                        F("xenotypes", StrArray("XenotypeDef names the colonist may be (Biotech), such as Baseliner or Hussar.")),
                        F("minAge", Int("Youngest biological age.", 0, 200)),
                        F("maxAge", Int("Oldest biological age.", 0, 200)),
                        F("maxAttempts", Int("Most rerolls for this slot. Defaults to 100.", 1, 500)))),
                    F("required", A("slot")),
                    F("additionalProperties", false))));
            props["names"] = J(
                F("type", "array"),
                F("maxItems", 20),
                F("description", "Names to give colonists, after any rerolls."),
                F("items", J(
                    F("type", "object"),
                    F("properties", J(
                        F("slot", Int("Colonist slot, 0 first.", 0, 50)),
                        F("first", Str("First name.")),
                        F("nick", Str("Nickname, shown in game. Defaults to the first name.")),
                        F("last", Str("Last name.")))),
                    F("required", A("slot", "first", "last")),
                    F("additionalProperties", false))));
            props["expectedRevision"] = ExpectedRevision();
            props["requestId"] = RequestIdProperty();
            props["waitSeconds"] = OperationWaitSeconds();
            return ObjectSchema(props, "expectedRevision");
        }

        private static Dictionary<string, object> AnswerInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["operationId"] = Str("The operation waiting for an answer.");
            props["confirmationId"] = Str("The confirmationId get_operation shows for the question.");
            props["accept"] = Bool("true to go ahead, as the game's confirm button; false to go back.");
            return ObjectSchema(props, "operationId", "confirmationId", "accept");
        }

        private static Dictionary<string, object> SafeRetry()
        {
            return J(F("type", "string"), F("maxLength", RequestIdShape.MaxLength), F("description", "Optional id for safe retries: a repeat returns the first result without acting again." + RetryWindow));
        }

        private static Dictionary<string, object> TellPlayerInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["text"] = J(F("type", "string"), F("maxLength", 280), F("description", "What to say."));
            props["about"] = StrArray("Ids of things the note is about, on the map shown; the player can jump to them.");
            props["x"] = Int("A cell the note is about, x.", 0, 1000);
            props["z"] = Int("A cell the note is about, z.", 0, 1000);
            props["attention"] = Bool("Send a letter, for something the player should look at.");
            props["requestId"] = SafeRetry();
            return ObjectSchema(props, "text");
        }

        private static Dictionary<string, object> FocusCameraInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["mapId"] = Str("Map to show. With targetId, where to look for it; without, the map shown in game. Defaults to the map shown, then other maps for targetId.");
            props["targetId"] = Str("A pawn's, building's or item's ThingID or load id, or a zone's id from list_zones, to centre on.");
            props["x"] = Int("Cell x to centre on, with z.", 0, 1000);
            props["z"] = Int("Cell z to centre on, with x.", 0, 1000);
            props["zoom"] = EnumString("The game's zoom level; omit to keep the current zoom.", "closest", "close", "middle", "far", "furthest");
            props["motion"] = EnumString("pan (default) moves smoothly; cut jumps at once.", "pan", "cut");
            props["seconds"] = J(F("type", "number"), F("minimum", 0), F("maximum", 5), F("description", "Pan duration in seconds for a move of 70 cells or more; shorter moves are quicker, as in game. Default 1."));
            props["inspect"] = Str("With targetId or worldObjectId: select it and open this inspect tab for viewers, such as health, log, bills or storage. none clears the selection and closes the pane; with nothing to look at it leaves the camera where it is.");
            props["worldObjectId"] = Int("A caravan's or world object's id from list_caravans or list_world, to show in the world view.", 0, int.MaxValue);
            return ObjectSchema(props);
        }

        private static Dictionary<string, object> PlayTourInput()
        {
            Dictionary<string, object> shot = (Dictionary<string, object>)FocusCameraInput()["properties"];
            shot["hold"] = J(F("type", "number"), F("minimum", TourShape.MinHold), F("maximum", TourShape.MaxHold), F("description", "Seconds to stay once the camera is there. Defaults to " + TourShape.DefaultHold + "."));
            shot["inspect"] = Str("With targetId or worldObjectId: select it and open this inspect tab for viewers, such as health, log, bills or storage. The tour closes it again before the next shot and at its end.");
            shot["caption"] = J(F("type", "string"), F("maxLength", CaptionShape.MaxLength), F("description", "A line to show under your name while it is held, as set_caption does."));
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["shots"] = J(F("type", "array"), F("minItems", 1), F("maxItems", TourShape.MaxShots), F("description", "The places to show, in order."), F("items", ObjectSchema(shot)));
            props["stop"] = Bool("true ends the tour and leaves the camera where it is.");
            return ObjectSchema(props);
        }

        private static Dictionary<string, object> SetCaptionInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["text"] = J(F("type", "string"), F("maxLength", CaptionShape.MaxLength), F("description", "The line to show."));
            props["seconds"] = Int("How long to show it, in real seconds. Defaults to " + CaptionShape.DefaultSeconds + ".", 1, CaptionShape.MaxSeconds);
            props["clear"] = Bool("true takes your caption away.");
            return ObjectSchema(props);
        }

        private static Dictionary<string, object> HideInterfaceInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["seconds"] = Int("How long to hide it, in real seconds. Defaults to " + CleanShotShape.DefaultSeconds + ".", 1, CleanShotShape.MaxSeconds);
            props["show"] = Bool("true brings the interface back now.");
            return ObjectSchema(props);
        }

        private static Dictionary<string, object> PawnCardInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["pawnId"] = Str("The person's ThingID or load id.");
            props["seconds"] = Int("How long to show it, in real seconds. Defaults to " + PawnCardShape.DefaultSeconds + ".", 1, PawnCardShape.MaxSeconds);
            props["hide"] = Bool("true closes the card now.");
            return ObjectSchema(props);
        }

        private static Dictionary<string, object> FollowCameraInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["targetIds"] = StringItems("A pawn's ThingID or load id.", FollowShape.MaxTargets);
            props["worldObjectId"] = Int("A caravan's id from list_caravans.", 0, int.MaxValue);
            props["zoom"] = EnumString("The game's zoom level on the map; omit to keep the current zoom, or to fit a group.", "closest", "close", "middle", "far", "furthest");
            props["stop"] = Bool("true stops following and leaves the camera where it is.");
            return ObjectSchema(props);
        }

        private static Dictionary<string, object> AnswerLetterInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["letterId"] = J(F("type", "integer"), F("minimum", 0), F("description", "The letter's id from get_events."));
            props["option"] = Str("The option's id from the letter's options in get_events.");
            props["revision"] = Str("The letter's revision from get_events, with option.");
            props["dismiss"] = Bool("Dismiss the letter instead of answering it, as right-clicking it does.");
            props["open"] = Bool("Open a letter whose reason in get_events says it is answered in its own window.");
            props["requestId"] = SafeRetry();
            return ObjectSchema(props, "letterId");
        }

        private static Dictionary<string, object> ClearNotificationsInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["what"] = J(F("type", "array"), F("minItems", 1), F("description", "What to clear. Defaults to both."), F("items", EnumString("Kind.", "letters", "lessons")));
            props["keepHours"] = J(F("type", "number"), F("minimum", 0), F("description", "Leave letters that came in the last this many in-game hours. Defaults to 0, which leaves none."));
            props["preview"] = Bool("Only count what would be cleared.");
            props["requestId"] = SafeRetry();
            return ObjectSchema(props);
        }

        private static Dictionary<string, object> RespondToQuestInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["questId"] = J(F("type", "integer"), F("minimum", 0), F("description", "The quest's id from list_quests."));
            props["action"] = EnumString("accept an offer; dismiss a quest to the Historical tab, or restore it.", "accept", "dismiss", "restore");
            props["reward"] = J(F("type", "integer"), F("minimum", 0), F("description", "For accept: the index of one of the quest's rewardChoices."));
            props["accepter"] = Str("For accept: a colonist's id from the quest's accepters.");
            props["requestId"] = SafeRetry();
            return ObjectSchema(props, "questId", "action");
        }

        private static Dictionary<string, object> AnswerDialogInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["interactionId"] = Str("The dialog's interactionId.");
            props["page"] = J(F("type", "integer"), F("minimum", 1), F("description", "The page the options were read from."));
            props["option"] = Str("The option's id on that page.");
            props["value"] = J(F("type", "integer"), F("description", "For a count dialog: the count, within its valueRange."));
            props["cancel"] = Bool("Close the dialog as Escape does, instead of choosing an option.");
            AddAims(props);
            props["names"] = StrArray("For a naming window: a name for each of its fields, in the order shown, instead of the names it offers. Repeat a value to keep it.");
            props["picks"] = StrArray("For a window that lists choices in fields, such as a growth moment: the ids picked, as many of each role as its choose says.");
            props["rolePawns"] = StrArray("For option cast of a ritual window: roleId=pawnId entries, from fields. Repeat a role for several pawns. A role named here is refilled; others keep their pawns.");
            props["spectatorIds"] = StrArray("For option cast of a ritual window: everyone who watches, replacing the spectators shown.");
            props["label"] = Str("Required for a dialog of kind window: the control's text exactly as read, so nothing else is pressed.");
            props["set"] = Str("For a dialog of kind window, when option is not a button: on or off for a tick, a number for a slider, low~high for a range, or the text.");
            props["requestId"] = SafeRetry();
            return ObjectSchema(props, "interactionId", "page");
        }

        private static Dictionary<string, object> RitualInput(bool mutate)
        {
            Dictionary<string, object> props = MapProperty();
            props["ritualId"] = Str("The ritual precept id returned by get_ideoligion.");
            props["targetId"] = Str("A visible thing to hold the ritual at, such as an ideogram. Give this or both x and z.");
            props["x"] = Int("Ritual target cell x.", 0, 1000);
            props["z"] = Int("Ritual target cell z.", 0, 1000);
            props["pawnId"] = Str("For role change, the colonist who will receive or lose the role.");
            props["roleId"] = Str("For role change, a role precept id from get_ideoligion, or none to remove the current role.");
            props["rolePawns"] = StrArray("Optional ritual cast overrides in roleId=pawnId form. Repeat a role for multiple pawns. Unspecified roles use the native cast.");
            props["spectatorIds"] = StrArray("Optional spectator pawn IDs. Omit for the native defaults.");
            if (mutate)
            {
                props["requestId"] = SafeRetry();
            }
            return ObjectSchema(props, "ritualId");
        }

        private static Dictionary<string, object> AssignOwnerInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["buildingId"] = Str("The bed's or building's ThingID or load id.");
            props["pawnId"] = Str("The pawn's ThingID or load id.");
            props["action"] = EnumString("Defaults to assign.", "assign", "unassign");
            props["requestId"] = SafeRetry();
            return ObjectSchema(props, "buildingId", "pawnId");
        }

        private static Dictionary<string, object> ChoosePawnActionInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["pawnId"] = Str("Pawn ThingID or load id.");
            props["targetId"] = Str("The thing the menu was read on, as in list_pawn_actions.");
            props["x"] = Int("The cell the menu was read on: x.", 0, 1000);
            props["z"] = Int("The cell the menu was read on: z.", 0, 1000);
            props["revision"] = Str("The menu's revision from list_pawn_actions.");
            props["option"] = Str("The option's id.");
            AddAims(props);
            props["requestId"] = SafeRetry();
            return ObjectSchema(props, "pawnId", "revision", "option");
        }

        private static Dictionary<string, object> SetBuildingToggleInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["buildingId"] = Str("The building's ThingID or load id.");
            props["gizmo"] = Str("The toggle's id from list_gizmos.");
            props["revision"] = Str("The buttons' revision from list_gizmos.");
            props["on"] = Bool("Whether the toggle should be on.");
            props["requestId"] = SafeRetry();
            return ObjectSchema(props, "buildingId", "gizmo", "revision", "on");
        }

        private static Dictionary<string, object> UseGizmoInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["thingId"] = Str("The building's or pawn's ThingID or load id.");
            props["gizmo"] = Str("The button's id from list_gizmos.");
            props["revision"] = Str("The buttons' revision from list_gizmos.");
            props["times"] = Int("Number of presses for an untargeted action, defaults to 1.", 1, GizmoShape.MaxTimes);
            props["on"] = Bool("For a toggle: whether it should be on.");
            props["rotation"] = EnumString("For Install or Reinstall: which way it faces. Defaults to how it stands now.", "north", "east", "south", "west");
            props["targetId"] = Str("Same as aimId.");
            props["x"] = Int("Same as aimX.", 0, 1000);
            props["z"] = Int("Same as aimZ.", 0, 1000);
            props["destinationX"] = Int("Same as aim2X.", 0, 1000);
            props["destinationZ"] = Int("Same as aim2Z.", 0, 1000);
            AddAims(props);
            props["requestId"] = SafeRetry();
            return ObjectSchema(props, "thingId", "gizmo", "revision");
        }

        private static Dictionary<string, object> StepperInput()
        {
            var schema = Input(Prop("thingId", Str("ThingID from list_gizmos.")),
                Prop("revision", Str("Revision from list_gizmos.")), Prop("stepper", Str("Stepper ID from list_gizmos.")),
                Prop("target", J(F("type", "number"), F("description", "Desired value in the stepper's displayed units."))),
                MapId(), Prop("inspectLabel", Str("Numeric inspect label, required if more than one is shown.")),
                Prop("requestId", SafeRetry()));
            schema["required"] = new[] { "thingId", "revision", "stepper", "target" };
            return schema;
        }

        private static Dictionary<string, object> OperationWaitSeconds()
        {
            return J(F("type", "number"), F("minimum", 0), F("maximum", 30), F("description", "Seconds to wait for it to finish before replying."));
        }

        private static Dictionary<string, object> SaveName(string description)
        {
            return J(F("type", "string"), F("maxLength", SaveShape.MaxNameLength), F("description", description));
        }

        private static Dictionary<string, object> SaveGameInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["name"] = SaveName("Save name: the file name without .rws, as list_saves shows it.");
            props["overwrite"] = Bool("Replace an existing save with this name.");
            props["requestId"] = J(F("type", "string"), F("maxLength", RequestIdShape.MaxLength), F("description", "Optional id for safe retries."));
            props["waitSeconds"] = OperationWaitSeconds();
            return ObjectSchema(props, "name");
        }

        private static Dictionary<string, object> ReplaceInput(bool load)
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            if (load)
            {
                props["name"] = Str("The save to load, as list_saves shows it.");
            }
            props["saveFirst"] = SaveName("Save the loaded colony under this name first. Give this or discardUnsaved when a colony is loaded.");
            props["discardUnsaved"] = Bool("Drop any unsaved changes to the loaded colony. Give this or saveFirst when a colony is loaded.");
            props["overwrite"] = Bool("Let saveFirst replace an existing save with that name.");
            props["requestId"] = J(F("type", "string"), F("maxLength", RequestIdShape.MaxLength), F("description", "Optional id for safe retries."));
            props["waitSeconds"] = OperationWaitSeconds();
            return load ? ObjectSchema(props, "name") : ObjectSchema(props);
        }

        private static ToolSpec RouteOnly(string handlerId, string method, string pathTemplate)
        {
            return new ToolSpec(handlerId, null, null, null, method, pathTemplate, new string[0], new string[0], null, null, false);
        }

        private static ToolSpec Get(string group, string handlerId, string name, string description, string pathTemplate, Dictionary<string, object> inputSchema, params string[] extraQueryKeys)
        {
            string[] extensions = AddReadShape(handlerId, inputSchema);
            var offered = (Dictionary<string, object>)inputSchema["properties"];
            switch (handlerId)
            {
                case "map-survey":
                case "pawns":
                case "things":
                case "buildings":
                case "resources":
                case "work":
                case "zones":
                    offered["trackRevision"] = Bool("Return a revision for this complete reply if it fits the byte budget.");
                    offered["since"] = Str("Previous revision from this same read with the same arguments. Returns only changes where available.");
                    extensions = extensions.Concat(new[] { "trackRevision", "since" }).ToArray();
                    break;
            }
            string[] queryKeys = SharedReadKeys.Where(key => !PagingKeys.Contains(key) || offered.ContainsKey(key)).Concat(extraQueryKeys).Concat(extensions).Append(ReplyLimits.Argument)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            return new ToolSpec(handlerId, group, name, description, "GET", pathTemplate, queryKeys, new string[0], WithReplyLimit(inputSchema), ReadOnly(), true);
        }

        private static ToolSpec Put(string group, string handlerId, string name, string description, string pathTemplate, Dictionary<string, object> inputSchema, Dictionary<string, object> annotations, string[] bodyKeys)
        {
            return new ToolSpec(handlerId, group, name, description, "PUT", pathTemplate, new string[0], WithLoadGuard(inputSchema, bodyKeys), WithReplyLimit(inputSchema), annotations, true);
        }

        private static ToolSpec Post(string group, string handlerId, string name, string description, string pathTemplate, Dictionary<string, object> inputSchema, Dictionary<string, object> annotations, string[] bodyKeys, params string[] queryKeys)
        {
            return new ToolSpec(handlerId, group, name, description, "POST", pathTemplate, queryKeys, WithLoadGuard(inputSchema, bodyKeys), WithReplyLimit(inputSchema), annotations, true);
        }

        private static Dictionary<string, object> SurveyInput()
        {
            return Input(MapId(), Include("movers", "notable"),
                Prop("regionsPerClass", Int("Regions per class. Defaults to 1 on overview-only requests and 0 when extra parts are included.", 0, MapViewShape.MaxRegionsPerClass)),
                Prop("overview", Bool("Set false to return requested parts without the overview and regions.")),
                Prop("moverLimit", Int("Maximum mover groups, defaults to 4.", 0, MapViewShape.MaxSurveyGroups)),
                Prop("notableLimit", Int("Maximum notable groups, defaults to 4.", 0, MapViewShape.MaxSurveyGroups)));
        }

        private static Dictionary<string, object> MapViewInput()
        {
            const int maximumOrigin = 1000;
            return InputWithOptionalMap(true, new string[0],
                Prop("x", Int("West edge in game cells.", 0, maximumOrigin)),
                Prop("z", Int("South edge in game cells.", 0, maximumOrigin)),
                Prop("width", Int("Game cells west to east. Defaults to 32 times scale. Max 40 for unscaled grids.", 1, MapViewShape.MaxCellSpan)),
                Prop("height", Int("Game cells south to north. Defaults to 32 times scale. Max 40 for unscaled grids.", 1, MapViewShape.MaxCellSpan)),
                Prop("layers", J(F("type", "array"), F("items", EnumString("Extra layer.", MapViewShape.Layers)))),
                Prop("effectThingId", Str("Visible built source for the effects layer.")),
                Prop("refreshDerived", Bool("Resample derived map layers, including while paused.")),
                Prop("scale", Int("Game cells per grid tile side. Defaults to 1. Scaled grids have at most 48 tiles on each side.", 1, MapViewShape.MaxScale)),
                Prop("as", EnumString("grid (default), symbol counts, or exact cells (scale 1, up to 64 cells, requires layers).", MapViewShape.Grid, MapViewShape.Counts, MapViewShape.Cells)),
                Prop("tile", Str("Tile name from get_map_survey, such as x6z4. Use instead of x, z, width, and height.")));
        }

        private static string[] AddReadShape(string handler, Dictionary<string, object> schema)
        {
            var props = (Dictionary<string, object>)schema["properties"];
            switch (handler)
            {
                case "buildings": return AddSelector(props, ReadShape.BuildingFields, "category", "excludeDefs", "freeFor");
                case "things": return AddSelector(props, ReadShape.ThingFields, "category", "excludeCategory", "query", "forbidden", "inStorage");
                case "plants": return AddSelector(props, ReadShape.PlantFields, "harvestable", "canYield", "tree", "stump");
                case "pawns": return AddFields(props, ReadShape.PawnFields);
                case "pawn": return AddBatch(schema, props, "id", ReadShape.PawnFields);
                case "building": return AddBatch(schema, props, "id", ReadShape.BuildingFields);
                case "gizmos": return AddBatch(schema, props, "thingId", ReadShape.GizmoFields);
                case "check-placement": return AddPlacementArea(schema, props);
                default: return new string[0];
            }
        }

        private static string[] AddSelector(Dictionary<string, object> props, string[] fields, params string[] filterKeys)
        {
            props["area"] = AreaSchema(false);
            var filter = filterKeys.ToDictionary(key => key, key => props[key], StringComparer.Ordinal);
            filter["def"] = StrArray("Exact defNames to include. Matches any of these.");
            props["filter"] = ObjectSchema(filter);
            return AddFields(props, fields).Concat(new[] { "area", "filter" }).ToArray();
        }

        private static Dictionary<string, object> AreaSchema(bool placement)
        {
            const int coordinate = 1000;
            const int shapeSide = coordinate + 1;
            const int placementSide = 20;
            const int maximumRadius = 1500;
            int side = placement ? placementSide : shapeSide;
            var area = J(
                F("x", Int("Cell or west edge.", 0, coordinate)),
                F("z", Int("Cell or south edge.", 0, coordinate)),
                F("width", Int("Rectangle width.", 1, side)),
                F("height", Int("Rectangle height.", 1, side)));
            if (placement)
            {
                return ObjectSchema(area, "x", "z");
            }
            area["radius"] = Int("Maximum distance from x and z.", 0, maximumRadius);
            area["map"] = Bool("Use true for the whole map.");
            area["room"] = Str("Room id from get_environment.");
            area["zone"] = Str("Zone id from list_zones.");
            return ObjectSchema(area);
        }

        private static string[] AddPlacementArea(Dictionary<string, object> schema, Dictionary<string, object> props)
        {
            props["area"] = AreaSchema(true);
            schema["required"] = System.Array.Empty<string>();
            schema["oneOf"] = A(J(F("required", A("x", "z"))), J(F("required", A("area"))));
            return new[] { "area" };
        }

        private static string[] AddBatch(Dictionary<string, object> schema, Dictionary<string, object> props, string id, string[] fields)
        {
            props["ids"] = J(F("type", "array"), F("minItems", 1), F("maxItems", ReadShape.MaxIds),
                F("items", J(F("type", "string"))),
                F("description", "Read several IDs in input order. Use this or " + id + ". Missing IDs return per-entry errors."));
            props["limit"] = Limit().Schema;
            props["cursor"] = Cursor().Schema;
            schema["required"] = new string[0];
            schema["oneOf"] = A(J(F("required", A(id))), J(F("required", A("ids"))));
            return AddFields(props, fields).Append("ids").ToArray();
        }

        private static string[] AddFields(Dictionary<string, object> props, string[] fields)
        {
            props["fields"] = J(F("type", "array"), F("minItems", 1),
                F("items", J(F("type", "string"), F("enum", fields))),
                F("description", "Return these fields only. id, def and cell are compact. Other fields follow detail and include."));
            return new[] { "fields" };
        }

        private static Dictionary<string, object> WithReplyLimit(Dictionary<string, object> schema)
        {
            var properties = (Dictionary<string, object>)schema["properties"];
            var limit = Int("UTF-8 byte budget for the tool's game payload. A capped reply describes what was omitted.", ReplyLimits.MinBytes, ReplyLimits.MaxBytes);
            limit["default"] = ReplyLimits.DefaultBytes;
            properties[ReplyLimits.Argument] = limit;
            return schema;
        }

        // Writes accept the loadId from an earlier response; the bridge refuses them after another load.
        private static string[] WithLoadGuard(Dictionary<string, object> inputSchema, string[] bodyKeys)
        {
            ((Dictionary<string, object>)inputSchema["properties"])["expectedLoadId"] = Str("loadId from an earlier response; refused if another save was loaded since.");
            return bodyKeys.Concat(new[] { "expectedLoadId" }).ToArray();
        }

        private static Dictionary<string, object> CellRects(string description)
        {
            return J(
                F("type", "array"),
                F("maxItems", 20),
                F("description", description + " Each starts at its south-west corner (x, z) and extends east by width, north by height."),
                F("items", J(
                    F("type", "object"),
                    F("properties", J(
                        F("x", Int("West edge.", 0, 1000)),
                        F("z", Int("South edge.", 0, 1000)),
                        F("width", Int("Columns; defaults to 1.", 1, 60)),
                        F("height", Int("Rows; defaults to 1.", 1, 60)))),
                    F("required", A("x", "z")),
                    F("additionalProperties", false))));
        }

        private static Dictionary<string, object> DesignateInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["kind"] = Str("Order to apply: forbid, unforbid, haul, cut, harvest, chopWood, mine, deconstruct, uninstall, cancel, or another of the game's: RemoveFloor, RemoveFoundation (bridges), SmoothSurface, PaintFloor, PaintBuilding, RemovePaint, Claim, Strip, Open, Hunt, Tame, MineVein, EjectFuel, ExtractTree. search_defs with architect lists all.");
            props["thingIds"] = J(F("type", "array"), F("items", J(F("type", "string"))), F("maxItems", 300), F("description", "Ids of the things to order, such as items from find_things. Give these or rects."));
            props["rects"] = CellRects("Cells to order, or whose things get the order. Give these or thingIds.");
            props["defName"] = Str("Only things of this ThingDef, such as Plant_Berry or Plant_TreeOak.");
            props["color"] = Str("For PaintFloor and PaintBuilding: a ColorDef such as Structure_BlueSky. A wrong one is refused with the list.");
            return ObjectSchema(props, "kind");
        }

        // How long a requestId is remembered: CommandReceipts.MaxReceipts in the loaded game.
        private const string RetryWindow = " The last 64 calls given a requestId in the loaded game are remembered.";

        private static Dictionary<string, object> SetZoneInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["zoneId"] = Str("Zone id from list_zones. Omit to create a zone.");
            props["kind"] = EnumString("Zone kind. Required when creating.", "stockpile", "growing", "plan");
            props["add"] = CellRects("Cells to add.");
            props["remove"] = CellRects("Cells to remove from the zone.");
            props["delete"] = Bool("Delete the whole zone given by zoneId.");
            props["label"] = Str("New name for the zone.");
            props["color"] = Str("With a new plan: its color, a ColorDef such as PlanBlue. A wrong one is refused with the list.");
            props["requestId"] = J(F("type", "string"), F("maxLength", RequestIdShape.MaxLength), F("description", "Optional id for safe retries when creating or deleting: a repeat returns the first result." + RetryWindow));
            return ObjectSchema(props);
        }

        private static Dictionary<string, object> SetStorageInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["zoneId"] = Str("Stockpile zone id from list_zones. Give this or buildingId.");
            props["buildingId"] = Str("Storage building id, such as a shelf, from list_buildings. Give this or zoneId.");
            props["priority"] = EnumString("Hauling priority.", "Low", "Normal", "Preferred", "Important", "Critical");
            props["allowAll"] = Bool("Allow everything the storage can hold, before allow and disallow.");
            props["disallowAll"] = Bool("Allow nothing, before allow and disallow.");
            props["allow"] = J(F("type", "array"), F("items", J(F("type", "string"))), F("description", "ThingCategoryDef, ThingDef, or SpecialThingFilterDef names to allow."));
            props["disallow"] = J(F("type", "array"), F("items", J(F("type", "string"))), F("description", "ThingCategoryDef, ThingDef, or SpecialThingFilterDef names to disallow."));
            return ObjectSchema(props);
        }

        private static Dictionary<string, object> SetGrowingZoneInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["zoneId"] = Str("Growing zone id from list_zones.");
            props["plant"] = Str("Plant defName to grow, such as Plant_Rice, Plant_Potato, Plant_Corn, or Plant_Cotton.");
            props["allowSow"] = Bool("Whether colonists sow the crop.");
            props["allowCut"] = Bool("Whether colonists cut other plants in the zone.");
            return ObjectSchema(props, "zoneId");
        }

        private static Dictionary<string, object> SurfaceInput(bool floor)
        {
            var props = MapProperty();
            if (floor)
            {
                props["def"] = Str("Floor or bridge TerrainDef such as WoodPlankFloor or Bridge. Supply def or smooth:true.");
                props["smooth"] = Bool("Smooth exposed natural stone in place.");
                props["sections"] = J(F("type", "array"), F("minItems", 1), F("maxItems", 50),
                    F("description", "For mixed floors, use non-overlapping sections instead of top-level def, smooth and rects."),
                    F("items", ObjectSchema(J(F("def", props["def"]), F("smooth", props["smooth"]), F("rects", CellRects("Cells receiving this finish."))), "rects")));
            }
            props["rects"] = CellRects("Rectangles extending east and north from x and z.");
            props["preview"] = Bool("Check cells without designating construction.");
            props["verdicts"] = Bool("Include up to 256 preview cell verdicts with the input section index.");
            props["requestId"] = RequestIdProperty();
            return floor ? ObjectSchema(props) : ObjectSchema(props, "rects");
        }

        private static Dictionary<string, object> BuildingDefs()
        {
            return J(F("type", "array"), F("items", Str("Exact building defName.")));
        }

        private static Dictionary<string, object> PlaceBlueprintInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["placements"] = J(
                F("type", "array"),
                F("minItems", 1),
                F("maxItems", 50),
                F("description", "Buildings to place, in order."),
                F("items", J(
                    F("type", "object"),
                    F("properties", J(
                        F("thingId", Str("Instead of def: a packed building from find_things to install, or a standing building from list_buildings to move. Takes only x, z and rotation, and replaces an earlier order for it.")),
                        F("def", Str("Building defName, such as Campfire, FueledStove, ButcherSpot, or Wall. Required without thingId.")),
                        F("stuff", Str("Material defName for buildings made from one, such as WoodLog, Steel, or BlocksGranite. Defaults to the game's choice. Ignored, with a note, for a building made of no material.")),
                        F("ideoligion", Str("For a building the colony's ideoligions have as their own (an altar, ideogram or shrine): whose it is, by the ideoligion's name or id or the building's own name, as in variants of search_defs with architect. Defaults to the main ideoligion's. Only its own building counts for its believers.")),
                        F("x", Int("Position x.", 0, 1000)),
                        F("z", Int("Position z.", 0, 1000)),
                        F("shape", EnumString("Omit for one building. A line has one dimension equal to 1. A perimeter needs both dimensions at least 3.", "line", "perimeter")),
                        F("width", Int("Outside width extending east from x.", 1, 60)),
                        F("height", Int("Outside height extending north from z.", 1, 60)),
                        F("openings", J(F("type", "array"), F("description", "Cells on a perimeter or line to leave empty, such as door gaps in a partition line. Add a separate Door placement at an opening to fill it."), F("items", ObjectSchema(J(F("x", Int("Absolute x.", 0, 1000)), F("z", Int("Absolute z.", 0, 1000))), "x", "z")))),
                        F("sides", J(F("type", "array"), F("maxItems", 4),
                            F("description", "Override perimeter edges. North/south overrides win at shared corners. Openings always stay open."),
                            F("items", ObjectSchema(J(F("edge", EnumString("Edge to override.", "north", "south", "east", "west")),
                                F("def", Str("Optional alternative building defName.")), F("stuff", Str("Material for this edge."))), "edge")))),
                        F("columns", Bool("For a perimeter, add interior roof columns on a grid using its material where the walls alone cannot hold the roof (both interior dimensions above 12). A grid tile that walls elsewhere in the same request, such as partition lines, already hold up gets no column. Preview their positions first.")),
                        F("rotation", EnumString("Facing. Defaults to the building's usual facing, or for a standing building the way it faces now.", "north", "east", "south", "west")))),
                    F("required", A("x", "z")),
                    F("additionalProperties", false))));
            props["verdicts"] = Bool("Include each expanded cell verdict and its zero-based input entry index.");
            props["effects"] = Bool("Capture overlays for the first four supported placements in a preview. Requires Harmony.");
            props["stages"] = Bool("With preview, list the work room by room: walls, doors, roof, floor and furniture, each with what is left, its material, and what the colony is short of by then.");
            props["preview"] = Bool("Check against the current map and request, returning footprint, projected material cost, columns, exceptions and warnings (a cooler whose cooled or exhaust cell is or will be impassable, a powered building no conduit reaches or whose nearest conduit is on a grid with no generator or battery, or walls that close the only way to a room, bed, person or stockpile) without placing anything.");
            props["requestId"] = J(F("type", "string"), F("maxLength", RequestIdShape.MaxLength), F("description", "Optional id for safe retries: a repeat returns the original result." + RetryWindow));
            return ObjectSchema(props, "placements");
        }

        private static Dictionary<string, object> SetAreaInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["areaId"] = Str(string.Join(", ", AreaShape.Names) + ", or an allowed area's id from list_zones. snowClear covers sand too. Omit to create an allowed area.");
            props["label"] = Str("Name for an allowed area.");
            props["add"] = CellRects("Cells to add to the area.");
            props["remove"] = CellRects("Cells to remove from the area.");
            props["delete"] = Bool("Delete the allowed area given by areaId.");
            props["requestId"] = J(F("type", "string"), F("maxLength", RequestIdShape.MaxLength), F("description", "Optional id for safe retries when creating or deleting: a repeat returns the first result." + RetryWindow));
            return ObjectSchema(props);
        }

        private static Dictionary<string, object> OrderPawnInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["pawnId"] = Str("Pawn ThingID or load id.");
            props["order"] = EnumString("Order to give.", "equip", "wear", "move", "attack", "rescue", "tend");
            props["targetId"] = Str("What the order acts on: an item id from find_things for equip and wear, a pawn or building id for attack, a pawn id for rescue and tend. Not used by move.");
            props["x"] = Int("Cell x for move.", 0, 1000);
            props["z"] = Int("Cell z for move.", 0, 1000);
            props["queue"] = Bool("For equip and wear: wait behind the pawn's current job and earlier orders instead of replacing them, like shift-click. An idle pawn starts at once.");
            props["requestId"] = J(F("type", "string"), F("maxLength", RequestIdShape.MaxLength), F("description", "Optional id for safe retries: a repeat returns the original result, whatever its outcome, without giving the order again, so it never overrides an order given in between." + RetryWindow));
            return ObjectSchema(props, "pawnId", "order");
        }

        private static Dictionary<string, object> BuildingTogglesInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["buildingIds"] = J(F("type", "array"), F("minItems", 1), F("maxItems", 50), F("items", Str("Building ThingID or load id.")));
            props["toggle"] = Str("The toggle's label as list_gizmos shows it; case does not matter.");
            props["on"] = Bool("Whether the toggle should be on.");
            props["requestId"] = SafeRetry();
            return ObjectSchema(props, "buildingIds", "toggle", "on");
        }

        private static Dictionary<string, object> WorkPrioritiesInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["entries"] = J(F("type", "array"), F("minItems", 1), F("maxItems", 100),
                F("items", ObjectSchema(J(
                    F("pawnId", Str("Pawn ThingID or load id.")),
                    F("workType", Str("WorkTypeDef defName.")),
                    F("priority", Int("Priority from 0 to 4; 0 disables it.", 0, 4))), "pawnId", "workType", "priority")));
            props["requestId"] = SafeRetry();
            return ObjectSchema(props, "entries");
        }

        private static Dictionary<string, object> OrderPawnsInput()
        {
            Dictionary<string, object> single = OrderPawnInput();
            Dictionary<string, object> entry = new Dictionary<string, object>((Dictionary<string, object>)single["properties"]);
            entry.Remove("mapId");
            entry.Remove("requestId");
            Dictionary<string, object> props = MapProperty();
            props["orders"] = J(F("type", "array"), F("minItems", 1), F("maxItems", 20), F("items", ObjectSchema(entry, "pawnId", "order")));
            props["requestId"] = SafeRetry();
            return ObjectSchema(props, "orders");
        }

        private static Dictionary<string, object> AdvanceTimeInput()
        {
            Dictionary<string, object> schema = ObjectSchema(J(
                F("untilStopped", Bool("Allow hours to be omitted. With no hours, keeps playing until a watcher, manual time control, or a blocking window ends it. Give speed too: it defaults to Superfast.")),
                F("digest", Bool("Return the bounded turn digest. Run id and status are under data.advance. Decision options are under data.blockingDetails when present. If omitted for size, read get_game_context.")),
                F("hours", J(F("type", "number"), F("minimum", 0.01), F("maximum", 24), F("description", "In-game hours to run, from 0.01 to 24. One hour is 2,500 ticks, about 42 seconds at Normal speed; 0.01 hours is 25 ticks, for following a fight closely."))),
                F("speed", EnumString("Speed while running. Defaults to Superfast. The game still drops to normal speed during danger, as it does for players. Ultrafast needs development mode.", "Normal", "Fast", "Superfast", "Ultrafast")),
                F("stopOn", J(
                    F("type", "array"),
                    F("items", EnumString("Condition.", "death", "downed", "kidnapping", "injured", "mentalBreak", "breakRisk", "temperature", "cutOff", "hostiles", "assault", "hostilesNear", "fireInside", "homeFire", "fireNear", "lowFood", "threatLetter", "caravanHungry", "caravanImmobilized", "caravanDepartureBlocked", "caravanRouteEnded", "letter", "built", "researchDone", "pawnIdle", "caravanArrived", "choiceLetter", "hostileDown", "hostileDied", "hostileFled", "hostilesCleared")),
                    F("description", "Conditions that end the run early and pause. Defaults to death, downed, kidnapping (a hostile picks up one of the colony's people or animals), injured (new injury or bleeding), mentalBreak, breakRisk (a pawn reaches the game's extreme mental break risk), temperature (heatstroke or hypothermia reaches the serious stage), cutOff (a colonist has no way to any food, is shut in away from the others, or is hungry while an order keeps them from food), hostiles (a visible hostile threat appears), assault (a hostile group starts to attack, such as raiders done staging or a woken mech cluster), hostilesNear (a hostile group, manhunter or hunting predator already on the map comes within 35 cells of a colony building, once each), fireNear, homeFire and fireInside (a blaze that comes within 35 cells of a colony building, within 10 cells or into the home area, or into a room or wall: once each per blaze), lowFood (stored food drops below the game's Low food threshold of 4 nutrition per colonist), threatLetter, and choiceLetter (a letter with options waiting for an answer, such as a joiner, refugee or ransom offer; its event carries letterId for answer_letter). Caravan stops include new urgent hunger, immobilization, paused packing, route ending, and arrival. letter stops on any letter. Use built for completed construction, researchDone for an active project completing, pawnIdle for a colonist becoming idle, and caravanArrived for arrival at a route destination, or pods or a shuttle landing. In a fight, hostileDown stops when a hostile goes down or dies, hostileDied on deaths only, hostileFled when hostiles flee or leave the map, and hostilesCleared when no active hostile is left in sight; the first three are always in events and counted in summary. An empty list disables event stops. Checked every frame; lowFood and cutOff every 250 ticks."))),
                F("watch", ObjectSchema(J(
                    F("mapId", Str("Map for the construction watch. Defaults to the displayed map.")),
                    F("blueprintIds", J(F("type", "array"), F("minItems", 1), F("maxItems", 256), F("items", Str("Blueprint or frame ThingID.")))),
                    F("rect", ObjectSchema(J(F("x", Int("West edge.", 0, 1000)), F("z", Int("South edge.", 0, 1000)),
                        F("width", Int("Width in cells.", 1, 60)), F("height", Int("Height in cells.", 1, 60))), "x", "z"))))),
                F("requestId", J(F("type", "string"), F("maxLength", RequestIdShape.MaxLength), F("description", "Optional id for safe retries: a repeat with the same id returns the existing run."))),
                F("waitSeconds", WaitSeconds())));
            return schema;
        }

        private static Dictionary<string, object> WaitSeconds()
        {
            return J(F("type", "number"), F("minimum", 0), F("maximum", 90), F("description", "Seconds to wait for the run to end before replying. A window that pauses the game ends the run at once, so a long wait no longer hangs on a dialog. Keep it below your client's tool timeout."));
        }

        private static Dictionary<string, object> GameSettingsInput()
        {
            Dictionary<string, object> schema = ObjectSchema(J(
                F("storytellerDefName", Str("Selectable StorytellerDef defName from get_game_settings. Requires a loaded game.")),
                F("difficultyDefName", Str("Non-custom DifficultyDef defName from get_game_settings. Replaces the current difficulty with that preset; requires a loaded game.")),
                F("runInBackground", Bool("Keep RimWorld running while unfocused.")),
                F("pauseOnLoad", Bool("Pause when loading a game.")),
                F("automaticPauseMode", EnumString("Which events automatically pause the game.", "Never", "MajorThreat", "AnyThreat", "AnyLetter")),
                F("autosaveIntervalDays", J(F("type", "number"), F("enum", new[] { 0.5, 1.0, 3.0, 7.0, 14.0 }), F("description", "Autosave interval in game days, using the normal game options."))),
                F("volumeMaster", J(F("type", "number"), F("minimum", 0), F("maximum", 1), F("description", "Master volume from 0 to 1."))),
                F("volumeMusic", J(F("type", "number"), F("minimum", 0), F("maximum", 1), F("description", "Music volume from 0 to 1.")))));
            schema["minProperties"] = 1;
            return schema;
        }

        private static string[] Body(params string[] keys)
        {
            return keys;
        }

        // The body of a call that presses something, which may go on to ask for targets.
        private static string[] Aimed(params string[] keys)
        {
            return keys.Concat(AimShape.Fields).ToArray();
        }

        private static void AddAims(Dictionary<string, object> props)
        {
            props["aimId"] = Str("If it asks for a target: a thing's or pawn's ThingID or load id.");
            props["aimX"] = Int("Or a cell: x.", 0, 1000);
            props["aimZ"] = Int("Or a cell: z.", 0, 1000);
            props["aim2Id"] = Str("If it asks for a second target: a thing or pawn.");
            props["aim2X"] = Int("Or a cell: x.", 0, 1000);
            props["aim2Z"] = Int("Or a cell: z.", 0, 1000);
            props["aimWorldObjectId"] = Int("If it asks for a place on the world map: a world object, from list_world.", 0, int.MaxValue);
            props["aimTile"] = Str("Or a world tile id.");
            props["irreversible"] = Bool("true to do what can't be undone, after reading the warning.");
        }

        private static Dictionary<string, object> ReadOnly()
        {
            return J(F(ReadOnlyHint, true), F("openWorldHint", false));
        }

        private static Dictionary<string, object> IdempotentMutation()
        {
            return Mutation(true, false);
        }

        private static Dictionary<string, object> IdempotentDestructiveMutation()
        {
            return Mutation(true, true);
        }

        private static Dictionary<string, object> AdditiveMutation()
        {
            return Mutation(false, false);
        }

        private static Dictionary<string, object> Mutation(bool idempotent, bool destructive)
        {
            return J(
                F(ReadOnlyHint, false),
                F("idempotentHint", idempotent),
                F("destructiveHint", destructive),
                F("openWorldHint", false));
        }

        private static Dictionary<string, object> PawnAssignmentInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["pawnId"] = Str("Pawn ThingID or load id.");
            props["assignmentKind"] = EnumString("Assign-style setting to change.", "schedule", "policy", "medicalCare", "selfTend", "hostilityResponse", "allowedArea", "carryMedicine", "clearForcedApparel", "prisonerInteraction", "slaveInteraction", "master", "followDrafted", "followFieldwork", "animalDig", "animalForage", "autoSlaughter", "banish", "containment", "extractBioferrite", "babyFeeder", "babyFood");
            props["assignments"] = ScheduleAssignments();
            props["policyKind"] = EnumString("Required when assignmentKind is policy. Policy column to set.", "apparel", "food", "drug", "reading");
            props["policyId"] = Str("Required when assignmentKind is policy. Policy id returned by list_pawns include=[\"assignmentOptions\"].");
            props["care"] = EnumString("Required when assignmentKind is medicalCare. Medical care category.", "NoCare", "NoMeds", "HerbalOrWorse", "NormalOrWorse", "Best");
            props["enabled"] = Bool("Required for selfTend, followDrafted, followFieldwork, animalDig, animalForage, extractBioferrite, babyFood, and a prisoner mode that runs beside the main one (Bloodfeed, HemogenFarm). On or off.");
            props["mode"] = EnumString("Required for hostilityResponse (Ignore, Attack or Flee), containment of a held entity (MaintainOnly, Study, Release or Execute) and babyFeeder (Never, Childcare, or Urgent to go at once when the baby is hungry).",
                "Ignore", "Attack", "Flee", "MaintainOnly", "Study", "Release", "Execute", "Never", "Childcare", "Urgent");
            props["feederId"] = Str("Required when assignmentKind is babyFeeder. Who feeds the baby.");
            props["foodDefName"] = Str("Required when assignmentKind is babyFood. A food babies eat, such as BabyFood or Milk, allowed or not with enabled.");
            props["areaId"] = Str("Required when assignmentKind is allowedArea. Area id from assignmentOptions, or unrestricted to clear it.");
            props["count"] = Int("Required when assignmentKind is carryMedicine. Medicine count to carry.", 0, 3);
            props["medicineDefName"] = Str("Optional when assignmentKind is carryMedicine. Medicine ThingDef defName from assignmentOptions; omit to keep the current medicine.");
            props["interactionModeDefName"] = Str("Required for prisonerInteraction (such as AttemptRecruit, ReduceResistance, Convert, Enslave, Release or Execution) and slaveInteraction (NoInteraction, Suppress, Imprison, Emancipate or Execute).");
            props["ideoligionId"] = Str("Optional with prisonerInteraction Convert: which of the colony's ideoligions to convert to. Defaults to the one set before, else the main one.");
            props["masterId"] = Str("Required when assignmentKind is master. A colonist's id, or none.");
            props["limits"] = ObjectSchema(J(
                F("total", Int("Most animals of the species to keep; -1 is no limit.", -1, 9999)),
                F("males", Int("Most adult males; -1 is no limit.", -1, 9999)),
                F("malesYoung", Int("Most young males; -1 is no limit.", -1, 9999)),
                F("females", Int("Most adult females; -1 is no limit.", -1, 9999)),
                F("femalesYoung", Int("Most young females; -1 is no limit.", -1, 9999)),
                F("pregnant", Bool("Whether pregnant animals may be slaughtered.")),
                F("bonded", Bool("Whether bonded animals may be slaughtered."))));
            props["accept"] = Bool("Go ahead with what a refusal warned of: killing a prisoner, slave or entity, letting an entity loose, banishing, or limits that slaughter animals at once.");
            return ObjectSchema(props, "pawnId", "assignmentKind");
        }

        private static Dictionary<string, object> PawnAssignmentsInput()
        {
            var props = (Dictionary<string, object>)PawnAssignmentInput()["properties"];
            props.Remove("pawnId");
            props["pawnIds"] = J(F("type", "array"), F("minItems", 1), F("maxItems", 100), F("items", Str("Pawn ThingID or load id.")),
                F("description", "The pawns to set. Give this or filter."));
            props["filter"] = EnumString("Set every pawn of this list_pawns filter instead, such as colonists.", ReadShape.PawnFilters);
            props["requestId"] = SafeRetry();
            return ObjectSchema(props, "assignmentKind");
        }

        private static Dictionary<string, object> SetBillInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["id"] = Str("Bill id returned by list_production or get_workshop.");
            props["mode"] = EnumString("Whether to update fields on the bill or delete it.", "update", "delete");
            AddBillSettingProperties(props);
            props["requestId"] = J(F("type", "string"), F("maxLength", RequestIdShape.MaxLength), F("description", "Optional id for safe retries of a delete: a repeat returns the first result." + RetryWindow));
            return ObjectSchema(props, "id", "mode");
        }

        private static Dictionary<string, object> AddBillToWorkshopInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["workshopId"] = Str("Workshop ThingID or load id from list_workshops.");
            props["recipeDefName"] = Str("RecipeDef defName from list_workshops include=[\"recipes\"] or get_workshop.");
            AddBillSettingProperties(props);
            props["requestId"] = J(F("type", "string"), F("maxLength", RequestIdShape.MaxLength), F("description", "Optional id for safe retries: a repeat returns the bill it added instead of adding another." + RetryWindow));
            return ObjectSchema(props, "workshopId", "recipeDefName");
        }

        private static void AddBillSettingProperties(Dictionary<string, object> props)
        {
            props["suspended"] = Bool("Whether the bill should be suspended.");
            props["repeatModeDefName"] = J(F("type", "string"), F("description", "BillRepeatModeDef defName from search_defs kind=billRepeatMode."), F("examples", A("Forever", "RepeatCount", "TargetCount")));
            props["repeatCount"] = Int("Repeat count for RepeatCount mode.", 1, 999999);
            props["targetCount"] = Int("Target count for TargetCount mode.", 1, 999999);
            props["pauseWhenSatisfied"] = Bool("Whether the bill pauses when its target is satisfied.");
            props["unpauseWhenYouHave"] = Int("Inventory count where a paused bill can unpause. Must be less than targetCount.", 0, 999998);
            props["ingredientSearchRadius"] = J(F("type", "number"), F("minimum", 3), F("maximum", 999), F("description", "Ingredient search radius in cells. 100 or more means unlimited and is stored as 999."));
            props["allowedSkillMin"] = Int("Minimum allowed pawn skill.", 0, 20);
            props["allowedSkillMax"] = Int("Maximum allowed pawn skill.", 0, 20);
            props["storeModeDefName"] = J(F("type", "string"), F("description", "BillStoreModeDef defName from search_defs kind=billStoreMode. SpecificStockpile also requires storeZoneId."), F("examples", A("DropOnFloor", "BestStockpile", "SpecificStockpile")));
            props["storeZoneId"] = Str("Stockpile zone id from list_zones. Required only when storeModeDefName is SpecificStockpile.");
            props["worker"] = Str("Who may do it: anyone, slaves, mechs, nonMechs, or one colonist's pawn id. One pawn does it whatever the skill range says. A bill shows worker only when it is restricted.");
        }

        private static Dictionary<string, object> Input(params ToolProperty[] properties)
        {
            return Input(null, properties);
        }

        private static Dictionary<string, object> CaravanDraftInput(bool write)
        {
            var props = MapProperty();
            props["pawnIds"] = J(F("type", "array"), F("minItems", 1), F("maxItems", 100),
                F("items", Str("A pawn id from get_caravan_candidates.")));
            props["supplies"] = J(F("type", "array"), F("maxItems", 100),
                F("items", ObjectSchema(J(F("id", Str("Supply group id from get_caravan_candidates.")),
                    F("count", Int("Units to pack.", 0, int.MaxValue))), "id", "count")));
            props["targetId"] = Int("Destination world object from list_world: a settlement, site, home, or peace talks. The caravan only travels there; give it an arrival action with set_caravan_route once it is on the world map. Omit on reform to retain the previous route.", 0, int.MaxValue);
            if (write)
            {
                props["expectedRevision"] = Str("Revision from preview_caravan_draft.");
                props["requestId"] = SafeRetry();
            }
            return ObjectSchema(props, write ? new[] { "mapId", "pawnIds", "expectedRevision", "expectedLoadId" } : new[] { "pawnIds" });
        }

        private static Dictionary<string, object> LaunchInput(bool write)
        {
            var props = MapProperty();
            props["podIds"] = J(F("type", "array"), F("maxItems", 100), F("items", Str("A pod or shuttle id from preview_launch.")));
            props["caravanId"] = Int("Instead of podIds: a caravan with a shuttle, from list_caravans.", 0, int.MaxValue);
            props["pawnIds"] = J(F("type", "array"), F("maxItems", 100), F("items", Str("A pawn id from preview_launch view pawns.")));
            props["supplies"] = J(F("type", "array"), F("maxItems", 100),
                F("items", ObjectSchema(J(F("id", Str("Supply id from preview_launch view supplies.")), F("count", Int("Units to load.", 1, int.MaxValue))), "id", "count")));
            props["targetId"] = Int("World object to fly to, from list_world.", 0, int.MaxValue);
            props["tile"] = Str("Or a tile id to fly to.");
            if (!write)
            {
                props["view"] = EnumString("List what can go aboard podIds.", "pawns", "supplies");
                props["limit"] = Limit().Schema;
                props["cursor"] = Cursor().Schema;
                return ObjectSchema(props);
            }
            props["action"] = EnumString("What to do with the pods.", "load", "launch", "cancel");
            props["arrival"] = Str("With launch: the arrival to use, as preview_launch gives it. Needed when there is more than one.");
            props["x"] = Int("Landing cell, for an arrival with needsCell.", 0, 1000);
            props["z"] = Int("Landing cell.", 0, 1000);
            props["leaveBehind"] = Bool("true to launch before everything is aboard.");
            props["loseContents"] = Bool("true for an arrival with loses: everything aboard is lost, or people go with a gift.");
            props["declareWar"] = Bool("true for an arrival with war: it attacks a faction that is not hostile.");
            props["requestId"] = SafeRetry();
            return ObjectSchema(props, "action", "expectedLoadId");
        }

        private static Dictionary<string, object> SettleInput()
        {
            return ObjectSchema(J(
                F("id", Int("Caravan id from list_caravans.", 0, int.MaxValue)),
                F("confirm", Bool("true to found the colony. Left out, the call is refused and says what settling does.")),
                F("requestId", RequestIdProperty()),
                F("waitSeconds", OperationWaitSeconds())), "id", "expectedLoadId");
        }

        private static Dictionary<string, object> CaravanRouteInput(bool write)
        {
            string[] required = write ? new[] { "id", "action", "expectedLoadId" } : new[] { "id", "action" };
            var schema = Input(required,
                Prop("id", Int("Caravan id from list_caravans.", 0, int.MaxValue)),
                Prop("targetId", Int("World object id from list_world. For every action but travel and settle.", 0, int.MaxValue)),
                Prop("tile", Str("With action travel or settle: a tile id, as list_world and list_caravans give it.")),
                Prop("action", EnumString("What the caravan should do on arrival. peaceTalks starts the talks at a peace talks site: the game settles them at once by the caravan's best negotiator, and a disaster is an ambush. giveGifts goes to a hostile settlement and waits there; then give with commit_trade and gift true. travel only goes to tile. " + (write ? "To found a colony, travel there, then use settle_caravan." : "settle checks founding a colony on tile."), write ? CaravanActions.Orders : CaravanActions.Previews)));
            if (write)
            {
                var properties = (Dictionary<string, object>)schema["properties"];
                properties["declareWar"] = Bool("true to attack a settlement whose faction is not hostile, or enter a site where that counts as an attack: it starts a war. preview_caravan_route gives the goodwill it costs.");
                properties["requestId"] = SafeRetry();
            }
            return schema;
        }

        private static Dictionary<string, object> Required(ToolProperty requiredProperty, params ToolProperty[] optionalProperties)
        {
            return Input(new[] { requiredProperty.Name }, new[] { requiredProperty }.Concat(optionalProperties).ToArray());
        }

        private static Dictionary<string, object> RequiredWithMap(params ToolProperty[] properties)
        {
            return InputWithOptionalMap(true, properties.Select(property => property.Name).ToArray(), properties);
        }

        private static Dictionary<string, object> RequiredOnly(params ToolProperty[] properties)
        {
            return InputWithOptionalMap(false, properties.Select(property => property.Name).ToArray(), properties);
        }

        private static Dictionary<string, object> InputWithOptionalMap(bool includeMapId, string[] required, params ToolProperty[] properties)
        {
            Dictionary<string, object> props = includeMapId ? MapProperty() : new Dictionary<string, object>();
            foreach (ToolProperty property in properties)
            {
                props[property.Name] = property.Schema;
            }
            return ObjectSchema(props, required);
        }

        private static Dictionary<string, object> Input(string[] required, params ToolProperty[] properties)
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            foreach (ToolProperty property in properties)
            {
                props[property.Name] = property.Schema;
            }
            return ObjectSchema(props, required ?? new string[0]);
        }

        private static Dictionary<string, object> ObjectSchema(Dictionary<string, object> properties, params string[] required)
        {
            return J(
                F("type", "object"),
                F("properties", properties),
                F("required", required),
                F("additionalProperties", false));
        }

        private static ToolProperty Prop(string name, Dictionary<string, object> schema)
        {
            return new ToolProperty(name, schema);
        }

        // The read controls. Each tool offers only those its handler reads, so none sits unused in
        // the tool list.
        private static ToolProperty MapId()
        {
            return Prop("mapId", Str("Defaults to the current map."));
        }

        private static ToolProperty Detail()
        {
            return Prop("detail", EnumString("Defaults to summary; full adds every include section.", "summary", "normal", "full"));
        }

        // The bridge refuses a section not listed here.
        private static ToolProperty Include(params string[] sections)
        {
            return Prop("include", J(F("type", "array"), F("items", J(F("type", "string"), F("enum", sections))), F("description", "Extra sections to add.")));
        }

        private static ToolProperty Limit()
        {
            return Prop("limit", Int("Page size; defaults to 50.", 1, 200));
        }

        private static ToolProperty Cursor()
        {
            return Prop("cursor", J(F("type", "integer"), F("minimum", 0), F("description", "nextCursor from the previous page.")));
        }

        private static Dictionary<string, object> MapProperty()
        {
            return J(F("mapId", Str("Defaults to the current map.")));
        }

        // A property, so the tool list built in a field initializer above never finds it unset.
        private static string[] PawnSections
        {
            get { return new[] { "inspectText", "needs", "thoughts", "health", "skills", "work", "assignments", "training", "gear", "relations", "bio", "log", "animal" }; }
        }

        // Only the four list tools that can answer with ids alone take idsOnly.
        private static ToolProperty IdsOnly()
        {
            return Prop("idsOnly", Bool("Return only ids."));
        }

        // Tools that page but read no map, detail, or sections.
        private static Dictionary<string, object> PagedInput()
        {
            return Input(Limit(), Cursor());
        }

        private static Dictionary<string, object> Str(string description)
        {
            return J(F("type", "string"), F("description", description));
        }

        private static Dictionary<string, object> Bool(string description)
        {
            return J(F("type", "boolean"), F("description", description));
        }

        private static Dictionary<string, object> Int(string description, int minimum, int maximum)
        {
            return J(F("type", "integer"), F("minimum", minimum), F("maximum", maximum), F("description", description));
        }

        private static Dictionary<string, object> EnumString(string description, params string[] values)
        {
            return J(F("type", "string"), F("enum", values), F("description", description));
        }

        private static Dictionary<string, object> ScheduleAssignments()
        {
            return J(
                F("type", "array"),
                F("minItems", 1),
                F("description", "Required when assignmentKind is schedule. Ranges are half-open, non-overlapping, and use hours 0 through 24."),
                F("items", J(
                    F("type", "object"),
                    F("properties", J(
                        F("startHour", Int("Inclusive start hour from 0 to 23.", 0, 23)),
                        F("endHour", Int("Exclusive end hour from 1 to 24.", 1, 24)),
                        F("assignmentDefName", Str("TimeAssignmentDef defName, such as Anything, Work, Joy, Sleep, or Meditate.")))),
                    F("required", A("startHour", "endHour", "assignmentDefName")),
                    F("additionalProperties", false))));
        }

        private static Dictionary<string, object> TrainingAssignments()
        {
            return J(
                F("type", "array"),
                F("minItems", 1),
                F("description", "Training desired-state changes for one colony animal."),
                F("items", J(
                    F("type", "object"),
                    F("properties", J(
                        F("trainableDefName", Str("TrainableDef defName, such as Tameness, Obedience, or Release.")),
                        F("wanted", Bool("Whether this trainable should be wanted.")))),
                    F("required", A("trainableDefName", "wanted")),
                    F("additionalProperties", false))));
        }

        private static Dictionary<string, object> DesignateAnimalInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["pawnId"] = Str("Animal pawn ThingID or load id.");
            props["action"] = AnimalDesignationAction();
            props["accept"] = Bool("Slaughter or release an animal that belongs to another faction, which costs goodwill.");
            return ObjectSchema(props, "pawnId", "action");
        }

        private static Dictionary<string, object> AnimalDesignationAction()
        {
            return EnumString("Animal designation action. none clears any of the others.", "hunt", "tame", "slaughter", "release", "none");
        }

        private static Dictionary<string, object> DefKind()
        {
            return J(
                F("type", "string"),
                F("description", "Def type without the Def suffix, an alias such as research, or all."),
                F("examples", A("thing", "hediff", "ability", "trainable", "billStoreMode", "billRepeatMode", "timeAssignment", "all")));
        }

        private static Dictionary<string, object> BuildingCategory()
        {
            return J(
                F("type", "string"),
                F("description", "Optional building category or defName substring. Known categories: production, power, bed, storage."),
                F("examples", A("production", "power", "bed", "storage", "Shelf")));
        }

        private static Dictionary<string, object> FreeForInput()
        {
            return Str("Only the colony's places with room for someone. A kind (" + string.Join(", ", ReadShape.SleeperKinds)
                + ") finds beds they would take without an order, and bed.free says how many more would; patient means a medical bed. "
                + "A pawn's id finds any building it owns, can be assigned or would use, and freeFor in the row says how and what is wrong.");
        }

        private static Dictionary<string, object> PawnFilter()
        {
            return EnumString("Pawns to list. core (the default) is colonists, slaves and prisoners; colony adds the colony's animals, mechs and ghouls; guests includes visitors; held is only pawns inside something (a casket, pod, holding platform or someone's arms); staying is everyone here only for a quest, lodgers among the colonists too.", ReadShape.PawnFilters);
        }

        private static IEnumerable<string> PathCaptures(string template)
        {
            foreach (string segment in template.Split('/'))
            {
                if (segment.Length > 2 && segment[0] == '{' && segment[segment.Length - 1] == '}')
                {
                    yield return segment.Substring(1, segment.Length - 2);
                }
            }
        }

        private static bool SchemaHasProperty(Dictionary<string, object> schema, string name)
        {
            object properties;
            if (schema == null || !schema.TryGetValue("properties", out properties))
            {
                return false;
            }
            Dictionary<string, object> typed = properties as Dictionary<string, object>;
            return typed != null && typed.ContainsKey(name);
        }

        private static object[] A(params object[] items)
        {
            return items;
        }

        private static KeyValuePair<string, object> F(string name, object value)
        {
            return new KeyValuePair<string, object>(name, value);
        }

        private static Dictionary<string, object> J(params KeyValuePair<string, object>[] fields)
        {
            Dictionary<string, object> json = new Dictionary<string, object>();
            foreach (KeyValuePair<string, object> field in fields)
            {
                json[field.Key] = field.Value;
            }
            return json;
        }

        // The largest raid spawn_test_incident fires: TestIncidentService.MaxRaidPoints.
        private const int MaxTestRaidPoints = 10000;
        // TestSpawns.MaxCount and MaxAge.
        private const int MaxTestCount = 1000;
        private const int MaxTestAge = 100;
        private const int MaxCellCoordinate = 1000;

        private static Dictionary<string, object> SpawnTestIncidentInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["kind"] = EnumString("Incident to fire.", "orbitalTrader", "traderCaravan", "raid", "kidnapRaid", "fire", "solarFlare", "wandererJoin", "incident", "mentalBreak", "wound", "thing", "pawn", "quest", "birthday", "favor", "need", "hediff", "title");
            props["traderKind"] = Str("Optional TraderKindDef defName for orbitalTrader (an orbital kind) or traderCaravan; the game picks one when omitted.");
            props["points"] = Int("Optional points for raid, kidnapRaid or incident; defaults to the storyteller's points now.", 1, MaxTestRaidPoints);
            props["x"] = Int("Cell x for fire, thing or pawn; give with z.", 0, MaxCellCoordinate);
            props["z"] = Int("Cell z for fire, thing or pawn; give with x.", 0, MaxCellCoordinate);
            props["incidentDef"] = Str("For incident: the IncidentDef defName.");
            props["caravanId"] = Str("For incident: fire it on this caravan instead of the map, such as CaravanMeeting.");
            props["pawnId"] = Str("For mentalBreak, wound, birthday, favor, need, hediff and title: the pawn's id.");
            props["stateDef"] = Str("For mentalBreak: a MentalStateDef defName; defaults to Wander_Sad.");
            props["def"] = Str("For thing a ThingDef, for pawn a PawnKindDef, for quest a QuestScriptDef, for need a NeedDef, for hediff a HediffDef, for title a RoyalTitleDef.");
            props["stuff"] = Str("For thing: the material's ThingDef; defaults to the game's default.");
            props["count"] = Int("For thing the stack, for quest its points, for favor the honor, for need the percent, for hediff its severity in percent.", 0, MaxTestCount);
            props["age"] = Int("For pawn: age in years.", 0, MaxTestAge);
            props["requestId"] = SafeRetry();
            return ObjectSchema(props, "kind");
        }

        private static Dictionary<string, object> TradePreviewInput()
        {
            return Input(MapId(), Limit(), Cursor(),
                Prop("traderId", Str("Trader from preview_trade's list: a ship's id (PassingShip_N) or name, a trader pawn's id, or the id of a visited settlement or met caravan (WorldObject_N). Omit to list traders.")),
                Prop("negotiatorId", Str("Optional colonist id to negotiate; defaults to the best able colonist by trade price improvement.")),
                Prop("query", Str("Optional text matched against tradeable defName and label.")),
                Prop("gift", Bool("True to preview giving goods for goodwill instead of trading.")));
        }

        // The most lines commit_trade takes: TradeDeals.MaxLines.
        private const int MaxTradeLines = 50;

        private static Dictionary<string, object> TradeCommitInput()
        {
            Dictionary<string, object> props = MapProperty();
            props["traderId"] = Str("Trader id from preview_trade.");
            props["negotiatorId"] = Str("Colonist id to negotiate; defaults to the best able colonist, as preview_trade reports. Required for a trader that pays royal favor, which goes to this colonist.");
            props["lines"] = J(F("type", "array"), F("minItems", 1), F("maxItems", MaxTradeLines),
                F("items", ObjectSchema(J(
                    F("thing", Str("A tradeable's def, or its id when several share a def, from preview_trade.")),
                    F("count", J(F("type", "integer"), F("description", "Positive buys from the trader; negative sells to it; never 0. In a gift, the positive number to give.")))), "thing", "count")));
            props["gift"] = Bool("True to give the lines away for goodwill, with nothing in return. Silver can be given.");
            props["requestId"] = SafeRetry();
            return ObjectSchema(props, "traderId", "lines", "expectedLoadId");
        }

        // The most lines drop_caravan_cargo takes: CaravanCargo.MaxLines.
        private const int MaxCargoLines = 50;

        // The most caravans or pawns order_caravan takes: CaravanOrders.MaxListed.
        private const int MaxCaravanMembers = 100;

        private static Dictionary<string, object> OrderCaravanInput()
        {
            Dictionary<string, object> props = J(
                F("id", Int("Caravan id from list_caravans.", 0, int.MaxValue)),
                F("action", EnumString("The order.", "pause", "resume", "stop", "merge", "split", "press", "equip", "unequip")),
                F("pawnId", Str("For equip: the member who gets the item, from list_caravans.")),
                F("thing", Str("For equip and unequip: the id of a weapon or apparel, from list_caravans include gear (worn or held) or inventory (cargo).")),
                F("accept", Bool("For equip: go ahead with a weapon that bonds to whoever takes it, after a refusal that says so.")),
                F("button", Str("For press: the button's label, from list_caravans.")),
                F("caravanIds", J(F("type", "array"), F("minItems", 1), F("maxItems", MaxCaravanMembers),
                    F("items", Int("For merge: a caravan that joins this one.", 0, int.MaxValue)))),
                F("pawnIds", J(F("type", "array"), F("minItems", 1), F("maxItems", MaxCaravanMembers),
                    F("items", Str("For split: a person or animal who leaves, from list_caravans.")))),
                F("lines", J(F("type", "array"), F("minItems", 1), F("maxItems", MaxCargoLines),
                    F("items", ObjectSchema(J(
                        F("thing", Str("For split: the goods' def, or id when several rows share a def, from list_caravans.")),
                        F("count", Int("How many the new caravan takes.", 1, int.MaxValue))), "thing", "count")))),
                F("requestId", SafeRetry()));
            AddAims(props);
            return ObjectSchema(props, "id", "action", "expectedLoadId");
        }

        private static Dictionary<string, object> DropCargoInput()
        {
            Dictionary<string, object> props = J(
                F("id", Int("Caravan id from list_caravans.", 0, int.MaxValue)),
                F("lines", J(F("type", "array"), F("minItems", 1), F("maxItems", MaxCargoLines),
                    F("items", ObjectSchema(J(
                        F("thing", Str("The goods' def, or id when several rows share a def, from list_caravans.")),
                        F("count", Int("How many to destroy.", 1, int.MaxValue))), "thing", "count")))),
                F("destroy", Bool("True to destroy the goods for good. Without it nothing is dropped and the loss is described.")),
                F("requestId", SafeRetry()));
            return ObjectSchema(props, "id", "lines", "expectedLoadId");
        }
    }
}
