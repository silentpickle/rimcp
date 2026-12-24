using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Util;
using Verse;

namespace RiMCP.Read
{
    // The family and other ties a pawn's Social tab lists, for the people it lists them for.
    // Why: docs/DESIGN.md#family-and-other-ties
    internal static class PawnRelations
    {
        public static object Serialize(Pawn pawn)
        {
            if (pawn.relations == null)
            {
                return Array.Empty<object>();
            }
            return pawn.relations.RelatedPawns
                .Where(other => Shown(other, pawn))
                .SelectMany(other => pawn.GetRelations(other).OrderByDescending(relation => relation.importance).Select(relation => Row(relation, other)))
                .ToArray();
        }

        // SocialCardUtility.ShouldShowPawnRelations, without its development switch.
        internal static bool Shown(Pawn other, Pawn pawn)
        {
            bool gone = other.RaceProps.Animal && other.Dead && other.Corpse == null;
            if (gone || other.Name == null || other.Name.Numerical)
            {
                return false;
            }
            return other.relations.everSeenByPlayer && !other.relations.hidePawnRelations && !pawn.relations.hidePawnRelations;
        }

        private static Dictionary<string, object> Row(PawnRelationDef relation, Pawn other)
        {
            return Dto.Obj(
                Dto.Field("defName", relation.defName),
                Dto.Field("label", relation.GetGenderSpecificLabelCap(other)),
                Dto.Field("otherPawnId", ReadUtil.ThingId(other)),
                Dto.Field("otherPawn", ReadUtil.PawnName(other)),
                Dto.Field("dead", other.Dead ? (bool?)true : null));
        }
    }
}
