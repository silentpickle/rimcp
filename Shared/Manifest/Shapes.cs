#nullable disable
using System.Linq;

namespace RiMCP.Shared
{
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
}
