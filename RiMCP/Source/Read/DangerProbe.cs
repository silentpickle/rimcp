using System.Collections.Generic;
using Verse;

namespace RiMCP.Read
{
    // One kind of danger beyond the snapshot's own counts: it reads what it needs from the map
    // once, and makes its row from what it read. Read and AddRows are split so a check can set a
    // probe's findings by hand and test its row without a map.
    internal abstract class DangerProbe
    {
        // Examples named in each row.
        protected const int MaxExamples = 5;

        public abstract void Read(Map map, IList<Pawn> core, FoodSummary food);

        public abstract void AddRows(List<Dictionary<string, object>> rows);
    }
}
