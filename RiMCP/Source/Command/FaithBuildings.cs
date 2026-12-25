using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RimWorld;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // A building the colony's ideoligions have made their own, such as an altar or an ideogram with a name.
    internal sealed class FaithBuilding
    {
        public Precept_Building Precept;
        public string Name;
        public string Ideoligion;
        public string IdeoligionId;
        public bool Primary;

        public string Told
        {
            get { return Name + " of " + Ideoligion; }
        }
    }

    // Only a building placed as an ideoligion's own counts for its believers.
    // Why: docs/DESIGN.md#buildings-of-a-faith
    internal static class FaithBuildings
    {
        public static List<FaithBuilding> Of(BuildableDef def)
        {
            FactionIdeosTracker ours = ModsConfig.IdeologyActive && Faction.OfPlayerSilentFail != null ? Faction.OfPlayer.ideos : null;
            if (ours == null)
            {
                return new List<FaithBuilding>();
            }
            return ours.AllIdeos.SelectMany(ideo => ideo.PreceptsListForReading.OfType<Precept_Building>())
                .Where(precept => precept.ThingDef == def)
                .Select(precept => new FaithBuilding
                {
                    Precept = precept,
                    Name = precept.LabelCap.ToString().StripTags(),
                    Ideoligion = precept.ideo.name.StripTags(),
                    IdeoligionId = precept.ideo.id.ToString(CultureInfo.InvariantCulture),
                    Primary = precept.ideo == ours.PrimaryIdeo
                }).ToList();
        }

        // The one asked for, else the main ideoligion's, else the first. Null when no ideoligion has one.
        public static FaithBuilding Choose(List<FaithBuilding> known, string asked, string label, string field)
        {
            if (string.IsNullOrWhiteSpace(asked))
            {
                return known.FirstOrDefault(each => each.Primary) ?? known.FirstOrDefault();
            }
            FaithBuilding chosen = known.FirstOrDefault(each => Named(each, asked.Trim()));
            if (chosen == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "No ideoligion of the colony has a " + label + " for " + field + "ideoligion '" + asked + "'." +
                    (known.Count == 0 ? " Leave it out." : " Choose from " + string.Join(", ", known.Select(each => each.Told).ToArray()) + "."));
            }
            return chosen;
        }

        private static bool Named(FaithBuilding building, string asked)
        {
            return new[] { building.IdeoligionId, building.Ideoligion, building.Name }.Any(name => string.Equals(name, asked, StringComparison.OrdinalIgnoreCase));
        }

        public static string Note(List<FaithBuilding> known, FaithBuilding chosen, string label)
        {
            if (chosen == null)
            {
                return null;
            }
            string[] others = known.Where(each => each != chosen).Select(each => each.Told).ToArray();
            return "The " + label + " is " + chosen.Told + "." + (others.Length == 0 ? "" : " Give ideoligion for another: " + string.Join(", ", others) + ".");
        }

        public static object[] Rows(BuildableDef def)
        {
            List<FaithBuilding> known = Of(def);
            return known.Count == 0 ? null : known.Select(each => (object)Dto.Obj(
                Dto.Field("name", each.Name),
                Dto.Field("ideoligion", each.Ideoligion),
                Dto.Field("ideoligionId", each.IdeoligionId))).ToArray();
        }
    }
}
