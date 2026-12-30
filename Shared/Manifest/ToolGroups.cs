#nullable disable

namespace RiMCP.Shared
{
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
}
