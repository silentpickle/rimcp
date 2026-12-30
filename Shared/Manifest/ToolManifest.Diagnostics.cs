#nullable disable
using System.Collections.Generic;

namespace RiMCP.Shared
{
    internal static partial class ToolManifest
    {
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
    }
}
