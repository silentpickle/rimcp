#nullable disable
using System.Collections.Generic;

namespace RiMCP.Shared
{
    internal static partial class ToolManifest
    {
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
    }
}
