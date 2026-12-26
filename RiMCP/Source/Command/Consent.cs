using RiMCP.Bridge;

namespace RiMCP.Command
{
    // Asking before a step that can't be taken back: refused with what it does until accept is true.
    internal static class Consent
    {
        public static string Ask(string consequence)
        {
            return consequence + " Send accept: true to go ahead.";
        }

        public static void Require(bool? accept, string consequence)
        {
            if (accept != true)
            {
                throw new CommandException(HttpStatus.Conflict, Ask(consequence));
            }
        }
    }
}
