using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RimWorld;
using Verse;

// assign_owner on a map built in the test, with buildings whose owner part is the game's own or a stand-in that says
// who it takes. Beds that claim, thrones and the list of free colonists read the game's mod list, which only a running
// game has, so those stay with tests/Replay/suites/assign_owner.json and the live checks in docs/verification.md.
internal static partial class Program
{
    private const string OwnerCommands = "RiMCP.Command.OwnerCommandService";
    private const string OwnerReadType = "RiMCP.Read.OwnerRead";
    private const string FreeForType = "RiMCP.Read.FreeFor";
    private const string BuildingReads = "BuildingReadService";
    private const string OwnerTooBig = "Too big";
    private const string OwnerIdeology = "Ideoligion forbids it";
    private const int OwnerSpotId = 7001;
    private const int OwnerOldBedId = 7002;
    private const int OwnerDistantId = 7101;
    private const int OwnerTwoSlots = 2;
    private const int OwnerAreaId = 7201;

    private static void RegisterOwnerChecks()
    {
        Test("OW1_owner_refusals", CheckOwnerRefusals);
        Test("OW2_owner_replies", CheckOwnerReplies);
        Test("OW3_moved_bed", CheckMovedBed);
        Test("OW4_distant_owner", CheckDistantOwner);
        Test("OW5_who_fits", CheckWhoFits);
        Test("OW6_ownership_rows", CheckOwnershipRows);
        Test("OW7_unseen_owners", CheckUnseenOwners);
        Test("OW8_pawn_owns", CheckPawnOwns);
        Test("OW9_free_kinds", CheckFreeKinds);
        Test("OW10_free_places", CheckFreePlaces);
        Test("OW11_place_problems", CheckPlaceProblems);
        Test("OW12_asked_fields", CheckAskedFields);
        Test("OW13_bed_strangers", CheckStrangers);
        Test("OW14_enemy_downed", CheckEnemyDowned);
    }

    // A building part that says who it takes, as a mod's would.
    private class StandInOwners : CompAssignableToPawn
    {
        public List<Pawn> Candidates = new List<Pawn>();
        public AcceptanceReport Report = AcceptanceReport.WasAccepted;
        public bool Forbidden;
        public bool Offered = true;
        // A grave shows its Assign button whoever it belongs to.
        public bool AnyFaction;

        public override IEnumerable<Pawn> AssigningCandidates => Candidates;

        public override AcceptanceReport CanAssignTo(Pawn pawn) => Report;

        public override bool IdeoligionForbids(Pawn pawn) => Forbidden;

        protected override bool ShouldShowAssignmentGizmo() => Offered && (AnyFaction || base.ShouldShowAssignmentGizmo());
    }

    // Claims its building as a bed: whoever is assigned gives up the bed they had, as in the game.
    private sealed class StandInBedOwners : StandInOwners
    {
        public override void TryAssignPawn(Pawn pawn)
        {
            base.TryAssignPawn(pawn);
            SetSightField(pawn.ownership, "intOwnedBed", parent);
        }
    }

    // The game's own meditation spot, for whoever is named here.
    private sealed class StandInMeditationOwners : CompAssignableToPawn_MeditationSpot
    {
        public List<Pawn> Candidates = new List<Pawn>();

        public override IEnumerable<Pawn> AssigningCandidates => Candidates;
    }

    // The game's building under its own name: its label reads hit points, which need the stat defs.
    private sealed class StandInSpot : Building
    {
        public override string Label => "spot";

        public override string LabelNoCount => "spot";
    }

    private sealed class StandInBed : Building_Bed
    {
        public override string Label => "bed";

        public override string LabelNoCount => "bed";
    }

    // The sight game with an ideoligion list and colony buildings.
    private sealed class OwnerGame
    {
        public readonly SightGame Sight = new SightGame();

        public OwnerGame()
        {
            Sight.Game.World.ideoManager = Blank<IdeoManager>();
            Sight.Deer.Name = new NameSingle("Deer");
            PinBuildings(Sight.Map);
        }

        // A colony building with this owner part, the only one on the map.
        public Building Built(Building building, CompAssignableToPawn owners, int slots = 1)
        {
            building.def = PlainDef("Spot");
            building.def.size = IntVec2.One;
            building.thingIDNumber = OwnerSpotId;
            SetSightField(building, "factionInt", Sight.Player);
            owners.parent = building;
            owners.props = new CompProperties_AssignableToPawn { maxAssignedPawnsCount = slots };
            SetSightField(building, "comps", new List<ThingComp> { owners });
            PinBuildings(Sight.Map, building);
            return building;
        }

        // Someone this map doesn't have standing on it: in a caravan, or a colonist's body.
        public static Pawn Distant()
        {
            Pawn pawn = HealthPawn();
            pawn.def.defName = "Human";
            pawn.thingIDNumber = OwnerDistantId;
            pawn.Name = new NameSingle("Ann");
            return pawn;
        }

        // A bed elsewhere that this pawn owns already.
        public static void GiveBed(Pawn pawn)
        {
            Building_Bed bed = new StandInBed();
            bed.def = PlainDef("Bed");
            bed.thingIDNumber = OwnerOldBedId;
            pawn.ownership = new Pawn_Ownership(pawn);
            SetSightField(pawn.ownership, "intOwnedBed", bed);
        }
    }

    private static void WithOwnerGame(Action<OwnerGame> action)
    {
        LoadedLanguage spoken = LanguageDatabase.activeLanguage;
        LanguageDatabase.activeLanguage = PlainLanguage();
        Speak("IdeoligionForbids", OwnerIdeology);
        Speak("DefiniteArticle", "the");
        var game = new OwnerGame();
        Current.Game = game.Sight.Game;
        try
        {
            action(game);
        }
        finally
        {
            ((IList)mod.GetType("RiMCP.Command.CommandReceipts", true).GetField("receipts", Static).GetValue(null)).Clear();
            LogCall("Reset");
            Current.Game = null;
            LanguageDatabase.activeLanguage = spoken;
        }
    }

    private static void Speak(string key, string text)
    {
        LanguageDatabase.activeLanguage.keyedReplacements.Add(key, new LoadedLanguage.KeyedReplacement { key = key, value = text });
    }

    // assign_owner's status with its refusal, or with whether it changed anything and the reply's data.
    private static string AssignReply(Thing building, Thing pawn, string action = "assign")
    {
        string body = "{\"pawnId\":\"" + pawn.ThingID + "\",\"action\":\"" + action + "\"}";
        object response;
        try
        {
            response = Invoke(OwnerCommands, "AssignOwner", Request("/v1/buildings/x/owners", "POST", body), Route("buildingId", building.ThingID));
        }
        catch (Exception e) when (e.GetType().GetField("StatusCode") != null)
        {
            return e.GetType().GetField("StatusCode").GetValue(e) + " " + e.Message;
        }
        string json = (string)response.GetType().GetField("Body").GetValue(response);
        // data is the reply's last field, so what follows it is the reply's own closing brace.
        int start = json.IndexOf(DataField, StringComparison.Ordinal) + DataField.Length;
        string data = json.Substring(start, json.Length - start - 1);
        return response.GetType().GetField("Changed").GetValue(response) + " " + data;
    }

    // The checks in order: each case also fails every check after its own.
    private static void CheckOwnerRefusals()
    {
        WithOwnerGame(game =>
        {
            var owners = new StandInOwners { Report = OwnerTooBig, Forbidden = true };
            Building spot = game.Built(new StandInSpot(), owners);
            var actual = new List<string>();
            SetSightField(spot, "factionInt", null);
            actual.Add(AssignReply(spot, game.Sight.Deer));
            SetSightField(spot, "factionInt", game.Sight.Player);
            actual.Add(AssignReply(spot, game.Sight.Deer));
            owners.Candidates.Add(game.Sight.Deer);
            actual.Add(AssignReply(spot, game.Sight.Deer));
            owners.Report = false;
            actual.Add(AssignReply(spot, game.Sight.Deer));
            owners.Report = true;
            actual.Add(AssignReply(spot, game.Sight.Deer));
            const string expected = "409 Spot does not take owners now."
                + " | 409 Deer cannot be assigned to Spot: it takes only those its owner window lists."
                + " | 409 Deer cannot be assigned to Spot: Too big"
                + " | 409 Deer cannot be assigned to Spot."
                + " | 409 Deer cannot be assigned to Spot: Ideoligion forbids it";
            CheckGolden(string.Join(" | ", actual.ToArray()), expected, "assign_owner's refusals in order");
        });
    }

    // Assigned, assigned again, given to a second owner, unassigned and unassigned again.
    private static void CheckOwnerReplies()
    {
        WithOwnerGame(game =>
        {
            var owners = new StandInOwners();
            Building spot = game.Built(new StandInSpot(), owners, OwnerTwoSlots);
            Pawn deer = game.Sight.Deer;
            owners.Candidates.Add(deer);
            const string Named = "\"building\":{\"ids\":{\"id\":\"Spot7001\",\"loadId\":\"Thing_Spot7001\"},\"def\":{\"defName\":\"Spot\",\"label\":\"Spot\"},\"label\":\"Spot\"},";
            const string DeerRow = "{\"id\":\"RegressionCreature5102\",\"name\":\"Deer\"}";
            const string Owned = "{" + Named + "\"ownership\":{\"owners\":[" + DeerRow + "],\"slots\":2,\"freeSlots\":1}";
            const string Empty = "{" + Named + "\"ownership\":{\"slots\":2,\"freeSlots\":2}";
            CheckGolden(AssignReply(spot, deer), "True " + Owned + "}", "assigned");
            CheckGolden(AssignReply(spot, deer), "False " + Owned + ",\"alreadySatisfied\":\"Deer already owns Spot.\"}", "assigned again");
            const string Lost = ",\"unassigned\":[" + DeerRow + "]";
            CheckGolden(AssignReply(spot, deer, "unassign"), "True " + Empty + Lost + "}", "unassigned");
            CheckGolden(AssignReply(spot, deer, "unassign"), "False " + Empty + ",\"alreadySatisfied\":\"Deer does not own Spot.\"}", "unassigned again");
        });
    }
    // A new bed takes the place of the old one; a meditation spot is owned beside it.
    private static void CheckMovedBed()
    {
        WithOwnerGame(game =>
        {
            Pawn deer = game.Sight.Deer;
            const string Moved = ",\"movedFromBed\":\"Bed7002\"";
            var bedOwners = new StandInBedOwners();
            bedOwners.Candidates.Add(deer);
            Building bed = game.Built(new StandInBed(), bedOwners);
            OwnerGame.GiveBed(deer);
            Check(AssignReply(bed, deer).Contains(Moved), "a bed frees the one owned before");
            Check(!AssignReply(bed, deer, "unassign").Contains(Moved), "giving a bed up moves nobody");
            var spotOwners = new StandInMeditationOwners();
            spotOwners.Candidates.Add(deer);
            Building spot = game.Built(new StandInSpot(), spotOwners);
            OwnerGame.GiveBed(deer);
            string reply = AssignReply(spot, deer);
            Check(reply.StartsWith("True ", StringComparison.Ordinal) && !reply.Contains(Moved), "a meditation spot leaves the bed alone: " + reply);
        });
    }
    // A throne takes colonists wherever they are, and a grave the dead: neither stands on the map.
    private static void CheckDistantOwner()
    {
        WithOwnerGame(game =>
        {
            var owners = new StandInOwners();
            Building spot = game.Built(new StandInSpot(), owners);
            Pawn distant = OwnerGame.Distant();
            CheckGolden(AssignReply(spot, distant), "404 Pawn not found.", "someone the building doesn't take either");
            owners.Candidates.Add(distant);
            Check(AssignReply(spot, distant).StartsWith("True ", StringComparison.Ordinal), "someone the building takes");
            Check(AssignReply(spot, distant, "unassign").StartsWith("True ", StringComparison.Ordinal), "and gives up again");
        });
    }

    // An unspawned building takes nobody, so the refusal says who its kind takes.
    private static void CheckWhoFits()
    {
        WithOwnerGame(game =>
        {
            Func<Building, CompAssignableToPawn, string> refusal = (building, owners) =>
            {
                game.Built(building, owners);
                building.def.building = new BuildingProperties();
                return RefusedAfter(owners, game.Sight.Deer);
            };
            CheckGolden(refusal(new StandInSpot(), new CompAssignableToPawn_MeditationSpot()), "free colonists on its map.", "a meditation spot");
            CheckGolden(refusal(new StandInSpot(), new CompAssignableToPawn_Throne()), "colonists who hold a royal title or can take one, wherever they are.", "a throne");
            CheckGolden(refusal(new StandInSpot(), new CompAssignableToPawn_Grave()), "free colonists on its map and dead colonists whose bodies lie there.", "a grave");
            CheckGolden(refusal(new StandInSpot(), new StandInOwners()), "only those its owner window lists.", "a mod's building");
            var bedOwners = new CompAssignableToPawn_Bed();
            var bed = new StandInBed();
            CheckGolden(refusal(bed, bedOwners), "free colonists on its map.", "a bed for people");
            bed.def.building.bed_humanlike = false;
            CheckGolden(RefusedAfter(bedOwners, game.Sight.Deer), "colony animals.", "a bed for animals");
        });
    }

    private static string RefusedAfter(CompAssignableToPawn owners, Pawn pawn)
    {
        const string Takes = ": it takes ";
        string refusal = (string)Invoke(OwnerReadType, "Refusal", owners, pawn);
        return refusal.Substring(refusal.IndexOf(Takes, StringComparison.Ordinal) + Takes.Length);
    }
    private static string JsonOf(object value)
    {
        return (string)Invoke("RiMCP.Util.Json", "Serialize", value);
    }

    // What a building's row says of its owners, or an empty row.
    private static string OwnersOf(Building building)
    {
        var row = new Dictionary<string, object>();
        Invoke(OwnerReadType, "AddTo", row, building);
        return JsonOf(row);
    }

    // Nobody, one of two, both, and a building that takes no owners by order now.
    private static void CheckOwnershipRows()
    {
        WithOwnerGame(game =>
        {
            Pawn deer = game.Sight.Deer;
            var owners = new StandInOwners();
            Building spot = game.Built(new StandInSpot(), owners, OwnerTwoSlots);
            const string One = "{\"id\":\"RegressionCreature5102\",\"name\":\"Deer\"}";
            const string Two = "{\"id\":\"Human7101\",\"name\":\"Ann\"}";
            CheckGolden(OwnersOf(spot), "{\"ownership\":{\"slots\":2,\"freeSlots\":2}}", "nobody's");
            owners.AssignedPawnsForReading.Add(deer);
            CheckGolden(OwnersOf(spot), "{\"ownership\":{\"owners\":[" + One + "],\"slots\":2,\"freeSlots\":1}}", "half owned");
            owners.AssignedPawnsForReading.Add(OwnerGame.Distant());
            CheckGolden(OwnersOf(spot), "{\"ownership\":{\"owners\":[" + One + "," + Two + "],\"slots\":2,\"freeSlots\":0}}", "full");
            owners.Props.maxAssignedPawnsCount = 1;
            Check(OwnersOf(spot).EndsWith("\"slots\":1,\"freeSlots\":0}}", StringComparison.Ordinal), "more owners than places");
            owners.Offered = false;
            Check(OwnersOf(spot).EndsWith("\"slots\":1,\"assignable\":false}}", StringComparison.Ordinal), "no Assign button: " + OwnersOf(spot));
        });
    }

    // Another faction's building shows its owners only when one of them is the colony's.
    private static void CheckUnseenOwners()
    {
        WithOwnerGame(game =>
        {
            Pawn deer = game.Sight.Deer;
            var owners = new StandInOwners { AnyFaction = true };
            Building spot = game.Built(new StandInSpot(), owners);
            SetSightField(spot, "factionInt", null);
            owners.AssignedPawnsForReading.Add(deer);
            CheckGolden(OwnersOf(spot), "{}", "a stranger's");
            SetSightField(deer, "factionInt", game.Sight.Player);
            CheckGolden(OwnersOf(spot), "{\"ownership\":{\"owners\":[{\"id\":\"RegressionCreature5102\",\"name\":\"Deer\"}],\"slots\":1,\"assignable\":false}}", "one of ours in a building that isn't");
            CheckGolden(OwnersOf(new StandInSpot()), "{}", "a building without an owner part");
        });
    }

    // The game's mark for a thing whose map was removed.
    private const sbyte OnRemovedMap = -3;

    private static Building Placed(Building building)
    {
        SetSightField(building, "mapIndexOrState", (sbyte)0);
        return building;
    }

    // Rescue is not offered for a downed enemy, so the places for them are a prisoner's.
    private static void CheckEnemyDowned()
    {
        WithOwnerGame(game =>
        {
            Pawn raider = game.Sight.Deer;
            Func<bool> captured = () => (bool)Invoke("RiMCP.Read.BedRead", "OnlyByCapture", raider);
            SetHealthState(raider, PawnHealthState.Down);
            Check(!captured(), "a stranger of no faction can be rescued");
            SetSightField(raider, "factionInt", game.Sight.Meet(new FactionDef(), false));
            Check(captured(), "a downed enemy can't");
            raider.guest = Blank<Pawn_GuestTracker>();
            SetSightField(raider.guest, "hostFactionInt", game.Sight.Player);
            Check(!captured(), "once held by the colony they lie where a prisoner does");
            raider.guest = null;
            SetHealthState(raider, PawnHealthState.Mobile);
            Check(!captured(), "one on their feet is nobody's patient");
        });
    }

    private static void CheckPawnOwns()
    {
        WithOwnerGame(game =>
        {
            Pawn deer = game.Sight.Deer;
            Func<object> owns = () => Invoke(OwnerReadType, "Owned", deer);
            Check(owns() == null, "a creature that can own nothing");
            deer.ownership = new Pawn_Ownership(deer);
            Check(owns() == null, "one that owns nothing");
            Building spot = Placed(game.Built(new StandInSpot(), new StandInOwners()));
            Action<string, object> own = (property, building) => typeof(Pawn_Ownership).GetProperty(property).GetSetMethod(true).Invoke(deer.ownership, new[] { building });
            own("AssignedMeditationSpot", spot);
            CheckGolden(JsonOf(owns()), "{\"meditationSpot\":\"Spot7001\"}", "a meditation spot");
            var bed = new StandInBed();
            Placed(game.Built(bed, new StandInBedOwners()));
            own("OwnedBed", bed);
            own("AssignedDeathrestCasket", bed);
            CheckGolden(JsonOf(owns()), "{\"bed\":\"Spot7001\",\"deathrestCasket\":\"Spot7001\",\"meditationSpot\":\"Spot7001\"}", "a bed and a casket too");
            SetSightField(bed, "factionInt", null);
            CheckGolden(JsonOf(owns()), "{\"meditationSpot\":\"Spot7001\"}", "a bed the player can't see the owners of");
            SetSightField(spot, "mapIndexOrState", OnRemovedMap);
            Check(owns() == null, "a spot at a camp whose map is gone");
        });
    }

    // How many of the colony's buildings list_buildings gives with these arguments, or its refusal.
    private static string ListedFor(string query)
    {
        try
        {
            return Rows(Data(Call(BuildingReads, "ListBuildings", "/v1/buildings?fields=id&" + query))["buildings"]).Count.ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception e) when (e.GetType().GetField("StatusCode") != null)
        {
            return e.GetType().GetField("StatusCode").GetValue(e) + " " + e.Message;
        }
    }

    // An id that no kind and no pawn has is looked for among those inside something too, which needs the running game,
    // so only its text is read here.
    private static void CheckFreeKinds()
    {
        WithOwnerGame(game =>
        {
            game.Built(new StandInSpot(), new StandInOwners());
            CheckGolden(ListedFor("freeFor=baby"), "0", "a kind of sleeper finds beds only");
            CheckGolden(ListedFor("filter.freeFor=Baby"), "0", "in the filter, in any case");
            CheckGolden(ListedFor("filter.freeFor=baby&freeFor=baby"), "400 Use filter or its flat arguments.", "given twice");
            CheckGolden(ListedFor("freeFor="), "1", "blank is not asked");
            CheckGolden((string)Invoke(FreeForType, "UnknownText", "visitor"), "Unknown freeFor 'visitor'. Use colonist, slave, prisoner, baby, animal, patient, or a pawn's id.", "no kind and no pawn");
        });
    }

    // What freeFor says of a building for this pawn, or null when it leaves the building out.
    private static string PlaceFor(Pawn pawn, Building building)
    {
        object asked = Invoke(FreeForType, "Parse", Current.Game.CurrentMap, pawn.ThingID);
        if (!(bool)asked.GetType().GetMethod("Takes").Invoke(asked, new object[] { building }))
        {
            return null;
        }
        var row = new Dictionary<string, object>();
        asked.GetType().GetMethod("AddTo").Invoke(asked, new object[] { row, building });
        return JsonOf(row["freeFor"]);
    }

    // A free place that takes the pawn, their own, and none that is full, refuses them or isn't the colony's.
    private static void CheckFreePlaces()
    {
        WithOwnerGame(game =>
        {
            Pawn deer = game.Sight.Deer;
            var owners = new StandInOwners();
            Building spot = game.Built(new StandInSpot(), owners);
            Check(PlaceFor(deer, spot) == null, "one that doesn't take them");
            owners.Candidates.Add(deer);
            CheckGolden(PlaceFor(deer, spot), "{\"how\":\"assign\"}", "one that takes them");
            owners.Offered = false;
            Check(PlaceFor(deer, spot) == null, "without its Assign button");
            owners.Offered = true;
            owners.AssignedPawnsForReading.Add(game.Sight.Stalker);
            Check(PlaceFor(deer, spot) == null, "a full one");
            owners.AssignedPawnsForReading.Add(deer);
            CheckGolden(PlaceFor(deer, spot), "{\"how\":\"owns\"}", "their own, however full");
            SetSightField(spot, "factionInt", null);
            SetSightField(deer, "factionInt", game.Sight.Player);
            Check(PlaceFor(deer, spot) == null, "one that isn't the colony's");
        });
    }

    private static void CheckPlaceProblems()
    {
        WithOwnerGame(game =>
        {
            Pawn deer = game.Sight.Deer;
            var owners = new StandInOwners();
            Building spot = game.Built(new StandInSpot(), owners);
            SetSightField(spot, "mapIndexOrState", (sbyte)0);
            // On the first row, where the pin's area and the map count cells alike whatever their width.
            SetSightField(spot, "positionInt", IntVec3.East);
            owners.Candidates.Add(deer);
            SetSightField(deer, "factionInt", game.Sight.Player);
            deer.playerSettings = Blank<Pawn_PlayerSettings>();
            SetSightField(deer.playerSettings, "pawn", deer);
            Action<IntVec3> restrict = cell =>
            {
                Area pen = PinAllowed(game.Sight.Map, OwnerAreaId, "Pen", cell);
                PinAreaManager(game.Sight.Map, new List<Area> { pen });
                SetSightField(deer.playerSettings, "allowedAreas", new Dictionary<Map, Area> { { game.Sight.Map, pen } });
            };
            restrict(spot.Position);
            CheckGolden(PlaceFor(deer, spot), "{\"how\":\"assign\"}", "inside the allowed area");
            restrict(spot.Position + IntVec3.East);
            CheckGolden(PlaceFor(deer, spot), "{\"how\":\"assign\",\"problems\":[\"outsideAllowedArea\"]}", "outside it");
        });
    }

    // Beside someone who isn't their partner: only an order puts two such people in one bed.
    private static void CheckStrangers()
    {
        PawnRelationDef lover = PawnRelationDefOf.Lover, fiance = PawnRelationDefOf.Fiance, spouse = PawnRelationDefOf.Spouse;
        PawnRelationDefOf.Lover = new PawnRelationDef { defName = "RegressionLover" };
        PawnRelationDefOf.Fiance = new PawnRelationDef { defName = "RegressionFiance" };
        PawnRelationDefOf.Spouse = new PawnRelationDef { defName = "RegressionSpouse" };
        try
        {
            Pawn ann = OwnerGame.Distant(), ben = OwnerGame.Distant();
            ann.def.race.intelligence = Intelligence.Humanlike;
            ann.relations = new Pawn_RelationsTracker(ann);
            Func<Pawn[], bool> stranger = others => (bool)Invoke(FreeForType, "HasStranger", others, ann);
            Check(!stranger(Array.Empty<Pawn>()), "nobody's bed");
            Check(!stranger(new[] { ann }), "their own bed");
            Check(stranger(new[] { ann, ben }), "beside someone else");
            ann.relations.DirectRelations.Add(new DirectPawnRelation(PawnRelationDefOf.Lover, ben, 0));
            Check(!stranger(new[] { ann, ben }), "beside a partner");
            Check(stranger(new[] { ben, OwnerGame.Distant() }), "beside a partner and someone else");
            ann.def.race.intelligence = Intelligence.Animal;
            Check(!stranger(new[] { OwnerGame.Distant() }), "animals don't mind");
        }
        finally
        {
            PawnRelationDefOf.Lover = lover;
            PawnRelationDefOf.Fiance = fiance;
            PawnRelationDefOf.Spouse = spouse;
        }
    }

    // A summary row says nothing of owners unless the call is about them.
    private static void CheckAskedFields()
    {
        WithOwnerGame(game =>
        {
            Building spot = game.Built(new StandInSpot(), new StandInOwners());
            object freeFor = Invoke(FreeForType, "Parse", game.Sight.Map, game.Sight.Deer.ThingID);
            string[] fields = (string[])mod.GetType("RiMCP.Shared.ReadShape", true).GetField("BuildingFields", Static).GetValue(null);
            Func<string, string, object, bool> asks = (named, category, found) =>
            {
                object request = Invoke("RiMCP.Read.ReadRequest", "FromUri", new Uri("http://localhost/v1/buildings?" + named));
                return (bool)Invoke("RiMCP.Read." + BuildingReads, "AsksExtras", Invoke("RiMCP.Read.ReadProjection", "Parse", request, fields), category, found);
            };
            Check(!asks("", null, null) && !asks("fields=id", "production", null), "a plain call");
            Check(asks("fields=id,ownership", null, null) && asks("fields=bed", null, null), "asked by name");
            Check(asks("", "bed", null), "a call for beds");
            Check(asks("", null, freeFor), "a call for a free place");
        });
    }
}
