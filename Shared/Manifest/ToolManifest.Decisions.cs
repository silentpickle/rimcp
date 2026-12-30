#nullable disable
using System.Collections.Generic;

namespace RiMCP.Shared
{
    internal static partial class ToolManifest
    {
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
    }
}
