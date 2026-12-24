using System.Collections.Generic;
using RimWorld;
using RiMCP.Util;
using Verse;

namespace RiMCP.Read
{
    // What the Art and Book tabs say of a thing.
    internal static class ArtRead
    {
        // Null for a thing with nothing depicted on it, whose Art tab the game hides.
        public static Dictionary<string, object> Art(Thing thing)
        {
            CompArt art = ArtOf(thing);
            return art == null || !art.Active ? null : Dto.Obj(
                Dto.Field("title", GameText.Clean(art.Title)),
                Dto.Field("author", GameText.Clean(art.AuthorName.Resolve())),
                Dto.Field("depicts", GameText.Clean(art.GenerateImageDescription().Resolve())));
        }

        // A packed sculpture has the tab of the one inside.
        private static CompArt ArtOf(Thing thing)
        {
            return thing.GetInnerIfMinified()?.TryGetComp<CompArt>();
        }

        // The description holds the blurb with what reading gives or risks, as the tab lists them.
        public static Dictionary<string, object> Book(Thing thing)
        {
            Book book = thing as Book;
            return book == null ? null : Dto.Obj(
                Dto.Field("title", GameText.Clean(book.Title)),
                Dto.Field("text", GameText.Clean(book.DescriptionDetailed)));
        }
    }
}
