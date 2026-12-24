using System;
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
        // The corpse's own tabs: Health as it was at death, Character, Gear, Social, and the rest by name.
        private static readonly Section[] Sections =
        {
            new Section("health", "health", pawn => PawnReadService.SerializeHealth(pawn, ReadDetail.Normal)),
            new Section("skills", "skills", PawnReadService.SerializeSkills),
            new Section("skills", "traits", PawnReadService.SerializeTraits),
            new Section("skills", "backstory", PawnDetails.Backstory),
            new Section("gear", "gear", PawnReadService.SerializeGear),
            new Section("gear", "inventory", PawnReadService.SerializeInventory),
            new Section("relations", "relations", PawnReadService.SerializeRelations),
            new Section("bio", "bio", PawnBio.Describe, true),
            new Section("log", "log", ColonyLogReadService.ForPawn, true),
        };

        // By the person's id or their corpse's. Null when nobody dead has the id, or their corpse lies
        // where the player can't see.
        public static object Describe(string id, ReadRequest request)
        {
            foreach (Map map in Find.Maps)
            {
                Corpse corpse = CorpseOf(map, id);
                if (corpse != null)
                {
                    return Hidden(map, corpse) ? null : WithTabs(Row(corpse.InnerPawn, Body(map, corpse)), corpse.InnerPawn, request);
                }
            }
            Pawn gone = Find.WorldPawns.AllPawnsDead.FirstOrDefault(pawn => pawn.HasId(id));
            return gone == null ? null : Row(gone, null);
        }

        internal static string Note(bool hasCorpse)
        {
            return hasCorpse
                ? "This pawn is dead. corpse says where the body lies; include health, skills, gear, relations, bio or log for what its tabs show."
                : "This pawn is dead, and the body is on no loaded map.";
        }

        private static bool Hidden(Map map, Corpse corpse)
        {
            return corpse.PositionHeld.Fogged(map) || HeldContents.Unknown(corpse.ParentHolder as Building_Casket);
        }

        private static Dictionary<string, object> WithTabs(Dictionary<string, object> row, Pawn pawn, ReadRequest request)
        {
            foreach (Section section in Sections.Where(section => section.Asked(request)))
            {
                row[section.Field] = section.Read(pawn);
            }
            return row;
        }

        // Lying on the map, or in a grave, a container or someone's arms.
        private static Corpse CorpseOf(Map map, string id)
        {
            var corpses = new List<Corpse>();
            ThingOwnerUtility.GetAllThingsRecursively(map, ThingRequest.ForGroup(ThingRequestGroup.Corpse), corpses, allowUnreal: false);
            return corpses.FirstOrDefault(corpse => corpse.InnerPawn != null && (corpse.InnerPawn.HasId(id) || corpse.HasId(id)));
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

        // One field of the reply, the include that asks for it, and whether only its name does.
        private sealed class Section
        {
            private readonly string include;
            private readonly bool byNameOnly;
            public readonly string Field;
            public readonly Func<Pawn, object> Read;

            public Section(string include, string field, Func<Pawn, object> read, bool byNameOnly = false)
            {
                this.include = include;
                this.byNameOnly = byNameOnly;
                Field = field;
                Read = read;
            }

            public bool Asked(ReadRequest request)
            {
                return byNameOnly ? request.Include.Contains(include) : request.Wants(include);
            }
        }
    }
}
