#nullable disable
using System.Collections.Generic;

namespace RiMCP.Shared
{
    internal static partial class ToolManifest
    {
        private static Dictionary<string, object> SetMechGroupInput()
        {
            return InputWithOptionalMap(true, MechGroupKeys,
                Prop("mechanitorId", Str("The mechanitor's ThingID or load id.")),
                Prop("group", Int("The group's number from list_mech_groups, from 1.", 1, MechGroupShape.MaxGroups)),
                Prop("workMode", Str("MechWorkModeDef name from list_mech_groups, such as Work, Escort, Recharge or SelfShutdown.")),
                Prop("mechIds", StringItems("ThingID or load id of a mech this mechanitor oversees.", MechGroupShape.MaxMechs)));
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
    }
}
