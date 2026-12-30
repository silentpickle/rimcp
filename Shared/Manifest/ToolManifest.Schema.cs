#nullable disable
using System.Collections.Generic;
using System.Linq;

namespace RiMCP.Shared
{
    internal static partial class ToolManifest
    {
        private static Dictionary<string, object> RequestIdProperty()
        {
            return J(F("type", "string"), F("maxLength", RequestIdShape.MaxLength), F("description", "Optional id for safe retries."));
        }

        private static Dictionary<string, object> StrArray(string description)
        {
            return J(F("type", "array"), F("items", J(F("type", "string"))), F("maxItems", 50), F("description", description));
        }

        private static Dictionary<string, object> StringItems(string itemDescription, int maxItems)
        {
            return J(F("type", "array"), F("items", J(F("type", "string"), F("description", itemDescription))), F("maxItems", maxItems));
        }

        private static Dictionary<string, object> SafeRetry()
        {
            return J(F("type", "string"), F("maxLength", RequestIdShape.MaxLength), F("description", "Optional id for safe retries: a repeat returns the first result without acting again." + RetryWindow));
        }

        private static Dictionary<string, object> OperationWaitSeconds()
        {
            return J(F("type", "number"), F("minimum", 0), F("maximum", 30), F("description", "Seconds to wait for it to finish before replying."));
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

        // How long a requestId is remembered: CommandReceipts.MaxReceipts in the loaded game.
        private const string RetryWindow = " The last 64 calls given a requestId in the loaded game are remembered.";

        private static Dictionary<string, object> WaitSeconds()
        {
            return J(F("type", "number"), F("minimum", 0), F("maximum", 90), F("description", "Seconds to wait for the run to end before replying. A window that pauses the game ends the run at once, so a long wait no longer hangs on a dialog. Keep it below your client's tool timeout."));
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

        private static Dictionary<string, object> Input(params ToolProperty[] properties)
        {
            return Input(null, properties);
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
    }
}
