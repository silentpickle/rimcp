using System;
using System.Collections.Generic;
using System.Linq;

namespace RiMCP.Command
{
    // How well a grid can feed what is on it, worst first.
    internal enum PowerSupply
    {
        None,
        BatteriesOnly,
        Short,
        Enough
    }

    // One building with power, as plain values. Cells are map cell indexes.
    internal sealed class PowerNode
    {
        public const int NoParent = -1;

        // The cell wires reach to or from, and every cell it stands on.
        public int Cell;
        public int[] Cells;
        // Carries power to the buildings beside it, as conduits, generators and batteries do.
        public bool Transmits;
        public bool TakesWires;
        // Which node a building that doesn't carry power is wired to.
        public int Parent = NoParent;
        public bool Generator;
        public bool Battery;
        public float Makes;
        public float Uses;
    }

    // The power grids of a map once some buildings are gone, by the game's rules: buildings that carry
    // power join edge to edge, and one that lost its wire connects to the nearest carrier in reach.
    internal sealed class PowerGrids
    {
        // How far the game reaches for a conduit (PowerConnectionMaker.BestTransmitterForConnector).
        public const int ConnectRange = 6;

        private readonly PowerNode[] nodes;
        private readonly int width;
        private readonly int[] carrierAt;
        private readonly Dictionary<int, PowerSupply> supplies;

        // The grid each building is on, or MapParts.Closed for one that is gone or has none.
        public readonly int[] GridOf;

        public PowerGrids(PowerNode[] nodes, HashSet<int> gone, int width, int cellCount)
        {
            this.nodes = nodes;
            this.width = width;
            carrierAt = Enumerable.Repeat(PowerNode.NoParent, cellCount).ToArray();
            foreach (int node in Enumerable.Range(0, nodes.Length).Where(node => nodes[node].Transmits && !gone.Contains(node)))
            {
                foreach (int cell in nodes[node].Cells)
                {
                    carrierAt[cell] = node;
                }
            }
            int[] parts = MapParts.Label(carrierAt.Select(node => node != PowerNode.NoParent).ToArray(), width);
            GridOf = Enumerable.Range(0, nodes.Length).Select(node => gone.Contains(node) ? MapParts.Closed : Grid(node, gone, parts)).ToArray();
            supplies = Enumerable.Range(0, nodes.Length).Where(node => GridOf[node] != MapParts.Closed)
                .GroupBy(node => GridOf[node], node => nodes[node])
                .ToDictionary(grid => grid.Key, grid => SupplyOf(grid.ToList()));
        }

        private int Grid(int node, HashSet<int> gone, int[] parts)
        {
            if (nodes[node].Transmits)
            {
                return parts[nodes[node].Cells[0]];
            }
            int parent = nodes[node].Parent;
            int carrier = parent != PowerNode.NoParent && !gone.Contains(parent) ? parent : NearestCarrier(nodes[node].Cell);
            return carrier == PowerNode.NoParent ? MapParts.Closed : parts[nodes[carrier].Cells[0]];
        }

        // The closest carrier with a cell in the square the game searches, by the distance to its own position.
        private int NearestCarrier(int cell)
        {
            return CellsInReach(cell).Select(near => carrierAt[near])
                .Where(node => node != PowerNode.NoParent && nodes[node].TakesWires)
                .OrderBy(node => DistanceSquared(nodes[node].Cell, cell))
                .DefaultIfEmpty(PowerNode.NoParent)
                .First();
        }

        private IEnumerable<int> CellsInReach(int cell)
        {
            int column = cell % width;
            int firstColumn = Math.Max(0, column - ConnectRange);
            int lastColumn = Math.Min(width - 1, column + ConnectRange);
            return Enumerable.Range(cell / width - ConnectRange, (2 * ConnectRange) + 1)
                .Where(row => row >= 0 && row < carrierAt.Length / width)
                .SelectMany(row => Enumerable.Range((row * width) + firstColumn, lastColumn - firstColumn + 1));
        }

        private int DistanceSquared(int a, int b)
        {
            int columns = (a % width) - (b % width);
            int rows = (a / width) - (b / width);
            return (columns * columns) + (rows * rows);
        }

        // Generators count while switched on, so a solar panel at night is still a source.
        private static PowerSupply SupplyOf(List<PowerNode> grid)
        {
            if (!grid.Any(node => node.Generator))
            {
                return grid.Any(node => node.Battery) ? PowerSupply.BatteriesOnly : PowerSupply.None;
            }
            return grid.Sum(node => node.Makes) < grid.Sum(node => node.Uses) ? PowerSupply.Short : PowerSupply.Enough;
        }

        public PowerSupply SupplyFor(int node)
        {
            return GridOf[node] == MapParts.Closed ? PowerSupply.None : supplies[GridOf[node]];
        }

        // Each building still standing that uses power and is fed worse than before, with its new supply.
        public static List<KeyValuePair<int, PowerSupply>> Losses(PowerNode[] nodes, HashSet<int> gone, PowerGrids before, PowerGrids after)
        {
            return Enumerable.Range(0, nodes.Length)
                .Where(node => !gone.Contains(node) && nodes[node].Uses > 0f && after.SupplyFor(node) < before.SupplyFor(node))
                .Select(node => new KeyValuePair<int, PowerSupply>(node, after.SupplyFor(node)))
                .OrderBy(loss => loss.Value).ToList();
        }

        // The grids with some power that these buildings stand on.
        public HashSet<int> PoweredGrids(IEnumerable<int> standing)
        {
            return new HashSet<int>(standing.Where(node => SupplyFor(node) != PowerSupply.None).Select(node => GridOf[node]));
        }

        // How many grids the powered ones these buildings stood on become, leaving out bare lengths of conduit.
        public static int PiecesLeft(PowerNode[] nodes, IEnumerable<int> removed, PowerGrids before, PowerGrids after)
        {
            HashSet<int> cut = before.PoweredGrids(removed);
            return Enumerable.Range(0, nodes.Length)
                .Where(node => cut.Contains(before.GridOf[node]) && after.GridOf[node] != MapParts.Closed && Matters(nodes[node]))
                .Select(node => after.GridOf[node]).Distinct().Count();
        }

        // The same count when it is more than there were, or null when no grid is split.
        public static int? SplitInto(PowerNode[] nodes, IEnumerable<int> removed, PowerGrids before, PowerGrids after)
        {
            int pieces = PiecesLeft(nodes, removed, before, after);
            return pieces > before.PoweredGrids(removed).Count ? pieces : (int?)null;
        }

        private static bool Matters(PowerNode node)
        {
            return node.Generator || node.Battery || node.Uses > 0f;
        }

        private static readonly Dictionary<PowerSupply, string> LossTexts = new Dictionary<PowerSupply, string>
        {
            { PowerSupply.None, "no power" },
            { PowerSupply.BatteriesOnly, "only batteries" },
            { PowerSupply.Short, "too little power" }
        };

        private static readonly Dictionary<PowerSupply, string> LossCodes = new Dictionary<PowerSupply, string>
        {
            { PowerSupply.None, "none" },
            { PowerSupply.BatteriesOnly, "batteriesOnly" },
            { PowerSupply.Short, "short" }
        };

        public static string LossCode(PowerSupply supply)
        {
            return LossCodes[supply];
        }

        // What taking buildings down does, from how many grids a split leaves (null for none) and how each building that loses out is fed.
        public static string Reason(int? splitInto, IEnumerable<PowerSupply> losses)
        {
            List<string> effects = losses.GroupBy(loss => loss).OrderBy(group => group.Key)
                .Select(group => "leaves " + group.Count() + (group.Count() == 1 ? " building" : " buildings") + " with " + LossTexts[group.Key]).ToList();
            if (splitInto.HasValue)
            {
                effects.Insert(0, "splits the power grid into " + splitInto);
            }
            return "Taking this down " + string.Join(", ", effects.ToArray()) + ". Lay a conduit around it first, or cancel the order.";
        }
    }
}
