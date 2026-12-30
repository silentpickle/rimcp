#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using RiMCP.Command;
using RiMCP.Read;
using RiMCP.Settings;
using RiMCP.Shared;

namespace RiMCP.Bridge
{
    internal static class BridgeRouter
    {
        private static readonly Dictionary<string, BridgeRoute.Handler> Handlers = new Dictionary<string, BridgeRoute.Handler>
        {
            { "game-context", GameReadService.GetGameContext },
            { "mods", ModReadService.ListMods },
            { "mod", ModReadService.GetMod },
            { "export-reference", ReferenceExport.Export },
            { "game-log", GameLogReadService.GetLog },
            { "game-settings", GameSettingsReadService.GetSettings },
            { "set-game-settings", GameSettingsCommandService.SetSettings },
            { "colony-status", GameReadService.GetColonyStatus },
            { "turn-digest", DigestReadService.GetTurnDigest },
            { "pawns", PawnReadService.ListPawns },
            { "pawn", PawnReadService.GetPawn },
            { "resources", ResourceReadService.ListResources },
            { "things", ThingReadService.FindThings },
            { "plants", PlantReadService.ListPlants },
            { "map-view", MapViewReadService.GetMapView },
            { "map-survey", MapSurveyReadService.GetMapSurvey },
            { "designate", DesignationCommandService.Designate },
            { "set-zone", ZoneCommandService.SetZone },
            { "set-storage", ZoneCommandService.SetStorage },
            { "set-growing-zone", ZoneCommandService.SetGrowingZone },
            { "check-placement", BuildService.CheckPlacement },
            { "place-floor", SurfacePlanService.PlaceFloor },
            { "smooth-walls", SurfacePlanService.SmoothWalls },
            { "build-roof", SurfacePlanService.BuildRoof },
            { "place-blueprint", BuildService.PlaceBlueprint },
            { "set-area", ZoneCommandService.SetArea },
            { "order-pawn", PawnOrderCommandService.OrderPawn },
            { "order-pawns", PawnOrderCommandService.OrderPawns },
            { "preview-rescue", PawnOrderCommandService.PreviewRescue },
            { "work", WorkReadService.ListWork },
            { "construction", ConstructionReadService.GetConstruction },
            { "production", ProductionReadService.ListProduction },
            { "bill", ProductionReadService.GetBill },
            { "set-bill", ProductionCommandService.SetBill },
            { "workshops", ProductionReadService.ListWorkshops },
            { "workshop", ProductionReadService.GetWorkshop },
            { "add-bill-to-workshop", ProductionCommandService.AddBillToWorkshop },
            { "zones", ZoneReadService.ListZones },
            { "zone", ZoneReadService.GetZone },
            { "environment", EnvironmentReadService.GetEnvironment },
            { "power", PowerReadService.GetPower },
            { "threats", ThreatReadService.ListThreats },
            { "research", ResearchReadService.GetResearch },
            { "ideoligions", IdeoligionReadService.ListIdeoligions },
            { "ideoligion", IdeoligionReadService.GetIdeoligion },
            { "preview-ritual", RitualCommandService.Preview },
            { "start-ritual", RitualCommandService.Start },
            { "quests", QuestWorldReadService.ListQuests },
            { "events", EventReadService.GetEvents },
            { "answer-letter", DecisionCommandService.AnswerLetter },
            { "clear-notifications", NotificationCommandService.Clear },
            { "respond-to-quest", DecisionCommandService.RespondToQuest },
            { "tell-player", NoteCommandService.TellPlayer },
            { "focus-camera", CameraCommandService.FocusCamera },
            { "answer-dialog", DecisionCommandService.AnswerDialog },
            { "assign-owner", OwnerCommandService.AssignOwner },
            { "pawn-actions", PawnActionService.ListPawnActions },
            { "choose-pawn-action", PawnActionService.ChoosePawnAction },
            { "gizmos", GizmoService.ListGizmos },
            { "set-building-toggle", GizmoService.SetBuildingToggle },
            { "set-building-toggles", GizmoService.SetBuildingToggles },
            { "set-target-temperature", TemperatureCommandService.SetTargetTemperature },
            { "use-gizmo", GizmoService.UseGizmo },
            { "set-stepper", GizmoService.SetStepper },
            { "buildings", BuildingReadService.ListBuildings },
            { "building", BuildingReadService.GetBuilding },
            { "world", QuestWorldReadService.ListWorld },
            { "caravans", CaravanService.List },
            { "caravan-candidates", CaravanDraftService.List },
            { "preview-caravan-draft", CaravanDraftService.Preview },
            { "commit-caravan-draft", CaravanDraftService.Commit },
            { "preview-caravan-route", CaravanService.Preview },
            { "set-caravan-route", CaravanService.SetRoute },
            { "settle-caravan", SettleService.Settle },
            { "preview-launch", LaunchService.Preview },
            { "commit-launch", LaunchService.Commit },
            { "defs-search", DefReadService.SearchDefs },
            { "def", DefReadService.GetDef },
            { "info", InfoCardReadService.GetInfo },
            { "set-pawn-drafted", PawnCommandService.SetDrafted },
            { "set-pawn-work-priority", PawnCommandService.SetWorkPriority },
            { "set-work-priorities", PawnCommandService.SetWorkPriorities },
            { "set-pawn-assignment", PawnAssignmentCommandService.SetAssignment },
            { "set-pawn-assignments", PawnAssignmentCommandService.SetAssignments },
            { "designate-animal", AnimalCommandService.SetDesignation },
            { "set-animal-training", AnimalCommandService.SetTraining },
            { "set-research-current", ResearchCommandService.SetCurrent },
            { "set-game-speed", TimeCommandService.SetGameSpeed },
            { "advance-time", TimeCommandService.StartAdvance },
            { "get-advance", TimeCommandService.GetAdvance },
            { "get-operation", SessionCommandService.GetOperation },
            { "cancel-operation", SessionCommandService.CancelOperation },
            { "list-saves", SessionCommandService.ListSaves },
            { "save-game", SessionCommandService.SaveGame },
            { "load-game", SessionCommandService.LoadGame },
            { "leave-game", SessionCommandService.LeaveGame },
            { "list-scenarios", SetupCommandService.ListScenarios },
            { "preview-scenario", SetupCommandService.PreviewScenario },
            { "get-setup", SetupCommandService.GetSetup },
            { "find-starting-sites", SetupCommandService.FindStartingSites },
            { "start-setup", SetupCommandService.StartSetup },
            { "cancel-setup", SetupCommandService.CancelSetup },
            { "setup-back", SetupCommandService.SetupBack },
            { "set-setup-storyteller", SetupCommandService.SetStoryteller },
            { "generate-world", SetupCommandService.GenerateWorld },
            { "choose-starting-site", SetupCommandService.ChooseStartingSite },
            { "set-setup-ideoligion", SetupCommandService.SetIdeoligion },
            { "edit-setup-ideoligion", SetupCommandService.EditIdeoligion },
            { "set-starting-pawns", SetupCommandService.SetStartingPawns },
            { "start-game", SetupCommandService.StartGame },
            { "answer-confirmation", SetupCommandService.AnswerConfirmation },
            { "tools", ToolReadService.GetTools },
            { "access", (request, route) => ToolReadService.GetAccess(BridgeRuntime.Access) },
            { "agent-log", AgentLogReadService.GetLog },
            { "spawn-test-incident", TestIncidentService.Spawn },
            { "preview-trade", TradeService.Preview },
            { "commit-trade", TradeService.Commit },
            { "drop-caravan-cargo", CaravanCargo.Drop },
            { "order-caravan", CaravanOrders.Order },
            { "dialog", OpenWindowService.GetDialog },
            { "open-window", OpenWindowService.Open },
            { "preview-fight", FightPlanService.PreviewFight },
            { "preview-fire", FirePlanService.PreviewFire },
            { "operations", SurgeryReadService.List },
            { "set-operation", SurgeryCommandService.Set },
            { "mech-groups", MechGroupService.List },
            { "anomaly", AnomalyReadService.GetAnomaly },
            { "set-mech-group", MechGroupService.Set },
            { "screen", ScreenReadService.GetScreen },
            { "colony-log", ColonyLogReadService.GetColonyLog },
            { "follow-camera", CameraFollow.Follow },
            { "set-caption", CaptionCommandService.SetCaption },
            { "hide-interface", CleanShot.HideInterface },
            { "pawn-card", PawnCardCommandService.Show },
            { "history", HistoryTab.GetHistory },
            { "play-tour", CameraTour.Play }
        };

        // While RimWorld loads, saves, or changes games, the game may be half built, so only these
        // answer: they read the operation registry, not the game.
        private static readonly HashSet<string> AnswerWhileBusy = new HashSet<string> { "get-operation", "cancel-operation", "tools" };

        // While an operation holds the game unchanged (between a save and the leave or load after
        // it), changes are refused, except stopping or answering that operation.
        private static readonly HashSet<string> ChangeWhileHeld = new HashSet<string> { "cancel-operation", "answer-confirmation" };

        private static readonly BridgeRoute[] Routes = CreateRoutes();

        static BridgeRouter()
        {
            ToolManifest.Validate(Handlers.Keys);
        }

        public static BridgeResponse Handle(BridgeRequest bridgeRequest)
        {
            try
            {
                bool pathMatched = false;
                foreach (BridgeRoute route in Routes)
                {
                    var match = route.MatchPath(bridgeRequest.Uri.AbsolutePath);
                    if (match == null)
                    {
                        continue;
                    }

                    pathMatched = true;
                    if (route.MethodMatches(bridgeRequest.Method))
                    {
                        bool preview = IsPreview(route, bridgeRequest);
                        return !preview && Logged(route) ? Recorded(route, bridgeRequest, match) : Dispatch(route, bridgeRequest, match, preview);
                    }
                }

                return pathMatched ? BridgeResponse.Error(HttpStatus.MethodNotAllowed, "Method not allowed for endpoint.") : BridgeResponse.Error(HttpStatus.NotFound, "Unknown endpoint.");
            }
            catch (BridgeException ex)
            {
                return BridgeResponse.Error(ex.StatusCode, ex.Message);
            }
            catch (Exception ex)
            {
                LogFailure(ex);
                return BridgeResponse.Error(HttpStatus.InternalServerError, ex.GetType().Name + ": " + ex.Message);
            }
        }

        // With the stack trace, once per kind of failure, so a player's bug report has it.
        internal static void LogFailure(Exception ex)
        {
            try
            {
                Verse.Log.WarningOnce("RimMCP: a request failed: " + ex, (ex.GetType().FullName + ex.Message).GetHashCode());
            }
            catch
            {
                // Logging must never fail the reply.
            }
        }

        // Calls that change the game go into the agent log, refused ones included.
        private static bool Logged(BridgeRoute route)
        {
            return route.Spec.Name != null && !route.MethodMatches("GET") && !Unlogged.Contains(route.Spec.Name);
        }

        private static readonly HashSet<string> PreviewHandlers = new HashSet<string>
        {
            "place-blueprint", "build-roof", "place-floor", "smooth-walls", "set-operation", "clear-notifications"
        };

        // A call that changes nothing though it is sent as a change: a tool that only previews, or preview: true.
        private static bool IsPreview(BridgeRoute route, BridgeRequest request)
        {
            if (!route.MethodMatches("GET") && route.Spec.ReadsOnly)
            {
                return true;
            }
            return PreviewHandlers.Contains(route.Spec.HandlerId) && request.Envelope.Preview;
        }

        // A camera move changes only the view; logging each would bury what agents did.
        private static readonly HashSet<string> Unlogged = new HashSet<string> { "find_starting_sites", "focus_camera", "follow_camera", "play_tour", "set_caption", "hide_interface", "show_pawn_card" };

        private static BridgeResponse Recorded(BridgeRoute route, BridgeRequest bridgeRequest, RouteMatch match)
        {
            AgentLog.Begin(route.Spec.Name, bridgeRequest.Client);
            BridgeResponse response;
            try
            {
                response = Dispatch(route, bridgeRequest, match);
            }
            catch (BridgeException ex)
            {
                AgentLog.End(ex.StatusCode, ex.Message, null);
                throw;
            }
            catch (Exception ex)
            {
                AgentLog.End(HttpStatus.InternalServerError, ex.GetType().Name + ": " + ex.Message, null);
                throw;
            }
            AgentLog.End(response.StatusCode, response.ErrorMessage, response.Changed);
            return response;
        }

        // A section the tool does not list is refused, not ignored, so the agent learns the right name.
        private static string? IncludeRefusal(ToolSpec spec, BridgeRequest request)
        {
            List<string> asked = ReadRequest.FromUri(request.Uri).Include.ToList();
            if (asked.Count == 0 || spec.Name == null)
            {
                return null;
            }
            object value;
            var properties = spec.InputSchema.TryGetValue("properties", out value) ? value as Dictionary<string, object> : null;
            var include = properties != null && properties.TryGetValue("include", out value) ? value as Dictionary<string, object> : null;
            var items = include != null && include.TryGetValue("items", out value) ? value as Dictionary<string, object> : null;
            string[] sections = items != null && items.TryGetValue("enum", out value) ? value as string[] ?? new string[0] : new string[0];
            if (sections.Length == 0)
            {
                return spec.Name + " takes no include.";
            }
            List<string> unknown = asked.Where(section => !sections.Contains(section, StringComparer.OrdinalIgnoreCase)).ToList();
            return unknown.Count == 0 ? null : spec.Name + " has no include section " + string.Join(", ", unknown.ToArray()) + "; it has " + string.Join(", ", sections) + ".";
        }

        private static BridgeResponse Dispatch(BridgeRoute route, BridgeRequest bridgeRequest, RouteMatch match, bool preview = false)
        {
            DispatchCall call = new DispatchCall(route, bridgeRequest, preview);
            foreach (Func<DispatchCall, BridgeResponse?> guard in DispatchGuards)
            {
                BridgeResponse? refusal = guard(call);
                if (refusal != null)
                {
                    return refusal;
                }
            }
            BridgeResponse response = route.Handle(bridgeRequest, match);
            if (!call.IsChange)
            {
                // A read is simply made again, so that it fits what it shows to its budget.
                bridgeRequest.Again = true;
                response.Rebuild = () => route.Handle(bridgeRequest, match);
            }
            return response;
        }

        // Run in this order; the first refusal is the reply. Access comes first, so a refused tool is
        // not counted as called; the game's state is checked last, and for changes only.
        private static readonly Func<DispatchCall, BridgeResponse?>[] DispatchGuards =
        {
            RefuseWhenDisabled,
            RefuseToolOff,
            CountToolCall,
            RefuseUnknownInclude,
            RefuseWhileChangingGames,
            RefuseInMultiplayer,
            ReadChangeGuard,
            RefuseUnknownKeys,
            RefuseWhileHeld,
            RefuseOtherLoad,
        };

        // One request on its way through the guards. Changes also carry the recorded request they
        // retry, found by ReadChangeGuard.
        private sealed class DispatchCall
        {
            public readonly BridgeRoute Route;
            public readonly BridgeRequest Request;
            public readonly bool Preview;
            public readonly bool IsChange;
            public readonly AccessState Access = BridgeRuntime.Access;
            public RequestRecord? Retried;

            public DispatchCall(BridgeRoute route, BridgeRequest request, bool preview)
            {
                Route = route;
                Request = request;
                Preview = preview;
                IsChange = !route.MethodMatches("GET");
            }
        }

        private static BridgeResponse? RefuseWhenDisabled(DispatchCall call)
        {
            return call.Access.Enabled ? null : BridgeResponse.Error(HttpStatus.Forbidden, "RimMCP is disabled in its settings.");
        }

        private static BridgeResponse? RefuseToolOff(DispatchCall call)
        {
            ToolSpec spec = call.Route.Spec;
            if (call.Access.AllowsTool(spec))
            {
                return null;
            }
            string access = " in RimMCP settings (access: " + AccessPresets.Label(call.Access.Preset) + ").";
            return BridgeResponse.Error(HttpStatus.Forbidden, call.Access.Allows(spec.Group)
                ? spec.Name + " is turned off" + access
                // Allows is true of a route with no group.
                : (spec.Name ?? call.Route.Template) + " is disabled: the " + ToolGroups.Label(spec.Group!) + " group is off" + access);
        }

        // Not a refusal: every call that passes access counts toward the agent activity shown in game.
        private static BridgeResponse? CountToolCall(DispatchCall call)
        {
            if (call.Route.Spec.Name != null)
            {
                BridgeRuntime.CountCall(call.Route.Spec.Name);
            }
            return null;
        }

        private static BridgeResponse? RefuseUnknownInclude(DispatchCall call)
        {
            string? unknownSection = call.IsChange ? null : IncludeRefusal(call.Route.Spec, call.Request);
            return unknownSection == null ? null : BridgeResponse.Error(HttpStatus.BadRequest, unknownSection);
        }

        private static BridgeResponse? RefuseWhileChangingGames(DispatchCall call)
        {
            if (AnswerWhileBusy.Contains(call.Route.Spec.HandlerId) || !GameIsChanging())
            {
                return null;
            }
            Operation? changing = OperationRunner.Active;
            return BridgeResponse.Error(HttpStatus.ServiceUnavailable, "RimWorld is loading, saving, or changing games" + (changing == null ? "" : " (operation " + changing.Id + ", " + changing.Tool + ")") + ", so the game cannot be read or changed right now. Check progress with get_operation, then try again.");
        }

        private static BridgeResponse? RefuseInMultiplayer(DispatchCall call)
        {
            if (!call.IsChange || call.Preview || !GameContext.InMultiplayer)
            {
                return null;
            }
            return BridgeResponse.Error(HttpStatus.Conflict, "RimMCP does not change the game or control time during a Multiplayer session, so every player's game stays in sync. Reads still work.");
        }

        // Refuses a change whose body can't be read, and finds the request it retries. A retry
        // of a request already recorded gets its operation back: while that operation holds the game,
        // and after it loaded another game. The registry refuses a requestId reused with other arguments.
        private static BridgeResponse? ReadChangeGuard(DispatchCall call)
        {
            if (!call.IsChange)
            {
                return null;
            }
            RequestEnvelope body = call.Request.Envelope;
            if (body.Error != null)
            {
                return BridgeResponse.Error(HttpStatus.BadRequest, "Invalid JSON body: " + body.Error);
            }
            RequestRecord? retried = call.Preview ? null : OperationRunner.FindRequest(body.RequestId);
            call.Retried = retried != null && retried.Tool == call.Route.Spec.Name ? retried : null;
            return null;
        }

        // A key the tool doesn't have is refused, not ignored, as the helper does for its callers.
        // Why: docs/DESIGN.md#arguments-a-tool-does-not-have
        private static BridgeResponse? RefuseUnknownKeys(DispatchCall call)
        {
            if (!call.IsChange)
            {
                return null;
            }
            ToolSpec spec = call.Route.Spec;
            string[] unknown = call.Request.Envelope.Keys.Except(spec.BodyKeys).Except(EnvelopeKeys).ToArray();
            if (unknown.Length == 0)
            {
                return null;
            }
            string takes = spec.BodyKeys.Length == 0 ? "nothing in its body" : string.Join(", ", spec.BodyKeys);
            return BridgeResponse.Error(HttpStatus.BadRequest, spec.Name + " has no body field " + string.Join(", ", unknown) + "; it takes " + takes + ".");
        }

        // Read here for every change, so a tool need not list them.
        private static readonly string[] EnvelopeKeys = { RequestEnvelope.ExpectedLoadIdKey, RequestEnvelope.RequestIdKey };

        private static BridgeResponse? RefuseWhileHeld(DispatchCall call)
        {
            Operation? holding = OperationRunner.ProtectingGame ? OperationRunner.Active : null;
            if (!call.IsChange || call.Preview || holding == null || ChangeWhileHeld.Contains(call.Route.Spec.HandlerId))
            {
                return null;
            }
            if (call.Retried != null && call.Retried.OperationId == holding.Id)
            {
                return null;
            }
            return BridgeResponse.Error(HttpStatus.Conflict, "Operation " + holding.Id + " (" + holding.Tool + ") saved the colony and is about to replace the game, so the game is held unchanged until then. Check it with get_operation.");
        }

        private static BridgeResponse? RefuseOtherLoad(DispatchCall call)
        {
            if (!call.IsChange)
            {
                return null;
            }
            // Read on every change, as before: reading LoadId is what notices a newly loaded game.
            string? loaded = GameContext.LoadId;
            string? expected = call.Request.Envelope.ExpectedLoadId;
            if (expected == null || expected == loaded || call.Retried != null)
            {
                return null;
            }
            return BridgeResponse.Error(HttpStatus.Conflict, "This command expected load " + expected + ", but the loaded game is " + (loaded ?? "none") + ". Another save was loaded; read the colony again before acting.");
        }

        private static bool GameIsChanging()
        {
            return OperationRunner.ReplacingGame || Verse.LongEventHandler.AnyEventNowOrWaiting;
        }

        private static BridgeRoute[] CreateRoutes()
        {
            return ToolManifest.All
                .Select(spec => BridgeRoute.Create(spec, Handlers[spec.HandlerId]))
                .ToArray();
        }

    }
}
