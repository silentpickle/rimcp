using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI.Group;

namespace RiMCP.Command
{
    // What the setting rules need to know about a pawn, as plain values.
    internal sealed class PawnStanding
    {
        public string Faction;
        public bool OfColony;
        public bool HostedByColony;
        public bool HostedByAnyone;
        public bool Prisoner;
        public bool Colonist;
        public bool Humanlike;
        public bool Subhuman;
        public bool Baby;
        public bool Animal;
        public bool Mech;
        public bool Flesh;
        public bool InColonyBed;
        public bool OnPlatform;
        public bool PenAnimal;
        public bool TakesAreas;
        public bool MutantWithoutAreas;
        public bool MutantWithoutCare;
        public bool MutantWithoutPolicies;
        public bool ChoosesHostility;
        public string LockedApparel;
        public bool HasSettings;
        public bool HasTimetable;
        public bool HasApparelPolicy;
        public bool HasFoodPolicy;
        public bool HasDrugPolicy;
        public bool HasReadingPolicy;
        public bool HasStock;
        public bool Slave;
        public bool KnowsObedience;
        public bool KnowsDig;
        public bool KnowsForage;
        public bool AutoSlaughters;
        public bool InCaravan;
        public bool LastCaravanOwner;
        public bool FreeOnMap;
        public bool Lodger;
        public bool Suckles;
        public bool Downed;

        public static PawnStanding Of(Pawn pawn)
        {
            var standing = new PawnStanding();
            AddSide(standing, pawn);
            AddKind(standing, pawn);
            AddSettings(standing, pawn);
            AddTrackers(standing, pawn);
            AddTraining(standing, pawn);
            AddPlace(standing, pawn);
            return standing;
        }

        private static void AddSide(PawnStanding standing, Pawn pawn)
        {
            standing.Faction = pawn.Faction?.Name;
            standing.OfColony = pawn.Faction == RimWorld.Faction.OfPlayer;
            standing.HostedByColony = pawn.HostFaction == RimWorld.Faction.OfPlayer;
            standing.HostedByAnyone = pawn.HostFaction != null;
            standing.Prisoner = pawn.IsPrisonerOfColony;
            standing.Slave = pawn.IsSlaveOfColony;
            standing.Colonist = pawn.IsColonist;
            standing.LockedApparel = pawn.IsQuestLodger() ? "QuestRelated_Outfit".Translate().Resolve() : null;
        }

        private static void AddKind(PawnStanding standing, Pawn pawn)
        {
            standing.Humanlike = pawn.RaceProps.Humanlike;
            standing.Subhuman = pawn.IsSubhuman;
            standing.Baby = pawn.DevelopmentalStage.Baby();
            standing.Animal = pawn.IsAnimal;
            standing.Mech = pawn.RaceProps.IsMechanoid;
            standing.Flesh = pawn.RaceProps.IsFlesh;
            standing.PenAnimal = pawn.Roamer;
            standing.OnPlatform = pawn.IsOnHoldingPlatform;
            standing.InColonyBed = pawn.NonHumanlikeOrWildMan() && pawn.CurrentBed()?.Faction == RimWorld.Faction.OfPlayer;
        }

        private static void AddSettings(PawnStanding standing, Pawn pawn)
        {
            standing.HasSettings = pawn.playerSettings != null;
            standing.TakesAreas = standing.HasSettings && pawn.playerSettings.SupportsAllowedAreas;
            standing.ChoosesHostility = standing.HasSettings && pawn.playerSettings.UsesConfigurableHostilityResponse;
            if (pawn.IsMutant)
            {
                standing.MutantWithoutAreas = !pawn.mutant.Def.respectsAllowedArea;
                standing.MutantWithoutCare = !pawn.mutant.Def.entitledToMedicalCare;
                standing.MutantWithoutPolicies = pawn.mutant.Def.disablePolicies;
            }
        }

        private static void AddTrackers(PawnStanding standing, Pawn pawn)
        {
            standing.HasTimetable = pawn.timetable != null;
            standing.HasApparelPolicy = pawn.outfits != null;
            standing.HasFoodPolicy = pawn.foodRestriction != null && pawn.foodRestriction.Configurable;
            standing.HasDrugPolicy = pawn.drugs != null;
            standing.HasReadingPolicy = pawn.reading != null;
            standing.HasStock = pawn.inventoryStock != null;
        }

        private static void AddTraining(PawnStanding standing, Pawn pawn)
        {
            standing.KnowsObedience = Knows(pawn, TrainableDefOf.Obedience);
            standing.KnowsDig = Knows(pawn, TrainableDefOf.Dig);
            standing.KnowsForage = Knows(pawn, TrainableDefOf.Forage);
            standing.AutoSlaughters = pawn.IsAnimal && AutoSlaughterManager.CanEverAutoSlaughter(pawn);
        }

        private static void AddPlace(PawnStanding standing, Pawn pawn)
        {
            Caravan caravan = pawn.GetCaravan();
            standing.InCaravan = caravan != null;
            standing.LastCaravanOwner = caravan != null && !caravan.PawnsListForReading.Any(other => other != pawn && caravan.IsOwner(other));
            standing.FreeOnMap = pawn.IsFreeColonist && pawn.Spawned;
            standing.Lodger = pawn.IsQuestLodger();
            standing.Downed = pawn.Downed;
            standing.Suckles = HasFeedingTab(pawn);
        }

        public static bool HasFeedingTab(Pawn pawn)
        {
            return pawn.foodRestriction != null && ChildcareUtility.CanSuckle(pawn, out _)
                && ChildcareUtility.HasBreastfeedCompatibleFactions(RimWorld.Faction.OfPlayer, pawn);
        }

        // A trainable from an expansion that is off has no def.
        private static bool Knows(Pawn pawn, TrainableDef trainable)
        {
            return trainable != null && pawn.playerSettings != null && pawn.training != null && pawn.training.HasLearned(trainable);
        }
    }

    // Which settings the game lets the player change for a pawn. One rule per setting, each taken from
    // the tab that shows it, and each giving its refusal or null. Why: docs/DESIGN.md#pawn-settings
    internal static class PawnSettingRules
    {
        public const string Schedule = "schedule";
        public const string ApparelPolicy = "apparel policy";
        public const string FoodPolicy = "food policy";
        public const string DrugPolicy = "drug policy";
        public const string ReadingPolicy = "reading policy";
        public const string MedicalCare = "medicalCare";
        public const string SelfTend = "selfTend";
        public const string HostilityResponse = "hostilityResponse";
        public const string AllowedArea = "allowedArea";
        public const string CarryMedicine = "carryMedicine";
        public const string ClearForcedApparel = "clearForcedApparel";
        public const string PrisonerInteraction = "prisonerInteraction";
        public const string SlaveInteraction = "slaveInteraction";
        public const string Master = "master";
        public const string FollowDrafted = "followDrafted";
        public const string FollowFieldwork = "followFieldwork";
        public const string AnimalDig = "animalDig";
        public const string AnimalForage = "animalForage";
        public const string AutoSlaughter = "autoSlaughter";
        public const string Banish = "banish";
        public const string Containment = "containment";
        public const string ExtractBioferrite = "extractBioferrite";
        public const string BabyFeeder = "babyFeeder";
        public const string BabyFood = "babyFood";

        private const string NotHeld = "it is only for an entity on a holding platform";
        private const string NotFed = "it is only for a baby the colony may feed";

        private static readonly KeyValuePair<string, Func<PawnStanding, string>>[] Rules =
        {
            Rule(Schedule, pawn => TabRefusal(pawn, pawn.HasTimetable)),
            Rule(ApparelPolicy, pawn => TabRefusal(pawn, pawn.HasApparelPolicy) ?? pawn.LockedApparel),
            Rule(FoodPolicy, FoodRefusal),
            Rule(DrugPolicy, pawn => TabRefusal(pawn, pawn.HasDrugPolicy)),
            Rule(ReadingPolicy, pawn => TabRefusal(pawn, pawn.HasReadingPolicy)),
            Rule(MedicalCare, CareRefusal),
            Rule(SelfTend, pawn => pawn.Colonist && !pawn.Baby && pawn.HasSettings ? null : "self-tend is only for colonists, and this is " + Kind(pawn)),
            Rule(HostilityResponse, pawn => pawn.ChoosesHostility ? null : "a hostility response is only for free colonists, and this is " + Kind(pawn)),
            Rule(AllowedArea, AreaRefusal),
            Rule(CarryMedicine, pawn => TabRefusal(pawn, pawn.HasStock)),
            Rule(ClearForcedApparel, pawn => TabRefusal(pawn, pawn.HasApparelPolicy)),
            Rule(PrisonerInteraction, pawn => pawn.Prisoner ? null : "this is not a prisoner of the colony"),
            Rule(SlaveInteraction, pawn => pawn.Slave ? null : "this is not a slave of the colony"),
            Rule(Master, pawn => TrainedRefusal(pawn, pawn.KnowsObedience, "obedience")),
            Rule(FollowDrafted, pawn => TrainedRefusal(pawn, pawn.KnowsObedience, "obedience")),
            Rule(FollowFieldwork, pawn => TrainedRefusal(pawn, pawn.KnowsObedience, "obedience")),
            Rule(AnimalDig, pawn => TrainedRefusal(pawn, pawn.KnowsDig, "digging")),
            Rule(AnimalForage, pawn => TrainedRefusal(pawn, pawn.KnowsForage, "foraging")),
            Rule(AutoSlaughter, SlaughterRefusal),
            Rule(Banish, BanishRefusal),
            Rule(Containment, pawn => pawn.OnPlatform ? null : NotHeld),
            Rule(ExtractBioferrite, pawn => pawn.OnPlatform ? null : NotHeld),
            Rule(BabyFeeder, pawn => pawn.Suckles ? null : NotFed),
            Rule(BabyFood, pawn => pawn.Suckles ? null : NotFed),
        };

        // The first of these that is true says what the pawn is.
        private static readonly KeyValuePair<Func<PawnStanding, bool>, string>[] Kinds =
        {
            KindOf(pawn => pawn.Animal, "an animal"),
            KindOf(pawn => pawn.Mech, "a mech"),
            KindOf(pawn => pawn.Subhuman, "a ghoul or another subhuman"),
            KindOf(pawn => pawn.Prisoner, "a prisoner"),
            KindOf(pawn => pawn.Baby, "a baby"),
            KindOf(pawn => !pawn.OfColony && pawn.HostedByColony, "a guest"),
        };

        // Null when the game lets the player change this setting for the pawn; otherwise why not, and
        // which settings the pawn does take.
        public static string Refusal(string setting, PawnStanding pawn)
        {
            string why = Rules.First(rule => rule.Key == setting).Value(pawn);
            if (why == null)
            {
                return null;
            }
            string[] open = Rules.Where(rule => rule.Value(pawn) == null).Select(rule => rule.Key).ToArray();
            string rest = open.Length == 0 ? "The game has no settings for this pawn." : "What can be set: " + string.Join(", ", open) + ".";
            return "Can't set " + setting + ": " + why.TrimEnd('.') + ". " + rest;
        }

        // MainTabWindow_PawnTable's rows, without babies as the Assign, Schedule and Work tabs leave
        // them out. A mental break does not take a pawn off these tabs.
        public static bool OnColonistTabs(PawnStanding pawn)
        {
            return pawn.OfColony && !pawn.HostedByAnyone && pawn.Humanlike && !pawn.Subhuman && !pawn.Baby;
        }

        // Why the game is not applying the pawn's allowed area at this moment, or null when it is.
        public static string AreaNoteFor(string name, bool applies, bool empty, string mentalBreak, bool drafted, bool inGroup)
        {
            if (empty)
            {
                return "The area has no cells, and the game ignores an empty area.";
            }
            if (applies)
            {
                return null;
            }
            if (mentalBreak != null)
            {
                return name + " is in a mental break (" + mentalBreak + ") and ignores the area until it ends. The area is set and applies after that.";
            }
            if (drafted)
            {
                return name + " is drafted and ignores the area until undrafted.";
            }
            return inGroup
                ? name + " is with a group, such as a caravan, party or ritual, and ignores the area until that ends."
                : "The game is not applying the area to " + name + " right now.";
        }

        // As ForbidUtility decides whether a cell outside the area is forbidden to the pawn.
        public static string AreaNote(Pawn pawn, Area area)
        {
            bool applies = pawn.playerSettings.RespectsAllowedArea && ForbidUtility.CaresAboutForbidden(pawn, cellTarget: true);
            string mentalBreak = pawn.InMentalState ? pawn.MentalStateDef.label : null;
            return AreaNoteFor(AgentLog.Name(pawn), applies, area.TrueCount == 0, mentalBreak, pawn.Drafted, pawn.GetLord() != null);
        }

        private static string TabRefusal(PawnStanding pawn, bool hasTracker)
        {
            if (!OnColonistTabs(pawn))
            {
                return "the Assign and Schedule tabs list only the colony's own people, and this is " + Kind(pawn);
            }
            return hasTracker ? null : "the game gives this pawn no such setting";
        }

        // The Health tab's food row, which prisoners and guests have too.
        private static string FoodRefusal(PawnStanding pawn)
        {
            if (!pawn.HasFoodPolicy)
            {
                return "food policies are only for the colony's people, prisoners and guests, and this is " + Kind(pawn);
            }
            if (pawn.Baby)
            {
                return "babies are fed by the Feeding tab";
            }
            return pawn.MutantWithoutPolicies ? "this kind of mutant takes no policies" : null;
        }

        // The Health tab's medicine row (HealthCardUtility.DrawOverviewTab), and the Entity tab's.
        private static string CareRefusal(PawnStanding pawn)
        {
            if (pawn.OnPlatform && pawn.HasSettings)
            {
                return null;
            }
            if (!pawn.Flesh || !pawn.HasSettings)
            {
                return "it takes no medical care, being " + Kind(pawn);
            }
            if (pawn.MutantWithoutCare)
            {
                return "this kind of mutant takes no medical care";
            }
            bool inCare = pawn.OfColony || pawn.HostedByColony || pawn.InColonyBed;
            return inCare ? null : "the colony cares only for its own, its prisoners and guests, and animals or wild people in its beds, and this is " + Kind(pawn) + ". Rescue it to a colony bed first";
        }

        // The inspect pane's area bar (InspectPaneFiller.DrawAreaAllowed).
        private static string AreaRefusal(PawnStanding pawn)
        {
            if (!pawn.OfColony || pawn.HostedByAnyone)
            {
                return "allowed areas are only for the colony's own free people, animals and mechs, and this is " + Kind(pawn);
            }
            if (pawn.PenAnimal)
            {
                return "a pen animal has no allowed area; its pen keeps it in";
            }
            return pawn.TakesAreas && !pawn.MutantWithoutAreas ? null : "this kind of pawn takes no allowed area";
        }

        // The Animals tab's Master column and its checkboxes for a trained animal.
        private static string TrainedRefusal(PawnStanding pawn, bool learned, string skill)
        {
            if (!pawn.Animal || !pawn.OfColony)
            {
                return "it is only for the colony's animals, and this is " + Kind(pawn);
            }
            return learned ? null : "the animal has not learned " + skill + "; set_animal_training has it taught";
        }

        private static string SlaughterRefusal(PawnStanding pawn)
        {
            if (!pawn.Animal || !pawn.OfColony)
            {
                return "it is only for the colony's animals, and this is " + Kind(pawn);
            }
            return pawn.AutoSlaughters ? null : "the game never slaughters a dryad or another faction's animal by itself";
        }

        // A caravan's Gear and Social tabs offer it for every member, and the Bio card for a colonist on a map.
        private static string BanishRefusal(PawnStanding pawn)
        {
            if (pawn.InCaravan)
            {
                return pawn.LastCaravanOwner ? "the caravan needs one colonist to lead it" : null;
            }
            if (!pawn.FreeOnMap || pawn.Lodger)
            {
                return "off a caravan, the game banishes only the colony's free people on a map, and this is " + (pawn.Lodger ? "a quest lodger" : Kind(pawn));
            }
            return pawn.Downed ? "the game does not banish someone who is downed on a map" : null;
        }

        private static string Kind(PawnStanding pawn)
        {
            foreach (KeyValuePair<Func<PawnStanding, bool>, string> kind in Kinds)
            {
                if (kind.Key(pawn))
                {
                    return kind.Value;
                }
            }
            return pawn.OfColony ? "one of the colony" : "a pawn of " + (pawn.Faction ?? "no faction");
        }

        private static KeyValuePair<string, Func<PawnStanding, string>> Rule(string setting, Func<PawnStanding, string> refusal)
        {
            return new KeyValuePair<string, Func<PawnStanding, string>>(setting, refusal);
        }

        private static KeyValuePair<Func<PawnStanding, bool>, string> KindOf(Func<PawnStanding, bool> test, string words)
        {
            return new KeyValuePair<Func<PawnStanding, bool>, string>(test, words);
        }
    }
}
