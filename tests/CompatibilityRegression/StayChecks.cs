using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using Verse;
using Verse.AI;
using Verse.AI.Group;

// Who is here only for a quest (stay), a quest's countdowns (timers) and a colonist on loan (away), on quests, people and
// ships built in the test. The game's own members decide; docs/verification.md lists what a running game must show.
internal static partial class Program
{
    private const int StayQuestId = 12;
    private const int OtherQuestId = 15;
    private const int StayPersonId = 6101;
    private const int StayTicks = 412000;
    private const int StayLongTicks = 500000;
    private const int StayShortTicks = 1500;
    private const int ShipWaitTicks = 180000;
    private const int ShipWaited = 60000;
    private const int GuestVisitTicks = 60000;
    private const int LoanTicks = 480000;
    private const int StrangerLimit = 30000;
    private const sbyte ThingOffMap = -1;
    private const float QuestMood = 0.35f;
    private const float LowerMood = 0.25f;
    private const double QuestMoodShown = 0.35;
    private const string StayLeaveSignal = "Quest12.Leave";
    private const string StayOtherSignal = "Quest12.Mutiny";
    private const string StayHomeName = "Shattered Empire";
    private const string DepartText = "Guests depart in {0}";
    private const string ThreeDaysText = "Be on the shuttle before it leaves in <color=#87F6F6FF>3 days</color>: Ann";
    private const string ThirteenDaysText = "The shuttle comes in <color=#87F6F6FF>13 days</color>. It waits.";
    private const string OneDayText = "The beggars will move on after <color=#87F6F6FF>1 day</color>.";
    private const string StayNoTicks = "none";
    private const string StayRole = "colonist";

    private static void RegisterStayChecks()
    {
        Test("LO1_refugee_departure", CheckRefugeeDeparture);
        Test("LO2_shuttle_arrival", CheckShuttleArrival);
        Test("LO3_hidden_timers", CheckHiddenTimers);
        Test("LO4_shuttle_waits", CheckShuttleWaits);
        Test("LO4_stated_wait", CheckStatedWait);
        Test("LO5_hosted_prisoner", CheckHostedPrisoner);
        Test("LO6_quest_helper", CheckQuestHelper);
        Test("LO7_lent_colonist", CheckLentColonist);
        Test("LO8_quest_timers", CheckQuestTimers);
        Test("LO9_staying_filter", CheckStayingFilter);
        Test("LO10_stay_field", CheckStayField);
        Test("LO11_ended_quest", CheckEndedQuest);
        Test("LO12_guests_leaving", CheckGuestsLeaving);
        Test("LO13_two_quests", CheckTwoQuests);
        Test("LO14_spent_timer", CheckSpentTimer);
        Test("LO15_quest_guests", CheckQuestGuests);
        Test("LO16_stated_visit", CheckStatedVisit);
        Test("LO17_mood_floor", CheckMoodFloor);
        Test("LO18_hidden_quest", CheckHiddenQuest);
        Test("LO19_waiting_stranger", CheckWaitingStranger);
        Test("LO20_shuttle_landing", CheckShuttleLanding);
    }

    // The quest's own delay, whose end sends them away and which the Quests tab counts down.
    private static void CheckRefugeeDeparture()
    {
        WithStayGame(stay =>
        {
            stay.Keep(ExtraFactionType.MiniFaction);
            QuestPart_Leave leave = stay.Leave(StayLeaveSignal, stay.Person);
            QuestPart_Delay delay = stay.Delay(StayLeaveSignal, StayTicks, DepartText);
            Check(stay.Text() == "lodger|" + StayHomeName + "|12|guestsDepart|" + StayTicks, "the days they stay: " + stay.Text());
            Check((string)((Dictionary<string, object>)stay.Read()["quest"])["name"] == "Lost Travelers", "the quest by name");
            delay.outSignalsCompleted = new List<string> { StayOtherSignal };
            Check(stay.Ends() == "questEnds" + StayNoTicks, "a delay that ends in something else: " + stay.Ends());
            delay.outSignalsCompleted = null;
            Check(stay.Ends() == "questEnds" + StayNoTicks, "a delay a save brought back with no signals");
            delay.outSignalsCompleted = new List<string> { StayLeaveSignal };
            leave.pawns.Clear();
            Check(stay.Ends() == "questEnds" + StayNoTicks, "a departure that is not theirs: " + stay.Ends());
        });
    }

    // The game calls the arrival their departure, so the time the ship then waits is not added.
    private static void CheckShuttleArrival()
    {
        WithStayGame(stay =>
        {
            stay.Keep(ExtraFactionType.HomeFaction);
            QuestPart_ShuttleDelay shuttle = stay.Shuttle(StayTicks);
            Check(stay.Ends() == "shuttleArrives" + StayTicks, "the ship's arrival: " + stay.Ends());
            stay.Ship(ShipWaitTicks, 0, stay.Sight.Deer);
            Check(stay.Ends() == "shuttleArrives" + StayTicks, "a ship that waits for others changes nothing: " + stay.Ends());
            SetSightField(shuttle, "state", QuestPartState.Disabled);
            Check(stay.Ends() == "questEnds" + StayNoTicks, "once it has come and gone: " + stay.Ends());
        });
    }

    // Helpers, a mutiny and a betrayal run on delays that no screen shows, even when the quest's text happens to name
    // the same length for something else.
    private static void CheckHiddenTimers()
    {
        WithStayGame(stay =>
        {
            stay.Keep(ExtraFactionType.HomeFaction).areHelpers = true;
            stay.Leave(StayLeaveSignal, stay.Person);
            stay.Delay(StayLeaveSignal, GuestVisitTicks, null);
            stay.Quest.description = OneDayText;
            Check(stay.Ends() == "questEnds" + StayNoTicks, "a delay no one is shown: " + stay.Ends());
        });
    }

    private static void CheckShuttleWaits()
    {
        WithStayGame(stay =>
        {
            stay.Keep(ExtraFactionType.HomeFaction);
            stay.Shuttle(StayTicks);
            stay.Letter(ThreeDaysText);
            TransportShip ship = stay.Ship(ShipWaitTicks, ShipWaited, stay.Person);
            Check(stay.Ends() == "shuttleLeaves" + (ShipWaitTicks - ShipWaited), "a landed ship comes before its own countdown: " + stay.Ends());
            SetSightField(ship.curJob, "startTick", -1);
            Check(stay.Ends() == "shuttleLeaves" + StayNoTicks, "a wait that has not begun");
            ship.curJob = Blank<ShipJob_WaitForever>();
            Check(stay.Ends() == "shuttleArrives" + StayTicks, "a ship that waits for ever is no deadline: " + stay.Ends());
        });
    }

    // On its way down the ship is no building yet, and the countdown to its arrival is over.
    private static void CheckShuttleLanding()
    {
        WithStayGame(stay =>
        {
            stay.Keep(ExtraFactionType.HomeFaction);
            TransportShip ship = stay.Ship(ShipWaitTicks, ShipWaited, stay.Person);
            ship.curJob = Blank<ShipJob_Arrive>();
            SetSightField(ship.shipThing, "mapIndexOrState", ThingOffMap);
            Check(stay.Ends() == "shuttleArrives" + StayNoTicks, "a ship coming down: " + stay.Ends());
            ship.ShuttleComp.requiredPawns.Clear();
            Check(stay.Ends() == "questEnds" + StayNoTicks, "someone else's ship: " + stay.Ends());
            ship.shipThing = null;
            Check(stay.Ends() == "questEnds" + StayNoTicks, "a ship with nothing to land: " + stay.Ends());
        });
    }

    // Royal ascent and the laborers' shuttle never say how long they wait. A crash's rescue shuttle has an alert.
    private static void CheckStatedWait()
    {
        WithStayGame(stay =>
        {
            stay.Keep(ExtraFactionType.HomeFaction);
            TransportShip ship = stay.Ship(ShipWaitTicks, ShipWaited, stay.Person);
            Check(stay.Ends() == "shuttleLeaves" + StayNoTicks, "a wait nobody was told of: " + stay.Ends());
            stay.Letter(ThirteenDaysText);
            Check(stay.Ends() == "shuttleLeaves" + StayNoTicks, "3 days is not 13 days: " + stay.Ends());
            stay.Quest.description = ThreeDaysText;
            Check(stay.Ends() == "shuttleLeaves" + (ShipWaitTicks - ShipWaited), "the description names it: " + stay.Ends());
            var alert = StayGame.Start(new QuestPart_ShuttleLeaveDelay { delayTicks = StayShortTicks }, stay.Quest);
            alert.shuttle = ship.shipThing;
            Check(stay.Ends() == "shuttleLeaves" + StayShortTicks, "the alert's countdown: " + stay.Ends());
        });
    }

    private static void CheckHostedPrisoner()
    {
        WithStayGame(stay =>
        {
            stay.Imprison();
            stay.Shuttle(StayTicks);
            Check(!stay.Person.IsQuestLodger(), "the game doesn't call them a lodger");
            Check(stay.Text() == "heldForQuest||12|shuttleArrives|" + StayTicks, "held for a quest: " + stay.Text());
            SetSightField(stay.Person, "factionInt", stay.Sight.Meet(new FactionDef(), false));
            Check(stay.Field("as") == "heldForQuest", "from an enemy's faction all the same");
            stay.Quest.PartsListForReading.Clear();
            stay.Keep(ExtraFactionType.MiniFaction);
            Check(stay.Read() == null, "a guest put under arrest is a prisoner like any other");
        });
    }

    private static void CheckQuestHelper()
    {
        WithStayGame(stay =>
        {
            QuestPart_ExtraFaction kept = stay.Keep(ExtraFactionType.HomeFaction);
            Check(stay.Field("as") == "lodger", "someone of another faction in the colony's");
            kept.areHelpers = true;
            Check(stay.Field("as") == "helper" && stay.Person.IsQuestHelper(), "sent to help");
            kept.extraFaction.faction = null;
            Check(stay.Read() == null, "a faction that is gone keeps nobody");
            kept.extraFaction = new ExtraFaction(stay.Home, ExtraFactionType.HostFaction);
            Check(stay.Read() == null, "who holds them doesn't make them a lodger");
        });
    }

    private static void CheckLentColonist()
    {
        WithStayGame(stay =>
        {
            var loan = StayGame.Start(new QuestPart_LendColonistsToFaction { lendColonistsToFaction = stay.Home }, stay.Quest);
            loan.LentColonistsListForReading.Add(stay.Person);
            SetSightField(loan, "returnColonistsOnTick", SightTick + LoanTicks);
            stay.Person.def.defName = "Human";
            Check(stay.Find(stay.Person.ThingID) == stay.Person, "found by id, though on no map");
            Dictionary<string, object> away = stay.Away();
            Check((string)away["lentTo"] == StayHomeName && Equals(away["returnsInTicks"], LoanTicks), "who has them, and until when");
            Check(Equals(((Dictionary<string, object>)away["quest"])["id"], StayQuestId), "and for which quest");
            Check(stay.Read() == null, "one of ours elsewhere is not here for a quest");
            SetSightField(loan, "returnColonistsOnTick", SightTick);
            Check(!stay.Away().ContainsKey("returnsInTicks"), "no time left is no time");
            SetSightField(loan, "state", QuestPartState.Disabled);
            Check(stay.Away() == null && stay.Find(stay.Person.ThingID) == null, "a loan that is over");
        });
    }

    private static void CheckQuestTimers()
    {
        WithStayGame(stay =>
        {
            QuestPart_Delay later = stay.Delay(StayLeaveSignal, StayTicks, "Later {0}");
            QuestPart_Delay sooner = stay.Delay(StayLeaveSignal, StayLongTicks, "<b>Sooner</b> {0}");
            SetSightField(sooner, "enableTick", SightTick - 1);
            sooner.isBad = true;
            stay.Delay(StayLeaveSignal, StayTicks, null);
            SetSightField(stay.Delay(StayLeaveSignal, StayTicks, "Off {0}"), "state", QuestPartState.Disabled);
            StayGame.Start(new OfferTimer(), stay.Quest);
            Func<object[]> timers = () => (object[])Invoke("RiMCP.Read.QuestFacts", "Timers", stay.Quest);
            Dictionary<string, object>[] rows = timers().Cast<Dictionary<string, object>>().ToArray();
            string texts = string.Join("|", rows.Select(row => ((string)row["text"]).Split(' ')[0]));
            Check(texts == "Sooner|Later|Offer", "as the Quests tab draws them, in its order: " + texts);
            Check(Equals(rows[0]["ticks"], StayLongTicks - 1) && Equals(rows[0]["urgent"], true), "a time that runs out on the quest");
            Check(Equals(rows[1]["ticks"], StayTicks) && !rows[1].ContainsKey("urgent"), "one that doesn't");
            Check(!rows[rows.Length - 1].ContainsKey("ticks"), "a line without a countdown has no ticks");
            SetSightField(stay.Quest, "ended", true);
            Check(timers() == null, "a quest that is over counts down nothing");
            Check(later.TicksLeft == StayTicks, "though its part still would");
        });
    }

    private static void CheckStayingFilter()
    {
        WithStayGame(stay =>
        {
            stay.Keep(ExtraFactionType.HomeFaction);
            SetSightField(stay.Sight.Deer, "factionInt", stay.Sight.Player);
            Func<string, Func<string, Pawn, bool>> test = filter => (Func<string, Pawn, bool>)Invoke("RiMCP.Read.PawnGroups", "Test", filter);
            Check(test("Staying")(StayRole, stay.Person) && !test("staying")(StayRole, stay.Sight.Deer), "the lodger, not the colony's own");
            Check(test("core")(StayRole, stay.Person), "who is still in core");
        });
    }

    private static void CheckStayField()
    {
        Type shape = mod.GetType("RiMCP.Shared.ReadShape", true);
        Check(((string[])shape.GetField("PawnFields", Static).GetValue(null)).Contains("stay"), "stay can be asked for");
        Check(((string[])shape.GetField("PawnFilters", Static).GetValue(null)).Contains("staying"), "and filtered by");
    }

    // The game still counts refugees as someone else's while they walk off after their quest.
    private static void CheckEndedQuest()
    {
        WithStayGame(stay =>
        {
            QuestPart_ExtraFaction kept = stay.Keep(ExtraFactionType.MiniFaction);
            stay.Sight.Game.questManager.ExtraFactionQuestParts.Add(kept);
            stay.Quest.root = new QuestScriptDef();
            stay.Delay(StayLeaveSignal, StayTicks, DepartText);
            stay.Leave(StayLeaveSignal, stay.Person);
            SetSightField(stay.Quest, "ended", true);
            SetSightField(stay.Person, "factionInt", stay.Home);
            Check(stay.Read() == null, "any other quest that is over keeps nobody");
            QuestScriptDef refugees = QuestScriptDefOf.Hospitality_Refugee;
            QuestScriptDefOf.Hospitality_Refugee = stay.Quest.root;
            try
            {
                Check(stay.Text() == "lodger|" + StayHomeName + "|12|leaving|" + StayNoTicks, "refugees on their way: " + stay.Text());
                Check(!StayUnderWay(stay.Person), "no quest is left to fail, so joins may speak of them");
                SetSightField(stay.Person, "factionInt", stay.Sight.Player);
                Check(stay.Read() == null, "one who joined for good");
            }
            finally
            {
                QuestScriptDefOf.Hospitality_Refugee = refugees;
            }
        });
    }

    private static bool StayUnderWay(Pawn pawn)
    {
        object quests = Invoke("RiMCP.Read.QuestPeople", "Now");
        return (bool)quests.GetType().GetMethod("UnderWay").Invoke(quests, new object[] { pawn });
    }

    private static void CheckGuestsLeaving()
    {
        WithStayGame(stay =>
        {
            stay.Visit();
            Lord lord = stay.Party(Blank<LordToil_WanderClose>());
            Check(stay.Ends() == "questEnds" + StayNoTicks, "while they wait: " + stay.Ends());
            LordToil[] waysOut =
            {
                Blank<LordToil_ExitMap>(), Blank<LordToil_ExitMapFighting>(), Blank<LordToil_ExitMapRandom>(), Blank<LordToil_ExitMapAndDefendSelf>(),
                Blank<LordToil_ExitMapAndEscortCarriers>(), Blank<LordToil_ExitMapTraderFighting>(), Blank<LordToil_EnterShuttleOrLeave>(), Blank<LordToil_ExitMapNear>(),
            };
            foreach (LordToil way in waysOut)
            {
                SetSightField(lord, "curLordToil", way);
                Check(stay.Ends() == "leaving" + StayNoTicks, "on the way out by " + way.GetType().Name);
            }
            var walk = Blank<LordToil_Travel>();
            SetSightField(lord, "curLordToil", walk);
            Check(stay.Ends() == "questEnds" + StayNoTicks, "a walk is not yet leaving");
            SetSightField(lord, "curJob", new LordJob_VisitColony { exitSubgraph = new StateGraph { lordToils = { walk } } });
            Check(stay.Ends() == "leaving" + StayNoTicks, "a visit's own walk to the edge is");
            SetSightField(stay.Person, "factionInt", stay.Sight.Player);
            stay.Keep(ExtraFactionType.HomeFaction);
            Check(stay.Ends() == "questEnds" + StayNoTicks, "a lodger the player sends to the edge is not leaving: " + stay.Ends());
        });
    }

    // Refugees offered to a second quest are in both; the one that says when they go is the one to name.
    private static void CheckTwoQuests()
    {
        WithStayGame(stay =>
        {
            Quest betrayal = stay.Begin(OtherQuestId, "Betrayal");
            StayGame.Start(stay.Kept(ExtraFactionType.MiniFaction), betrayal);
            stay.Sight.Game.questManager.QuestsListForReading.Reverse();
            stay.Keep(ExtraFactionType.MiniFaction);
            Check(stay.QuestId() == OtherQuestId, "with no departure, the first that names them");
            stay.Leave(StayLeaveSignal, stay.Person);
            stay.Delay(StayLeaveSignal, StayTicks, DepartText);
            Check(stay.QuestId() == StayQuestId, "with one, the quest it belongs to: " + stay.Field("quest"));
        });
    }

    private static void CheckSpentTimer()
    {
        WithStayGame(stay =>
        {
            stay.Keep(ExtraFactionType.HomeFaction);
            QuestPart_ShuttleDelay shuttle = stay.Shuttle(1);
            Check(stay.Ends() == "shuttleArrives1", "the last tick: " + stay.Ends());
            shuttle.delayTicks = 0;
            Check(stay.Ends() == "shuttleArrives" + StayNoTicks, "nothing left is not a time");
            shuttle.delayTicks = -1;
            Check(stay.Ends() == "shuttleArrives" + StayNoTicks, "nor is less");
        });
    }

    // Bestowers, beggars and pilgrims are parts of the family raids belong to.
    private static void CheckQuestGuests()
    {
        WithStayGame(stay =>
        {
            QuestPart_BegForItems visit = stay.Visit();
            Check(stay.Text() == "questGuest|" + StayHomeName + "|12|questEnds|" + StayNoTicks, "someone visiting for a quest: " + stay.Text());
            stay.Quest.PartsListForReading.Remove(visit);
            foreach (QuestPart_MakeLord attack in new QuestPart_MakeLord[] { Blank<QuestPart_AssaultColony>(), Blank<QuestPart_AssaultThings>(), Blank<QuestPart_Bossgroup>(), Blank<QuestPart_SightstealerWave>() })
            {
                attack.pawns = new List<Pawn> { stay.Person };
                StayGame.Add(attack, stay.Quest);
                Check(stay.Read() == null, "an attack to come is not told: " + attack.GetType().Name);
            }
            StayGame.Add(visit, stay.Quest);
            Check(stay.Field("as") == "questGuest", "the visit is found among them");
            stay.Quest.hidden = true;
            Check(stay.Read() == null, "nor is a visit the player hears nothing of");
            stay.Quest.hidden = false;
            SetSightField(stay.Person, "factionInt", stay.Sight.Meet(new FactionDef(), false));
            Check(stay.Read() == null, "an enemy is no guest");
        });
    }

    // Beggars' quest says how long they stay, though nothing counts it down.
    private static void CheckStatedVisit()
    {
        WithStayGame(stay =>
        {
            stay.Visit();
            stay.Leave(StayLeaveSignal, stay.Person);
            stay.Delay(StayLeaveSignal, GuestVisitTicks, null);
            Check(stay.Ends() == "questEnds" + StayNoTicks, "a delay the text leaves out: " + stay.Ends());
            stay.Quest.description = OneDayText;
            Check(stay.Ends() == "guestsDepart" + GuestVisitTicks, "one it names: " + stay.Ends());
        });
    }

    private static void CheckMoodFloor()
    {
        WithStayGame(stay =>
        {
            stay.Keep(ExtraFactionType.HomeFaction);
            Check(stay.Field("minMood") == null, "no floor by default");
            StayGame.Start(new QuestPart_MoodBelow { threshold = LowerMood, pawns = { stay.Person } }, stay.Quest);
            QuestPart_MoodBelow floor = StayGame.Start(new QuestPart_MoodBelow { threshold = QuestMood, pawns = { stay.Person } }, stay.Quest);
            Check(Equals(stay.Read()["minMood"], QuestMoodShown), "the higher of two: " + stay.Field("minMood"));
            floor.pawns.Clear();
            Check(!Equals(stay.Read()["minMood"], QuestMoodShown), "someone else's floor");
        });
    }

    // A hidden quest has only a developer's name, and one of those says what a stranger will turn into.
    private static void CheckHiddenQuest()
    {
        WithStayGame(stay =>
        {
            stay.Keep(ExtraFactionType.HomeFaction);
            var quest = (Dictionary<string, object>)stay.Read()["quest"];
            Check(!quest.ContainsKey("hidden"), "a quest in the list says nothing of it");
            stay.Quest.hidden = true;
            quest = (Dictionary<string, object>)stay.Read()["quest"];
            Check(Equals(quest["hidden"], true) && !quest.ContainsKey("name"), "one that isn't is marked, without its name");
        });
    }

    // The alert names a waiting stranger in the last half day only.
    private static void CheckWaitingStranger()
    {
        Func<int, object> left = ticks => Invoke("RiMCP.Read.PawnStay", "StrangerTicks", ticks);
        Check(Equals(left(StrangerLimit), StrangerLimit) && Equals(left(1), 1), "while the alert shows");
        Check(left(StrangerLimit + 1) == null, "before it does");
        Check(left(0) == null, "and not once the time is up");
    }

    private static void WithStayGame(Action<StayGame> action)
    {
        LoadedLanguage spoken = LanguageDatabase.activeLanguage;
        LanguageDatabase.activeLanguage = StayLanguage();
        try
        {
            WithSightGame(sight => action(new StayGame(sight)));
        }
        finally
        {
            LanguageDatabase.activeLanguage = spoken;
        }
    }

    private static LoadedLanguage StayLanguage()
    {
        LoadedLanguage language = PlainLanguage();
        var periods = new Dictionary<string, string> { { "PeriodDays", "{0} days" }, { "Period1Day", "1 day" }, { "PeriodHours", "{0} hours" }, { "PeriodSeconds", "{0} seconds" } };
        foreach (KeyValuePair<string, string> period in periods)
        {
            language.keyedReplacements.Add(period.Key, new LoadedLanguage.KeyedReplacement { key = period.Key, value = period.Value });
        }
        return language;
    }

    // A quest line with words and no countdown, as a betrayal offer's.
    private sealed class OfferTimer : QuestPartActivable
    {
        public override string ExpiryInfoPart => "Offer open";
    }

    // One quest under way and one person, in the colony's faction until told otherwise.
    private sealed class StayGame
    {
        public readonly SightGame Sight;
        public readonly Quest Quest;
        public readonly Pawn Person = HealthPawn();
        public readonly Faction Home = Blank<Faction>();

        public StayGame(SightGame sight)
        {
            Sight = sight;
            Sight.Game.transportShipManager = new TransportShipManager();
            Home.def = new FactionDef();
            Home.Name = StayHomeName;
            SetSightField(Home, "relations", new List<FactionRelation> { new FactionRelation(Sight.Player, FactionRelationKind.Neutral) });
            Quest = Begin(StayQuestId, "Lost Travelers");
            Person.thingIDNumber = StayPersonId;
            Person.def.race.intelligence = Intelligence.Humanlike;
            SetSightField(Person, "factionInt", Sight.Player);
        }

        public Quest Begin(int id, string name)
        {
            var quest = Blank<Quest>();
            quest.id = id;
            quest.name = name;
            quest.acceptanceTick = 1;
            quest.acceptanceExpireTick = -1;
            SetSightField(quest, "parts", new List<QuestPart>());
            Sight.Game.questManager.QuestsListForReading.Add(quest);
            return quest;
        }

        public static T Add<T>(T part, Quest quest) where T : QuestPart
        {
            part.quest = quest;
            quest.PartsListForReading.Add(part);
            return part;
        }

        // The part, switched on now.
        public static T Start<T>(T part, Quest quest) where T : QuestPartActivable
        {
            SetSightField(part, "state", QuestPartState.Enabled);
            SetSightField(part, "enableTick", SightTick);
            return Add(part, quest);
        }

        public QuestPart_ExtraFaction Kept(ExtraFactionType type)
        {
            return new QuestPart_ExtraFaction { affectedPawns = { Person }, extraFaction = new ExtraFaction(Home, type) };
        }

        public QuestPart_ExtraFaction Keep(ExtraFactionType type)
        {
            QuestPart_ExtraFaction kept = Start(Kept(type), Quest);
            Sight.Game.questManager.ExtraFactionQuestParts.Add(kept);
            return kept;
        }

        public QuestPart_Leave Leave(string signal, params Pawn[] pawns)
        {
            return Add(new QuestPart_Leave { inSignal = signal, pawns = pawns.ToList() }, Quest);
        }

        public QuestPart_Delay Delay(string signal, int ticks, string shown)
        {
            return Start(new QuestPart_Delay { delayTicks = ticks, expiryInfoPart = shown, outSignalsCompleted = { signal } }, Quest);
        }

        public QuestPart_ShuttleDelay Shuttle(int ticks)
        {
            return Start(new QuestPart_ShuttleDelay { delayTicks = ticks, lodgers = { Person } }, Quest);
        }

        public void Letter(string text)
        {
            var letter = Blank<StandardLetter>();
            letter.Text = text;
            Add(new QuestPart_Letter { letter = letter }, Quest);
        }

        // A ship that has stood on the map for a while and takes these people.
        public TransportShip Ship(int wait, int waited, params Pawn[] pawns)
        {
            var ship = Blank<TransportShip>();
            ship.shipThing = Blank<ThingWithComps>();
            SetSightField(ship.shipThing, "mapIndexOrState", (sbyte)0);
            var comp = Blank<CompShuttle>();
            comp.requiredPawns = pawns.ToList();
            SetSightField(ship, "cachedCompShuttle", comp);
            var job = Blank<ShipJob_WaitTime>();
            job.duration = wait;
            SetSightField(job, "startTick", SightTick - waited);
            ship.curJob = job;
            Sight.Game.transportShipManager.AllTransportShips.Add(ship);
            return ship;
        }

        public void Imprison()
        {
            var guest = Blank<Pawn_GuestTracker>();
            SetSightField(guest, "pawn", Person);
            guest.guestStatusInt = GuestStatus.Prisoner;
            SetSightField(guest, "hostFactionInt", Sight.Player);
            Person.guest = guest;
            SetSightField(Person, "factionInt", null);
        }

        // Of their own faction, and in a quest's party.
        public QuestPart_BegForItems Visit()
        {
            SetSightField(Person, "factionInt", Home);
            return Add(new QuestPart_BegForItems { pawns = { Person } }, Quest);
        }

        public Lord Party(LordToil step)
        {
            var lord = Blank<Lord>();
            SetSightField(lord, "curLordToil", step);
            Person.lord = lord;
            return lord;
        }

        private static object Quests()
        {
            return Invoke("RiMCP.Read.QuestPeople", "Now");
        }

        public Dictionary<string, object> Read()
        {
            return (Dictionary<string, object>)Invoke("RiMCP.Read.PawnStay", "Describe", Person, Quests());
        }

        public Pawn Find(string id)
        {
            return (Pawn)Invoke("RiMCP.Read.AwayPawns", "Find", Sight.Map, id, Quests());
        }

        // What the row's away says of their loan, or null when they are on none.
        public Dictionary<string, object> Away()
        {
            object quests = Quests();
            object loan = quests.GetType().GetMethod("LoanOf").Invoke(quests, new object[] { Person });
            return loan == null ? null : (Dictionary<string, object>)Invoke("RiMCP.Read.AwayPawns", "OnLoan", loan);
        }

        // A field as text; the quest by its id.
        public string Field(string name)
        {
            object value;
            if (!Read().TryGetValue(name, out value))
            {
                return null;
            }
            var quest = value as Dictionary<string, object>;
            return (quest == null ? value : quest["id"]).ToString();
        }

        public int QuestId()
        {
            return (int)((Dictionary<string, object>)Read()["quest"])["id"];
        }

        public string Ends()
        {
            return Field("ends") + (Field("ticks") ?? StayNoTicks);
        }

        public string Text()
        {
            return string.Join("|", Field("as"), Field("faction"), Field("quest"), Field("ends"), Field("ticks") ?? StayNoTicks);
        }
    }
}
