using System.Collections.Generic;
using System.Linq;

namespace RiMCP.Command
{
    // What an answer gives besides its option. A dialog says which of these it takes; most take none.
    internal sealed class DialogInput
    {
        public const string NamesField = "names";
        public const string PicksField = "picks";
        public const string RolePawnsField = "rolePawns";
        public const string SpectatorIdsField = "spectatorIds";
        public const string LabelField = "label";

        public static readonly DialogInput None = new DialogInput();

        public string[] Names;
        public string[] Picks;
        public string[] RolePawns;
        public string[] SpectatorIds;
        // For a window known by what it draws: the control's text, and what to give it.
        public string[] Label;
        public string[] Set;

        // The inputs given, as answer_dialog names them.
        public IEnumerable<string> Given()
        {
            return Fields().Where(field => field.Value != null).Select(field => field.Key);
        }

        // The first input given that a dialog taking only these has no use for, or null.
        public string Unwanted(string[] takes)
        {
            return Given().FirstOrDefault(field => takes == null || !takes.Contains(field));
        }

        // How the agent log and the reply tell this answer from one that gives nothing else.
        public string Suffix()
        {
            return string.Concat(Fields().Where(field => field.Value != null)
                .Select(field => " with " + field.Key + " " + string.Join(", ", field.Value)).ToArray());
        }

        // As one value, so a retry with other inputs is told from the same one.
        public string Key()
        {
            return string.Join("\n", Fields().Where(field => field.Value != null)
                .Select(field => field.Key + "\t" + string.Join("\t", field.Value)).ToArray());
        }

        private IEnumerable<KeyValuePair<string, string[]>> Fields()
        {
            yield return new KeyValuePair<string, string[]>(NamesField, Names);
            yield return new KeyValuePair<string, string[]>(PicksField, Picks);
            yield return new KeyValuePair<string, string[]>(RolePawnsField, RolePawns);
            yield return new KeyValuePair<string, string[]>(SpectatorIdsField, SpectatorIds);
            yield return new KeyValuePair<string, string[]>(LabelField, Label);
            yield return new KeyValuePair<string, string[]>(DrawnValue.Field, Set);
        }
    }
}
