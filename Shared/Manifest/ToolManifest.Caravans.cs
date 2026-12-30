#nullable disable
using System.Collections.Generic;

namespace RiMCP.Shared
{
    internal static partial class ToolManifest
    {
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
