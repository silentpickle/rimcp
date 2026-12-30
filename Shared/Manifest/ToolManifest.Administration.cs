#nullable disable
using System.Collections.Generic;

namespace RiMCP.Shared
{
    internal static partial class ToolManifest
    {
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
    }
}
