using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RimWorld;
using RiMCP.Util;
using Verse;

namespace RiMCP.Read
{
    // What get_pawn says of someone dead, who is on no map's list of pawns: their corpse holds them.
    internal static class DeadPawnRead
    {
        // Null when nobody dead has the id, or their corpse lies where the player can't see.
        public static object Describe(string id)
        {
            foreach (Map map in Find.Maps)
            {
                Corpse corpse = CorpseOf(map, id);
                if (corpse != null)
                {
                    return corpse.PositionHeld.Fogged(map) ? null : Row(corpse.InnerPawn, Body(map, corpse));
                }
            }
            Pawn gone = Find.WorldPawns.AllPawnsDead.FirstOrDefault(pawn => pawn.HasId(id));
            return gone == null ? null : Row(gone, null);
        }

        internal static string Note(bool hasCorpse)
        {
            return hasCorpse
                ? "This pawn is dead. corpse says where the body lies."
                : "This pawn is dead, and the body is on no loaded map.";
        }

        // Lying on the map, or in a grave, a container or someone's arms.
        private static Corpse CorpseOf(Map map, string id)
        {
            var corpses = new List<Corpse>();
            ThingOwnerUtility.GetAllThingsRecursively(map, ThingRequest.ForGroup(ThingRequestGroup.Corpse), corpses, allowUnreal: false);
            return corpses.FirstOrDefault(corpse => corpse.InnerPawn != null && corpse.InnerPawn.HasId(id));
        }

        private static Dictionary<string, object> Row(Pawn pawn, object corpse)
        {
            return Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(pawn)),
                Dto.Field("name", ReadUtil.PawnName(pawn)),
                Dto.Field("faction", SummaryDto.FactionIdentity(pawn.Faction)),
                Dto.Field("dead", true),
                Dto.Field("corpse", corpse),
                Dto.Field("note", Note(corpse != null)));
        }

        private static Dictionary<string, object> Body(Map map, Corpse corpse)
        {
            Thing holder = corpse.Spawned ? null : corpse.ParentHolder as Thing;
            return Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(corpse)),
                Dto.Field("mapId", map.uniqueID.ToString(CultureInfo.InvariantCulture)),
                Dto.Field("position", ReadUtil.Cell(corpse.PositionHeld)),
                Dto.Field("in", holder == null ? null : Dto.Obj(
                    Dto.Field("id", ReadUtil.ThingId(holder)),
                    Dto.Field("label", holder.LabelCap.StripTags()))),
                Dto.Field("ticksSinceDeath", corpse.Age),
                Dto.Field("rotStage", corpse.GetRotStage().ToString()),
                Dto.Field("forbidden", corpse.Spawned ? (object)corpse.IsForbidden(Faction.OfPlayer) : null));
        }
    }
}
