using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace RiMCP.Command
{
    // Why ResearchProjectDef.CanStartNow is false, one reason per condition it checks, so a refusal
    // can say what to finish or build first.
    internal static class ResearchStartRefusal
    {
        private static readonly Func<ResearchProjectDef, string>[] Reasons =
        {
            Prerequisites,
            Techprints,
            Bench,
            Mechanitor,
            Analyzed,
            Inspection,
            Hidden,
        };

        public static string Describe(ResearchProjectDef project)
        {
            string[] reasons = Reasons.Select(reason => reason(project)).Where(reason => reason != null).ToArray();
            string start = ReadLabel(project) + " cannot be started now";
            return reasons.Length == 0 ? start + "." : start + ": " + string.Join(" ", reasons);
        }

        // Unfinished prerequisites, the hidden ones (such as a story's) included, as PrerequisitesCompleted checks.
        internal static string Prerequisites(ResearchProjectDef project)
        {
            string[] missing = Unfinished(project.prerequisites).Concat(Unfinished(project.hiddenPrerequisites)).Distinct().ToArray();
            return missing.Length == 0 ? null : "Finish first: " + string.Join(", ", missing) + ".";
        }

        private static IEnumerable<string> Unfinished(List<ResearchProjectDef> projects)
        {
            return (projects ?? new List<ResearchProjectDef>())
                .Where(prerequisite => !prerequisite.IsFinished)
                .Select(prerequisite => prerequisite.defName);
        }

        private static string Techprints(ResearchProjectDef project)
        {
            if (project.TechprintRequirementMet)
            {
                return null;
            }
            string techprint = project.Techprint == null ? "techprint" : project.Techprint.defName;
            return "Apply " + project.TechprintCount + " " + techprint + " (" + project.TechprintsApplied + " applied so far).";
        }

        private static string Bench(ResearchProjectDef project)
        {
            ThingDef bench = project.requiredResearchBuilding;
            if (bench == null || project.PlayerHasAnyAppropriateResearchBench)
            {
                return null;
            }
            string facilities = project.requiredResearchFacilities.NullOrEmpty()
                ? ""
                : " with " + string.Join(", ", project.requiredResearchFacilities.Select(facility => facility.defName).ToArray()) + " linked";
            return "Build a " + bench.defName + facilities + ".";
        }

        private static string Mechanitor(ResearchProjectDef project)
        {
            return project.PlayerMechanitorRequirementMet ? null : "The colony needs a mechanitor.";
        }

        private static string Analyzed(ResearchProjectDef project)
        {
            if (project.AnalyzedThingsRequirementsMet)
            {
                return null;
            }
            string things = string.Join(", ", project.requiredAnalyzed.Select(thing => thing.defName).ToArray());
            return "Study " + things + " (" + project.AnalyzedThingsCompleted + " of " + project.RequiredAnalyzedThingCount + " done).";
        }

        private static string Inspection(ResearchProjectDef project)
        {
            return project.InspectionRequirementsMet ? null : "Inspect the grav engine first.";
        }

        private static string Hidden(ResearchProjectDef project)
        {
            return project.IsHidden ? "It is not discovered yet." : null;
        }

        private static string ReadLabel(ResearchProjectDef project)
        {
            return project.LabelCap.ToString() + " (" + project.defName + ")";
        }
    }
}
