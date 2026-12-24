using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RiMCP.Read
{
    // How the game rates a room, as its room overlay shows it: impressiveness, wealth, space, beauty,
    // cleanliness and whatever a mod adds.
    internal static class RoomRatings
    {
        private const int Digits = 1;

        // Each rating's own words, such as "somewhat impressive"; null for the outdoors and fogged rooms.
        public static Dictionary<string, string> Words(Room room)
        {
            return Rated(room) ? Shown(room).Where(rating => rating.Words != null).ToDictionary(rating => rating.Name, rating => rating.Words) : null;
        }

        // Each rating's number with its words, for comparing rooms, and whose bedroom it is.
        public static void AddTo(Dictionary<string, object> dto, Room room)
        {
            dto["stats"] = Shown(room).ToDictionary(rating => rating.Name, rating => (object)Row(rating.Score, rating.Words));
            string[] owners = room.Owners.Select(ReadUtil.PawnName).ToArray();
            if (owners.Length > 0)
            {
                dto["owners"] = owners;
            }
        }

        internal static Dictionary<string, object> Row(float score, string words)
        {
            return Dto.Obj(Dto.Field("score", Math.Round(score, Digits)), Dto.Field("words", words));
        }

        private static bool Rated(Room room)
        {
            return room != null && !room.PsychologicallyOutdoors && !room.Fogged;
        }

        private static IEnumerable<Rating> Shown(Room room)
        {
            foreach (RoomStatDef def in DefDatabase<RoomStatDef>.AllDefsListForReading.Where(def => !def.isHidden))
            {
                float score = room.GetStat(def);
                yield return new Rating { Name = def.defName, Score = score, Words = def.GetScoreStage(score)?.label };
            }
        }

        private struct Rating
        {
            public string Name;
            public float Score;
            public string Words;
        }
    }
}
