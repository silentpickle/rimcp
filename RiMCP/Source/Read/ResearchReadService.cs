using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RiMCP.Bridge;
using Verse;

namespace RiMCP.Read
{
    internal static class ResearchReadService
    {
        // RimWorld keeps the current project private; keep this compatibility touchpoint local.
        private static readonly FieldInfo CurrentProjectField = typeof(ResearchManager).GetField("currentProj", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        public static BridgeResponse GetResearch(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.From(request);
            bool colony = Current.Game != null && Find.ResearchManager != null;
            bool? asked = context.Request.OptionalBool("availableOnly");
            if (asked == true && !colony)
            {
                throw new BridgeException(HttpStatus.Conflict, "availableOnly needs a loaded colony.");
            }
            bool availableOnly = OnlyAvailable(asked, colony);
            ReadDetail detail = context.Request.Detail;

            ResearchProjectDef current = CurrentProject();
            IEnumerable<ResearchProjectDef> source = DefDatabase<ResearchProjectDef>.AllDefsListForReading
                .Where(def => !availableOnly || def.CanStartNow)
                .OrderBy(def => def.tab == null ? "" : def.tab.defName, StringComparer.Ordinal)
                .ThenBy(def => def.defName, StringComparer.Ordinal);
            Page<ResearchProjectDef> page = new Page<ResearchProjectDef>(source, context.Request);

            return ReadEnvelope.Ok(context, Dto.Obj(
                Dto.Field("current", Describe(current, detail == ReadDetail.Summary ? detail : ReadDetail.Full, colony)),
                Dto.Field("blockers", colony ? Blockers.ToArray(ResearchBlockers()) : null),
                Dto.Field("counts", colony ? Counts() : null),
                Dto.Field("projects", page.Items.Select(project => Describe(project, detail, colony)).ToArray())),
                page.Truncated,
                page.NextCursor, "projects");
        }

        // A colony that doesn't say gets what it could start now; with none loaded, every project.
        internal static bool OnlyAvailable(bool? asked, bool colony)
        {
            return asked ?? colony;
        }

        private static Dictionary<string, object> Counts()
        {
            List<ResearchProjectDef> all = DefDatabase<ResearchProjectDef>.AllDefsListForReading;
            int finished = all.Count(project => project.IsFinished);
            int available = all.Count(project => project.CanStartNow);
            return Dto.Obj(
                Dto.Field("canStart", available),
                Dto.Field("finished", finished),
                Dto.Field("locked", all.Count - finished - available));
        }

        // The summary is a short row with the cost and progress the research window shows.
        private static Dictionary<string, object> Describe(ResearchProjectDef project, ReadDetail detail, bool colony)
        {
            return project != null && colony && detail == ReadDetail.Summary
                ? Row(project.defName, ReadUtil.DefLabel(project), project.CostApparent, project.ProgressApparent, project.IsFinished)
                : SerializeProject(project, detail);
        }

        internal static Dictionary<string, object> Row(string defName, string label, float cost, float progress, bool finished)
        {
            Dictionary<string, object> row = Dto.Obj(
                Dto.Field("defName", defName),
                Dto.Field("label", label),
                Dto.Field("cost", Math.Round(cost)));
            if (finished)
            {
                row["finished"] = true;
            }
            else if (progress > 0f)
            {
                row["progress"] = Math.Round(progress);
            }
            return row;
        }

        // Why research is not progressing: no project, no bench the project can use (the bench
        // kind, its facilities, or power, as ResearchProjectDef.CanBeResearchedAt checks), or
        // nobody with Research on.
        public static List<object> ResearchBlockers()
        {
            List<object> blockers = new List<object>();
            ResearchProjectDef project = CurrentProject();
            if (project == null)
            {
                blockers.Add(Blockers.Of("noProject", "No research project is chosen; choose one with set_research_project."));
            }
            List<Building_ResearchBench> benches = Find.Maps
                .SelectMany(map => map.listerBuildings.allBuildingsColonist)
                .OfType<Building_ResearchBench>()
                .ToList();
            if (benches.Count == 0)
            {
                blockers.Add(Blockers.Of("missingResearchBench", "There is no research bench; build one, such as a SimpleResearchBench."));
            }
            else if (project != null && !benches.Any(bench => project.CanBeResearchedAt(bench, true)))
            {
                ThingDef required = project.requiredResearchBuilding;
                if (required != null && !benches.Any(bench => bench.def == required))
                {
                    blockers.Add(Blockers.Of("missingResearchBench", project.LabelCap + " needs a " + required.label + ".", Dto.Field("defName", required.defName)));
                }
                else
                {
                    string[] facilities = (project.requiredResearchFacilities ?? new List<ThingDef>()).Select(facility => facility.defName).ToArray();
                    blockers.Add(Blockers.Of("missingFacility", project.LabelCap + " needs these linked to a research bench: " + string.Join(", ", facilities) + ".", Dto.Field("defNames", facilities)));
                }
            }
            else if (project != null && !benches.Any(bench => project.CanBeResearchedAt(bench, false)))
            {
                blockers.Add(Blockers.Of("benchUnpowered", "No research bench that can do " + project.LabelCap + " has power."));
            }
            if (!Find.Maps.Any(map => Blockers.AnyWorker(map, WorkTypeDefOf.Research, SkillDefOf.Intellectual, 0)))
            {
                blockers.Add(Blockers.Of("noResearcher", "No colonist has Research on."));
            }
            return blockers;
        }

        public static ResearchProjectDef CurrentProject()
        {
            ResearchManager manager = Current.Game == null ? null : Find.ResearchManager;
            return manager == null || CurrentProjectField == null ? null : CurrentProjectField.GetValue(manager) as ResearchProjectDef;
        }

        public static Dictionary<string, object> SerializeProject(ResearchProjectDef project, ReadDetail detail)
        {
            if (project == null)
            {
                return null;
            }

            ResearchManager manager = Current.Game == null ? null : Find.ResearchManager;
            Dictionary<string, object> dto = Dto.Obj(
                Dto.Field("defName", project.defName),
                Dto.Field("label", ReadUtil.DefLabel(project)),
                Dto.Field("tab", project.tab == null ? null : project.tab.defName),
                Dto.Field("techLevel", project.techLevel.ToString()),
                Dto.Field("baseCost", project.baseCost),
                Dto.Field("finished", manager == null ? (bool?)null : project.IsFinished),
                Dto.Field("progress", manager == null ? (float?)null : manager.GetProgress(project)));

            if (detail != ReadDetail.Summary)
            {
                dto["description"] = project.description;
                dto["prerequisites"] = project.prerequisites == null
                    ? new object[0]
                    : project.prerequisites.Select(prereq => prereq.defName).OrderBy(name => name).ToArray();
                dto["requiredResearchBuilding"] = project.requiredResearchBuilding == null ? null : project.requiredResearchBuilding.defName;
                dto["requiredResearchFacilities"] = project.requiredResearchFacilities == null
                    ? new object[0]
                    : project.requiredResearchFacilities.Select(facility => facility.defName).OrderBy(name => name).ToArray();
            }
            return dto;
        }
    }
}
