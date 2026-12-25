using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Util;
using Verse;

namespace RiMCP.Read
{
    // One read of every danger on a map, from ColonyDangers. The digest shows its counts, and
    // get_colony_status and list_threats show its rows, so the three always agree.
    internal sealed class DangerSnapshot
    {
        private const int MaxExamples = 5;
        // The biggest mood penalties named for each pawn near a break.
        private const int MaxCauses = 3;

        private sealed class Harmed
        {
            public Pawn Pawn;
            public TemperatureHarm Harm;
        }

        private sealed class Bleeder
        {
            public Pawn Pawn;
            public bool Downed;
            // Null when it will not die of the bleeding.
            public int? TicksLeft;
        }

        private sealed class AtRisk
        {
            public Pawn Pawn;
            public DangerLevel Level;
        }

        public int Downed;
        public int UrgentlyHungry;
        public int Exposed;
        public bool LowFood;
        // Stored human-edible nutrition, and how much the game's Low food alert wants.
        public float StoredNutrition;
        public float WantedNutrition;
        public FoodSummary Food;
        public ThreatReadService.ThreatCounts Threats;
        // Threats up and about, the closest to the base first.
        public List<ThreatParty> Approach = new List<ThreatParty>();
        private readonly List<Pawn> down = new List<Pawn>();
        private readonly List<Pawn> hungry = new List<Pawn>();
        private readonly List<Pawn> exposed = new List<Pawn>();
        public List<WorkGap> Work = new List<WorkGap>();
        private readonly List<AtRisk> breakRisk = new List<AtRisk>();
        private readonly List<Harmed> harmed = new List<Harmed>();
        private readonly List<Bleeder> bleeders = new List<Bleeder>();
        // The dangers each probe found, read once with the rest of the snapshot.
        public readonly List<DangerProbe> Probes = new List<DangerProbe>();
        private Map map;

        // Every probe a map is read with, in the order their rows are listed.
        private static readonly System.Func<DangerProbe>[] ProbeKinds =
        {
            () => new FireProbe(),
            () => new IllnessProbe(),
            () => new MentalStateProbe(),
            () => new CutOffProbe(),
            () => new SleepTemperatureProbe(),
            () => new MedicineProbe(),
            () => new FuelProbe(),
            () => new PrisonFoodProbe(),
            () => new UnarmedProbe(),
            () => new LeftDraftedProbe(),
            () => new SubdueProbe(),
            () => new KidnapProbe(),
            () => new PowerProbe(),
            () => new MechChargeProbe(),
            () => new WorkFailureProbe(),
            () => new BillSkillProbe(),
            () => new ResearchProbe(),
        };

        public static DangerSnapshot Of(Map map, IEnumerable<Pawn> core, FoodSummary food)
        {
            var snapshot = new DangerSnapshot { map = map, Food = food };
            List<Pawn> pawns = core.ToList();
            foreach (Pawn pawn in pawns)
            {
                snapshot.AddPawn(pawn);
            }
            snapshot.breakRisk.Sort((left, right) => right.Level.CompareTo(left.Level));
            snapshot.harmed.Sort((left, right) => right.Harm.Severity.CompareTo(left.Harm.Severity));
            if (map == null)
            {
                return snapshot;
            }
            snapshot.Threats = ThreatReadService.CountThreats(map);
            snapshot.Approach = ThreatApproach.Of(map);
            snapshot.StoredNutrition = food != null ? food.Stored.Total : FoodSample.Take(map).Total;
            snapshot.WantedNutrition = ColonyDangers.WantedNutrition(map);
            snapshot.LowFood = ColonyDangers.LowFood(map, snapshot.StoredNutrition);
            snapshot.Work = map.IsPlayerHome ? WorkGaps.Uncovered(map, food) : snapshot.Work;
            snapshot.ReadProbes(map, pawns, food);
            return snapshot;
        }

        private void ReadProbes(Map map, IList<Pawn> core, FoodSummary food)
        {
            foreach (System.Func<DangerProbe> kind in ProbeKinds)
            {
                DangerProbe probe = kind();
                probe.Read(map, core, food);
                Probes.Add(probe);
            }
        }

        private void AddPawn(Pawn pawn)
        {
            Downed += Note(down, pawn, ColonyDangers.Downed(pawn));
            UrgentlyHungry += Note(hungry, pawn, ColonyDangers.UrgentlyHungry(pawn));
            if (ColonyDangers.Bleeding(pawn))
            {
                bleeders.Add(new Bleeder { Pawn = pawn, Downed = ColonyDangers.Downed(pawn), TicksLeft = PawnReadService.TicksToBleedOut(pawn) });
            }
            DangerLevel risk = ColonyDangers.BreakRisk(pawn);
            if (risk != DangerLevel.None)
            {
                breakRisk.Add(new AtRisk { Pawn = pawn, Level = risk });
            }
            TemperatureHarm harm = ColonyDangers.TemperatureHarmOf(pawn);
            if (harm != null && harm.Level != DangerLevel.None)
            {
                harmed.Add(new Harmed { Pawn = pawn, Harm = harm });
            }
            Exposed += Note(exposed, pawn, ColonyDangers.OutsideSafeTemperature(pawn));
        }

        private static int Note(List<Pawn> list, Pawn pawn, bool applies)
        {
            if (!applies)
            {
                return 0;
            }
            list.Add(pawn);
            return 1;
        }

        // The threat nearest the base in brief, or null when none is up and about.
        public object Closest()
        {
            return Approach.Count == 0 ? null : Approach[0].Brief();
        }

        public int BreakRiskAt(DangerLevel level)
        {
            return breakRisk.Count(entry => entry.Level == level);
        }

        public DangerLevel BreakRiskOf(Pawn pawn)
        {
            AtRisk entry = breakRisk.FirstOrDefault(risk => risk.Pawn == pawn);
            return entry == null ? DangerLevel.None : entry.Level;
        }

        // How many core pawns are bleeding, or null when none is.
        public int? BleedingCount()
        {
            return Nonzero(bleeders.Count);
        }

        // Nonzero break-risk counts by level, or null when nobody is at risk.
        public object BreakRiskCounts()
        {
            if (breakRisk.Count == 0)
            {
                return null;
            }
            return Dto.Obj(
                Dto.Field("extreme", Nonzero(BreakRiskAt(DangerLevel.Extreme))),
                Dto.Field("major", Nonzero(BreakRiskAt(DangerLevel.Major))),
                Dto.Field("minor", Nonzero(BreakRiskAt(DangerLevel.Minor))));
        }

        // The compact temperature danger for the digest, or null when nobody is harmed or exposed.
        public object TemperatureSummary()
        {
            if (harmed.Count == 0 && Exposed == 0)
            {
                return null;
            }
            return Dto.Obj(
                Dto.Field("harmed", Nonzero(harmed.Count)),
                Dto.Field("worst", harmed.Count == 0 ? null : harmed[0].Harm.Describe()),
                Dto.Field("exposed", Nonzero(Exposed)));
        }

        // The probes' rows in brief, worst first, for the digest: code, severity and count only.
        public object[] ProbeSummary()
        {
            var rows = new List<Dictionary<string, object>>();
            foreach (DangerProbe probe in Probes)
            {
                probe.AddRows(rows);
            }
            return rows.Count == 0 ? null : Sorted(rows).Select(row => (object)Dto.Obj(
                Dto.Field("code", row["code"]), Dto.Field("severity", row["severity"]), Dto.Field("count", row["count"]))).ToArray();
        }

        public string[] WorkGapNames()
        {
            return Work.Count == 0 ? null : Work.Select(gap => gap.WorkType).ToArray();
        }

        // Danger rows, worst first. Each names what to read next.
        public List<Dictionary<string, object>> Rows()
        {
            var rows = new List<Dictionary<string, object>>();
            foreach (RowMaker make in RowMakers)
            {
                make(this, rows);
            }
            foreach (DangerProbe probe in Probes)
            {
                probe.AddRows(rows);
            }
            return Sorted(rows);
        }

        private delegate void RowMaker(DangerSnapshot snapshot, List<Dictionary<string, object>> rows);

        // One function per row, in the order rows of one severity are listed.
        private static readonly RowMaker[] RowMakers =
        {
            (snapshot, rows) => snapshot.AddDownedRow(rows),
            (snapshot, rows) => snapshot.AddBleedingRow(rows),
            (snapshot, rows) => snapshot.AddBreakRiskRow(rows),
            (snapshot, rows) => snapshot.AddHarmRow(rows),
            (snapshot, rows) => snapshot.AddExposedRow(rows),
            (snapshot, rows) => snapshot.AddHungryRow(rows),
            (snapshot, rows) => snapshot.AddThreatRows(rows),
            (snapshot, rows) => snapshot.AddHostileSiteRow(rows),
            (snapshot, rows) => snapshot.AddLowFoodRow(rows),
            (snapshot, rows) => snapshot.AddRottingRow(rows),
            (snapshot, rows) => snapshot.AddWorkRow(rows)
        };

        public static List<Dictionary<string, object>> Sorted(IEnumerable<Dictionary<string, object>> rows)
        {
            return rows.OrderByDescending(row => Rank((string)row["severity"])).ToList();
        }

        // The rows within a budget: the least severe give up their examples first, and nextRead still
        // leads to them. Every danger stays named.
        public static List<Dictionary<string, object>> Within(List<Dictionary<string, object>> rows, int maxBytes)
        {
            for (int last = rows.Count - 1; last >= 0 && !ReadReplyBudget.Fits(Json.Serialize(rows), maxBytes); last--)
            {
                if (rows[last].Remove("examples"))
                {
                    rows[last]["examplesOmitted"] = true;
                }
            }
            return rows;
        }

        private static int Rank(string severity)
        {
            return severity == null ? (int)DangerLevel.None : (int)(DangerLevel)System.Enum.Parse(typeof(DangerLevel), severity, true);
        }

        private void AddDownedRow(List<Dictionary<string, object>> rows)
        {
            Add(rows, Downed, "medical", "downedCorePawns", DangerLevel.Major, "Downed core pawns need attention.", "list_pawns?filter=core&include=health",
                down.OrderBy(pawn => pawn.InBed()).Take(MaxExamples).Select(pawn => PawnExample(pawn,
                    Dto.Field("inBed", pawn.InBed()), Dto.Field("cellsFromBase", FromBase(pawn)))));
        }

        private void AddBleedingRow(List<Dictionary<string, object>> rows)
        {
            if (bleeders.Count == 0)
            {
                return;
            }
            List<Bleeder> soonestFirst = bleeders.OrderBy(entry => entry.TicksLeft ?? int.MaxValue).ToList();
            rows.Add(Row("medical", "bleeding", ColonyDangers.BleedLevel(soonestFirst[0].TicksLeft),
                "Core pawns are bleeding from untended wounds, walking or not: have them tended, in a bed if there is one.",
                bleeders.Count, "list_pawns?filter=core&include=health",
                soonestFirst.Take(MaxExamples).Select(entry => PawnExample(entry.Pawn,
                    Dto.Field("downed", entry.Downed ? (object)true : null),
                    Dto.Field("ticksToBleedOut", entry.TicksLeft)))));
        }

        private void AddBreakRiskRow(List<Dictionary<string, object>> rows)
        {
            if (breakRisk.Count == 0)
            {
                return;
            }
            rows.Add(Row("mood", "breakRisk", breakRisk[0].Level, "Core pawns are near a mental break by the game's own thresholds for each pawn.",
                breakRisk.Count, "list_pawns?filter=core&include=needs",
                breakRisk.Take(MaxExamples).Select(entry => PawnExample(entry.Pawn,
                    Dto.Field("breakRisk", ColonyDangers.LevelName(entry.Level)),
                    Dto.Field("causes", PawnDetails.TopPenalties(entry.Pawn, MaxCauses))))));
        }

        private void AddHarmRow(List<Dictionary<string, object>> rows)
        {
            if (harmed.Count == 0)
            {
                return;
            }
            rows.Add(Row("temperature", "temperatureHarm", harmed[0].Harm.Level, "Core pawns have heatstroke or hypothermia; move them somewhere temperate.",
                harmed.Count, "get_environment",
                harmed.Take(MaxExamples).Select(entry => PawnExample(entry.Pawn,
                    Dto.Field("hediff", entry.Harm.Kind), Dto.Field("stage", entry.Harm.Stage), Dto.Field("severity", System.Math.Round(entry.Harm.Severity, 2))))));
        }

        private void AddExposedRow(List<Dictionary<string, object>> rows)
        {
            Add(rows, Exposed, "temperature", "unsafeTemperature", DangerLevel.Minor, "Core pawns stand somewhere hotter or colder than they can take, so heatstroke or hypothermia will build.", "get_environment",
                exposed.Take(MaxExamples).Select(pawn => PawnExample(pawn, Dto.Field("temperatureC", (int)System.Math.Round(pawn.AmbientTemperature)))));
        }

        private void AddHungryRow(List<Dictionary<string, object>> rows)
        {
            Add(rows, UrgentlyHungry, "resources", "hungryPawns", DangerLevel.Major, "Core pawns are urgently hungry or starving.", "list_pawns?filter=core&include=needs",
                hungry.OrderBy(pawn => pawn.needs.food.CurLevelPercentage).Take(MaxExamples).Select(pawn => PawnExample(pawn,
                    Dto.Field("foodPercent", (int)System.Math.Round(FirePlan.Percent * pawn.needs.food.CurLevelPercentage)),
                    Dto.Field("starving", pawn.needs.food.Starving ? (object)true : null),
                    Dto.Field("downed", pawn.Downed ? (object)true : null))));
        }

        private void AddThreatRows(List<Dictionary<string, object>> rows)
        {
            if (Threats == null)
            {
                return;
            }
            Add(rows, Threats.Hostiles, "threat", "hostilesPresent", Nearness(false), "Hostile pawns are on the map.", "list_threats", Parties(false));
            Add(rows, Threats.Manhunters + Threats.Predators, "threat", "animalThreats", Nearness(true), "Manhunters, or predators hunting the colony's people or animals.", "list_threats", Parties(true));
        }

        private DangerLevel Nearness(bool animals)
        {
            return Approach.Any(party => party.Animals == animals && party.Inside) ? DangerLevel.Extreme : DangerLevel.Major;
        }

        private IEnumerable<object> Parties(bool animals)
        {
            return Approach.Where(party => party.Animals == animals).Take(MaxExamples).Select(party => party.ToDto());
        }

        // Cells to a colony building, for someone away from all of them; null at the base.
        private static int? FromBase(Pawn pawn)
        {
            int cells = pawn.Spawned ? BaseDistance.At(pawn.Map, pawn.Position) : 0;
            return cells > FireStages.AtBaseCells ? cells : (int?)null;
        }

        private void AddHostileSiteRow(List<Dictionary<string, object>> rows)
        {
            List<HostileSite> dangerous = Threats == null ? new List<HostileSite>() : Threats.Sites.Where(site => site.Level != DangerLevel.None).ToList();
            if (dangerous.Count == 0)
            {
                return;
            }
            rows.Add(Row("threat", "hostileSites", dangerous.Max(site => site.Level),
                "Hostile turrets, hives, insect cocoons or a mechanoid cluster stand on the map: keep out of turret range. A dormant site wakes when attacked or approached, or when its countdown ends.",
                dangerous.Count, "list_threats?detail=full", dangerous.Take(MaxExamples).Select(site => site.Brief(map))));
        }

        private void AddLowFoodRow(List<Dictionary<string, object>> rows)
        {
            if (!LowFood)
            {
                return;
            }
            rows.Add(Row("resources", "lowFood", DangerLevel.Major, "Stored human-edible nutrition is " + System.Math.Round(StoredNutrition, 1)
                + ", below the game's Low food threshold of " + WantedNutrition + " (" + FoodSummary.LowPerColonist + " per colonist): count is the nutrition still needed.",
                (int)System.Math.Ceiling(WantedNutrition - StoredNutrition), "list_resources", null));
        }

        private void AddRottingRow(List<Dictionary<string, object>> rows)
        {
            if (Food == null || !Food.Wasting)
            {
                return;
            }
            rows.Add(Row("resources", "foodRotting", DangerLevel.Minor, "More stored food will rot within a day than the colonists eat in a day; cook it, or keep it cold.",
                (int)Food.RotsWithinDay, "list_resources", null));
        }

        private void AddWorkRow(List<Dictionary<string, object>> rows)
        {
            if (Work.Count == 0)
            {
                return;
            }
            rows.Add(Row("work", "uncoveredWork", Work.Max(gap => gap.Level), "Vital work is needed and nobody can do it now: turn it on for someone up and free.",
                Work.Count, "list_work?sweep=true", Work.Select(gap => Dto.Obj(
                    Dto.Field("workType", gap.WorkType), Dto.Field("needed", gap.Needed), Dto.Field("need", gap.Need)))));
        }

        private static void Add(List<Dictionary<string, object>> rows, int count, string category, string code, DangerLevel level, string label, string nextRead, IEnumerable<object> examples)
        {
            if (count > 0)
            {
                object[] named = examples.ToArray();
                rows.Add(Row(category, code, level, label, count, nextRead, named.Length == 0 ? null : named));
            }
        }

        public static Dictionary<string, object> Row(string category, string code, DangerLevel level, string label, int count, string nextRead, IEnumerable<object> examples)
        {
            return Dto.Obj(
                Dto.Field("category", category),
                Dto.Field("code", code),
                Dto.Field("severity", ColonyDangers.LevelName(level)),
                Dto.Field("label", label),
                Dto.Field("count", count),
                Dto.Field("nextRead", nextRead),
                Dto.Field("examples", examples?.ToArray()));
        }

        internal static object PawnExample(Pawn pawn, params Dto.JsonField[] fields)
        {
            Dictionary<string, object> example = Dto.Obj(Dto.Field("id", ReadUtil.ThingId(pawn)), Dto.Field("name", ReadUtil.PawnName(pawn)));
            foreach (Dto.JsonField field in fields.Where(field => field.Value != null))
            {
                example[field.Name] = field.Value;
            }
            return example;
        }

        private static int? Nonzero(int count)
        {
            return count == 0 ? (int?)null : count;
        }
    }
}
