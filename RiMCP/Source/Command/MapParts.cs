using System.Collections.Generic;
using System.Linq;

namespace RiMCP.Command
{
    // Splits a map, as plain cell indexes, into parts whose cells join edge to edge. People walk that
    // way (the game takes no diagonal past a blocked corner), and power runs that way between conduits.
    internal static class MapParts
    {
        public const int Closed = -1;

        // The part each cell belongs to, or Closed for one that is not open.
        public static int[] Label(bool[] open, int width)
        {
            int[] parts = Enumerable.Repeat(Closed, open.Length).ToArray();
            int next = 0;
            for (int cell = 0; cell < open.Length; cell++)
            {
                if (open[cell] && parts[cell] == Closed)
                {
                    Flood(open, width, parts, cell, next++);
                }
            }
            return parts;
        }

        private static void Flood(bool[] open, int width, int[] parts, int start, int part)
        {
            Stack<int> pending = new Stack<int>();
            parts[start] = part;
            pending.Push(start);
            while (pending.Count > 0)
            {
                foreach (int next in Neighbours(pending.Pop(), width, open.Length).Where(cell => open[cell] && parts[cell] == Closed))
                {
                    parts[next] = part;
                    pending.Push(next);
                }
            }
        }

        public static IEnumerable<int> Neighbours(int cell, int width, int count)
        {
            int column = cell % width;
            if (column > 0) yield return cell - 1;
            if (column < width - 1) yield return cell + 1;
            if (cell >= width) yield return cell - width;
            if (cell + width < count) yield return cell + width;
        }
    }
}
