using System.Collections.Generic;
using System.Linq;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // Whether a letter waits for an answer: a choice letter with options beyond Close and the
    // look-only ones (a joiner, refugee or ransom offer). A plain StandardLetter is a ChoiceLetter
    // too, but offers only Close and Jump to location. Advance watchers read every letter each
    // frame, so each letter is classified once, when first seen, and forgotten once it is gone.
    internal static class ChoiceLetterCache
    {
        private static readonly Dictionary<Letter, bool> known = new Dictionary<Letter, bool>();

        public static bool Answerable(Letter letter)
        {
            if (!known.TryGetValue(letter, out bool answerable))
            {
                answerable = Classify(letter);
                known[letter] = answerable;
            }
            return answerable;
        }

        // Drops letters no longer on the stack, so the cache does not grow over a long game.
        public static void Keep(ICollection<Letter> stack)
        {
            foreach (Letter gone in known.Keys.Where(letter => !stack.Contains(letter)).ToList())
            {
                known.Remove(gone);
            }
        }

        private static bool Classify(Letter letter)
        {
            ChoiceLetter choice = letter as ChoiceLetter;
            if (choice == null || !letter.CanShowInLetterStack)
            {
                return false;
            }
            return LetterChoices.Answerable(LetterChoices.Of(choice));
        }
    }
}
