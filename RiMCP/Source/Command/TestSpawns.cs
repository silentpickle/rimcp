using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // The spawn_test_incident kinds that put something into the game rather than fire an incident:
    // what a live check needs that a new colony doesn't have, such as transport pods or a child.
    internal static class TestSpawns
    {
        public const string Thing = "thing";
        public const string Pawn = "pawn";
        public const string Quest = "quest";
        public const string Birthday = "birthday";
        public const string Favor = "favor";
        public const string Need = "need";
        public const string Hediff = "hediff";
        public const string Title = "title";
        public const int MaxCount = 1000;
        public const int MaxAge = 100;
        private const float Percent = 100f;

        // Which kinds take each argument, and which of them can't do without it.
        private static readonly Argument[] Arguments =
        {
            new Argument("def", body => body.Def != null, new[] { Thing, Pawn, Quest, Need, Hediff, Title }, new[] { Thing, Pawn, Quest, Need, Hediff, Title }),
            new Argument("stuff", body => body.Stuff != null, new[] { Thing }),
            new Argument("count", body => body.Count.HasValue, new[] { Thing, Quest, Favor, Need, Hediff }, new[] { Favor, Need }),
            new Argument("age", body => body.Age.HasValue, new[] { Pawn })
        };

        // Why the arguments don't fit the kind, or null.
        public static string Refusal(TestIncidentService.IncidentBody body)
        {
            return Arguments.Select(argument => argument.Refusal(body)).FirstOrDefault(refusal => refusal != null)
                ?? RangeRefusal("count", body.Count, MaxCount) ?? RangeRefusal("age", body.Age, MaxAge);
        }

        private static string RangeRefusal(string name, int? value, int most)
        {
            return value < 0 || value > most ? name + " must be 0 to " + most + "." : null;
        }

        // A building arrives built, the colony's own and full of fuel; an item as a stack near the cell.
        public static Dictionary<string, object> SpawnThing(Map map, TestIncidentService.IncidentBody body)
        {
            ThingDef def = TestFixtures.Named<ThingDef>(body.Def);
            Thing thing = ThingMaker.MakeThing(def, StuffFor(def, body.Stuff));
            thing.stackCount = Math.Max(1, Math.Min(body.Count ?? 1, def.stackLimit));
            if (def.CanHaveFaction)
            {
                thing.SetFactionDirect(Faction.OfPlayer);
            }
            CompRefuelable fuel = thing.TryGetComp<CompRefuelable>();
            fuel?.Refuel(fuel.Props.fuelCapacity);
            // The game gives art its story and a book its text along with the quality.
            thing.TryGetComp<CompQuality>()?.SetQuality(QualityCategory.Normal, ArtGenerationContext.Colony);
            bool placed = Place(thing, Cell(map, body), map);
            return Dto.Obj(Dto.Field("fired", placed), Dto.Field("incident", null), Dto.Field("thing", placed ? ReadUtil.ThingId(thing) : null),
                Dto.Field("count", thing.stackCount), Dto.Field("declined", placed ? null : "There is no room for it there."));
        }

        private static ThingDef StuffFor(ThingDef def, string stuff)
        {
            if (!def.MadeFromStuff)
            {
                return null;
            }
            return stuff == null ? GenStuff.DefaultStuffFor(def) : TestFixtures.Named<ThingDef>(stuff);
        }

        private static bool Place(Thing thing, IntVec3 cell, Map map)
        {
            if (thing.def.category != ThingCategory.Building)
            {
                return GenPlace.TryPlaceThing(thing, cell, map, ThingPlaceMode.Near);
            }
            GenSpawn.Spawn(thing, cell, map, WipeMode.VanishOrMoveAside);
            return thing.Spawned;
        }

        // Someone of the colony's own: a colonist of any age, or a tame animal.
        public static Dictionary<string, object> SpawnPawn(Map map, TestIncidentService.IncidentBody body)
        {
            PawnKindDef kind = TestFixtures.Named<PawnKindDef>(body.Def);
            Pawn pawn = PawnGenerator.GeneratePawn(Request(kind, body.Age));
            GenSpawn.Spawn(pawn, Cell(map, body), map);
            return TestFixtures.PawnResult(pawn, pawn.Spawned, "The game did not place this pawn.");
        }

        private static PawnGenerationRequest Request(PawnKindDef kind, int? age)
        {
            // An entity of the player's own would be in plain sight, whatever it is.
            Faction faction = kind.RaceProps.IsAnomalyEntity ? Faction.OfEntities : Faction.OfPlayer;
            PawnGenerationRequest request = new PawnGenerationRequest(kind, faction);
            if (age.HasValue)
            {
                request.FixedBiologicalAge = age.Value;
                request.FixedChronologicalAge = age.Value;
                request.AllowedDevelopmentalStages = kind.RaceProps.lifeStageAges.Last(stage => stage.minAge <= age.Value).def.developmentalStage;
            }
            return request;
        }

        public static Dictionary<string, object> OfferQuest(Map map, TestIncidentService.IncidentBody body)
        {
            QuestScriptDef script = TestFixtures.Named<QuestScriptDef>(body.Def);
            float points = body.Count ?? StorytellerUtility.DefaultThreatPointsNow(map);
            Quest quest = QuestUtility.GenerateQuestAndMakeAvailable(script, points);
            QuestUtility.SendLetterQuestAvailable(quest);
            return Dto.Obj(Dto.Field("fired", true), Dto.Field("incident", null), Dto.Field("questId", quest.id), Dto.Field("questName", quest.name));
        }

        // The birthday of the age the pawn has now, with whatever comes with it, such as a growth moment.
        public static Dictionary<string, object> HaveBirthday(Map map, TestIncidentService.IncidentBody body)
        {
            Pawn pawn = TestFixtures.RequirePawn(map, body.PawnId);
            pawn.ageTracker.DebugForceBirthdayBiological();
            return TestFixtures.PawnResult(pawn, true, null);
        }

        // Honor with the Empire; enough of it brings a bestower.
        public static Dictionary<string, object> GiveFavor(Map map, TestIncidentService.IncidentBody body)
        {
            Pawn pawn = RequireCourtier(map, body);
            pawn.royalty.GainFavor(Faction.OfEmpire, body.Count.Value);
            return TestFixtures.PawnResult(pawn, true, null);
        }

        // The title with what comes with it, such as permit points, and without the ceremony.
        public static Dictionary<string, object> GiveTitle(Map map, TestIncidentService.IncidentBody body)
        {
            Pawn pawn = RequireCourtier(map, body);
            pawn.royalty.SetTitle(Faction.OfEmpire, TestFixtures.Named<RoyalTitleDef>(body.Def), true);
            return TestFixtures.PawnResult(pawn, true, null);
        }

        private static Pawn RequireCourtier(Map map, TestIncidentService.IncidentBody body)
        {
            Pawn pawn = TestFixtures.RequirePawn(map, body.PawnId);
            return Faction.OfEmpire == null || pawn.royalty == null
                ? throw new CommandException(HttpStatus.Conflict, "Nobody here can give this pawn a title or royal favor.")
                : pawn;
        }

        public static Dictionary<string, object> SetNeed(Map map, TestIncidentService.IncidentBody body)
        {
            Pawn pawn = TestFixtures.RequirePawn(map, body.PawnId);
            Need need = pawn.needs?.TryGetNeed(TestFixtures.Named<NeedDef>(body.Def));
            if (need != null)
            {
                need.CurLevelPercentage = Math.Min(body.Count.Value, Percent) / Percent;
            }
            return TestFixtures.PawnResult(pawn, need != null, "This pawn has no such need.");
        }

        // An illness, addiction or wound by its def, at a severity given as a percent of 1.
        public static Dictionary<string, object> GiveHediff(Map map, TestIncidentService.IncidentBody body)
        {
            Pawn pawn = TestFixtures.RequirePawn(map, body.PawnId);
            Hediff hediff = HediffMaker.MakeHediff(TestFixtures.Named<HediffDef>(body.Def), pawn);
            hediff.Severity = body.Count.HasValue ? body.Count.Value / Percent : hediff.Severity;
            pawn.health.AddHediff(hediff);
            return TestFixtures.PawnResult(pawn, true, null);
        }

        private static IntVec3 Cell(Map map, TestIncidentService.IncidentBody body)
        {
            IntVec3 cell = body.X.HasValue ? new IntVec3(body.X.Value, 0, body.Z.Value) : DropCellFinder.TradeDropSpot(map);
            return cell.InBounds(map) ? cell : throw new CommandException(HttpStatus.Conflict, "That cell is outside the map.");
        }

        private sealed class Argument
        {
            private readonly string name;
            private readonly Func<TestIncidentService.IncidentBody, bool> given;
            private readonly string[] takes;
            private readonly string[] needs;

            public Argument(string name, Func<TestIncidentService.IncidentBody, bool> given, string[] takes, params string[] needs)
            {
                this.name = name;
                this.given = given;
                this.takes = takes;
                this.needs = needs;
            }

            public string Refusal(TestIncidentService.IncidentBody body)
            {
                bool present = given(body);
                if (present && !takes.Contains(body.Kind))
                {
                    return name + " applies only to " + string.Join(", ", takes) + ".";
                }
                return !present && needs.Contains(body.Kind) ? body.Kind + " needs " + name + "." : null;
            }
        }
    }
}
