using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

// assign_owner on a map built in the test, with buildings whose owner part is the game's own or a stand-in that says
// who it takes. Beds that claim, thrones and the list of free colonists read the game's mod list, which only a running
// game has, so those stay with tests/Replay/suites/assign_owner.json and the live checks in docs/verification.md.
internal static partial class Program
{
    private const string OwnerCommands = "RiMCP.Command.OwnerCommandService";
    private const string OwnerTooBig = "Too big";
    private const string OwnerIdeology = "Ideoligion forbids it";
    private const int OwnerSpotId = 7001;
    private const int OwnerTwoSlots = 2;

    private static void RegisterOwnerChecks()
    {
        Test("OW1_owner_refusals", CheckOwnerRefusals);
        Test("OW2_owner_replies", CheckOwnerReplies);
    }

    // A building part that says who it takes, as a mod's would.
    private class StandInOwners : CompAssignableToPawn
    {
        public List<Pawn> Candidates = new List<Pawn>();
        public AcceptanceReport Report = AcceptanceReport.WasAccepted;
        public bool Forbidden;

        public override IEnumerable<Pawn> AssigningCandidates => Candidates;

        public override AcceptanceReport CanAssignTo(Pawn pawn) => Report;

        public override bool IdeoligionForbids(Pawn pawn) => Forbidden;
    }

    // The game's building under its own name: its label reads hit points, which need the stat defs.
    private sealed class StandInSpot : Building
    {
        public override string Label => "spot";

        public override string LabelNoCount => "spot";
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
            ((System.Collections.IList)mod.GetType("RiMCP.Command.CommandReceipts", true).GetField("receipts", Static).GetValue(null)).Clear();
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
        string data = json.Substring(json.IndexOf(DataField, StringComparison.Ordinal) + DataField.Length).TrimEnd('}');
        return response.GetType().GetField("Changed").GetValue(response) + " " + data;
    }

    // The checks in order: each case also fails every check after its own.
    private static void CheckOwnerRefusals()
    {
        WithOwnerGame(game =>
        {
            var owners = new StandInOwners { Report = OwnerTooBig, Forbidden = true };
            Building spot = game.Built(Blank<StandInSpot>(), owners);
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
                + " | 409 Deer cannot be assigned to Spot: it takes free colonists on its map."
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
            Building spot = game.Built(Blank<StandInSpot>(), owners, OwnerTwoSlots);
            Pawn deer = game.Sight.Deer;
            owners.Candidates.Add(deer);
            const string Named = "\"building\":{\"ids\":{\"id\":\"Spot7001\",\"loadId\":\"Thing_Spot7001\"},\"def\":{\"defName\":\"Spot\",\"label\":\"Spot\"},\"label\":\"Spot\"},";
            const string Owned = "{" + Named + "\"owners\":[{\"ids\":{\"id\":\"RegressionCreature5102\",\"loadId\":\"Thing_RegressionCreature5102\"},\"name\":\"Deer\",\"label\":\"Deer\"}],\"slots\":2";
            const string Empty = "{" + Named + "\"owners\":[],\"slots\":2";
            CheckGolden(AssignReply(spot, deer), "True " + Owned, "assigned");
            CheckGolden(AssignReply(spot, deer), "False " + Owned + ",\"alreadySatisfied\":\"Deer already owns Spot.\"", "assigned again");
            const string Lost = ",\"unassigned\":[{\"ids\":{\"id\":\"RegressionCreature5102\",\"loadId\":\"Thing_RegressionCreature5102\"},\"name\":\"Deer\",\"label\":\"Deer\"}]";
            CheckGolden(AssignReply(spot, deer, "unassign"), "True " + Empty + Lost, "unassigned");
            CheckGolden(AssignReply(spot, deer, "unassign"), "False " + Empty + ",\"alreadySatisfied\":\"Deer does not own Spot.\"", "unassigned again");
        });
    }
}
