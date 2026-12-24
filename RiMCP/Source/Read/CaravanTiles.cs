using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using RiMCP.Bridge;
using RiMCP.Command;
using RiMCP.Util;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RiMCP.Read
{
    // Sending a caravan to a tile with nothing on it, and whether it can found a colony there.
    // Why: docs/DESIGN.md#settling
    internal static class CaravanTiles
    {
        public const string Travel = "travel";
        public const string Settle = "settle";
        private const int NearbyRings = 3;
        private const int MaxNearby = 5;
        private const BindingFlags Private = BindingFlags.Static | BindingFlags.NonPublic;
        private static readonly MethodInfo Descriptions = typeof(SettlementProximityGoodwillUtility).GetMethod("GetConfirmationDescriptions", Private);
        private static readonly MethodInfo Effects = typeof(SettlementProximityGoodwillUtility).GetMethod("GetConfirmationEffects", Private);

        public static bool Takes(string action)
        {
            return action == Travel || action == Settle;
        }

        public static Dictionary<string, object> Preview(Caravan caravan, string action, string tileText)
        {
            PlanetTile tile = action == Settle && tileText == null ? caravan.Tile : RequireTile(tileText);
            CaravanService.RouteEstimate estimate = CaravanService.EstimateRoute(caravan, tile);
            string refusal = action == Settle ? SettleRefusal(tile) : null;
            var result = Dto.Obj(
                Dto.Field("caravanId", caravan.ID),
                Dto.Field("targetTile", ReadUtil.TileId(tile)),
                Dto.Field("action", action),
                Dto.Field("accepted", refusal == null && estimate != null),
                Dto.Field("reason", refusal ?? (estimate == null ? "No caravan route to that tile." : null)),
                Dto.Field("estimatedTravelTicks", estimate?.Ticks),
                Dto.Field("food", estimate?.Food),
                Dto.Field("immobilizedByMass", caravan.ImmobilizedByMass));
            if (action == Settle)
            {
                result["caravanIsThere"] = caravan.Tile == tile;
                result["site"] = DescribeTile(tile);
                result["warnings"] = Warnings(tile);
                result["canSettleNearby"] = refusal == null ? null : NearbySites(tile);
            }
            return result;
        }

        public static PlanetTile RequireTile(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || !KnownLayer(text) || !PlanetTile.TryParse(text, out PlanetTile tile) || tile.tileId >= tile.Layer.TilesCount)
            {
                throw new BridgeException(HttpStatus.BadRequest, "Give a tile id, as list_world and list_caravans show it.");
            }
            return tile;
        }

        // "123" is a surface tile; "123,1" names a planet layer, which the game looks up without a check.
        private static bool KnownLayer(string text)
        {
            int comma = text.IndexOf(',');
            return comma < 0 || int.TryParse(text.Substring(comma + 1), out int layer) && Find.WorldGrid.PlanetLayers.ContainsKey(layer);
        }

        // Why no colony can be founded on a tile, by the checks behind the game's Settle button, or null.
        public static string SettleRefusal(PlanetTile tile)
        {
            var reason = new StringBuilder();
            if (!TileFinder.IsValidTileForNewSettlement(tile, reason))
            {
                return reason.Length > 0 ? GameText.Clean(reason.ToString()) : "The game does not allow a settlement on that tile.";
            }
            if (!SettleUtility.PlayerSettlementsCountLimitReached)
            {
                return null;
            }
            string key = Prefs.MaxNumberOfPlayerSettlements > 1 ? "CommandSettleFailReachedMaximumNumberOfBases" : "CommandSettleFailAlreadyHaveBase";
            return GameText.Clean(key.Translate().Resolve());
        }

        // What the game's own confirmation would say about settling there, such as factions living near.
        public static string[] Warnings(PlanetTile tile)
        {
            if (Descriptions == null || Effects == null)
            {
                throw new BridgeException(HttpStatus.Conflict, "This game build hides its settling warnings, so settling is left to the player.");
            }
            var said = ((IEnumerable<TaggedString>)Descriptions.Invoke(null, new object[] { tile, null })).Select(text => text.Resolve()).ToList();
            var effects = (IEnumerable<string>)Effects.Invoke(null, new object[] { tile, false });
            return said.Concat(effects).Select(GameText.Clean).ToArray();
        }

        private static object[] NearbySites(PlanetTile start)
        {
            Func<PlanetTile, IEnumerable<PlanetTile>> neighbors = tile =>
            {
                var around = new List<PlanetTile>();
                Find.WorldGrid.GetTileNeighbors(tile, around);
                return around;
            };
            return Nearest(start, neighbors, tile => SettleRefusal(tile) == null, NearbyRings, MaxNearby)
                .Select(tile => (object)DescribeTile(tile)).ToArray();
        }

        // The first tiles accepted around a start, ring by ring, without the start itself.
        internal static List<T> Nearest<T>(T start, Func<T, IEnumerable<T>> neighbors, Func<T, bool> accept, int rings, int max)
        {
            var seen = new HashSet<T> { start };
            var found = new List<T>();
            var ring = new List<T> { start };
            for (int i = 0; i < rings && found.Count < max; i++)
            {
                ring = ring.SelectMany(neighbors).Where(seen.Add).ToList();
                found.AddRange(ring.Where(accept).Take(max - found.Count));
            }
            return found;
        }

        private static Dictionary<string, object> DescribeTile(PlanetTile planet)
        {
            Tile tile = planet.Tile;
            return Dto.Obj(
                Dto.Field("tile", ReadUtil.TileId(planet)),
                Dto.Field("biome", tile.PrimaryBiome.LabelCap.Resolve()),
                Dto.Field("hilliness", tile.hilliness.ToString()),
                Dto.Field("growingDays", planet.LayerDef.SurfaceTiles ? SiteSearch.GrowingDays(planet) : (int?)null));
        }
    }
}
