using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Settings;
using RiMCP.Shared;
using Verse;
using static RiMCP.Util.GameText;

namespace RiMCP.Command
{
    // Opens a main tab, whose buttons lead to every window that has no button on a thing, the one window
    // that hangs on a mechanitor's control group, a thing's information card, or an inspect tab.
    // get_dialog then pages through whatever dialog is open. Why: docs/DESIGN.md#any-window
    internal static class OpenWindowService
    {
        public const string Tool = "open_window";
        private const string DialogField = "fields";

        // These put the player's own pointer to work, or belong to the program.
        private static readonly Dictionary<string, string> ShutTabs = new Dictionary<string, string>
        {
            { "Inspect", "It shows what the player has selected; to open one of its tabs, give inspect with thingId, zoneId, worldObjectId or tile." },
            { "Architect", "It places things with the player's mouse; use place_blueprint, designate and set_zone." },
            { "Menu", "It holds saves, options and quitting, which are the player's; save_game and load_game have tools." }
        };

        // Of a reply, the most that buttons standing alone may take before they are paged with the rest.
        private const int OptionShare = 2;

        public static BridgeResponse Open(BridgeRequest request, RouteMatch route)
        {
            OpenWindowBody body = CommandUtil.ReadBody<OpenWindowBody>(request);
            string requestId = CommandUtil.ValidateRequestId(body.RequestId);
            string wrong = body.Wrong();
            if (wrong != null)
            {
                throw new CommandException(HttpStatus.BadRequest, wrong);
            }
            CommandContext context = CommandUtil.ContextFor(null);
            // The world view needs no map: a colony on the road may have none.
            if (!body.OnWorld || Current.ProgramState != ProgramState.Playing)
            {
                CommandUtil.RequireCurrentMap(context);
            }
            RequestKey key = RequestKey.For(Tool, requestId, context.Map, body.Tab, body.MechanitorId, body.Group, body.ThingId, body.Card, body.Rename, body.ZoneId, body.WorldObjectId, body.Tile, body.Inspect);
            return CommandReceipts.Once(context, key, () => Open(context, body));
        }

        private static CommandResult Open(CommandContext context, OpenWindowBody body)
        {
            if (OpenWindowBody.Given(body.Tab))
            {
                return OpenTab(body.Tab);
            }
            if (OpenWindowBody.Given(body.MechanitorId))
            {
                return OpenRecharge(context, body);
            }
            Refuse(WindowAccess.Closed(BridgeRuntime.Access));
            Refuse(DebugSettings.godMode ? "God mode is on, and tabs and information cards then have development buttons that look like the game's own. Try again once the player turns it off." : null);
            if (body.Rename == true)
            {
                return OpenRename(context, body.ThingId);
            }
            return body.Card == true ? OpenCard(context, body.ThingId) : InspectTabOpener.Open(InspectTarget(body), body.Inspect);
        }

        public static BridgeResponse GetDialog(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.FromMap(request);
            Interaction interaction = Interactions.OpenNow.FirstOrDefault(each => each.Id == route["interactionId"]);
            if (interaction == null)
            {
                return BridgeResponse.Error(HttpStatus.NotFound, "No dialog '" + route["interactionId"] + "' is open. get_events lists the dialogs agents have open.");
            }
            if (!request.Again)
            {
                WindowView.Outdate();
            }
            Dictionary<string, object> data = (Dictionary<string, object>)Interactions.Describe(interaction);
            DrawnPage shown = interaction.Dialog.View?.Page;
            if (shown == null)
            {
                return ReadEnvelope.Ok(context, data);
            }
            string search = context.Request.Get("search");
            List<DrawnRow> rows = shown.Rows.Where(row => Mentions(row, search)).ToList();
            object[] options = WindowView.OptionRows(rows).ToArray();
            int left = ReadReplyBudget.MaxBytes(context.Request) / OptionShare;
            bool crowded = WindowView.Fit(options, ref left).Length < options.Length;
            Page<object> page = new Page<object>(crowded ? rows.Select(row => row.ToDto()) : WindowView.FieldRows(rows), context.Request);
            data[DialogField] = page.Items.ToArray();
            data["options"] = crowded ? Array.Empty<object>() : options;
            data.Remove("omitted");
            data.Remove("hint");
            return ReadEnvelope.Ok(context, data, page.Truncated, page.NextCursor, DialogField);
        }

        // Why an answer to this dialog is held back now, or null.
        public static string Withheld(Interaction interaction)
        {
            string off = WindowAccess.Refusal(BridgeRuntime.Access, interaction);
            if (off != null)
            {
                return off;
            }
            bool nobodys = interaction.Tool == BlockingWindows.Tool && interaction.Dialog.View != null;
            return nobodys && !WindowOwners.MayOffer(interaction.Dialog.Window)
                ? "The player opened this window, so it is theirs to answer unless Unattended play is on and they are away."
                : null;
        }

        private static bool Mentions(DrawnRow row, string search)
        {
            return string.IsNullOrEmpty(search) || Has(row.Text, search) || row.Controls.Any(control => Has(control.Text, search) || Has(control.Value, search));
        }

        private static bool Has(string text, string search)
        {
            return text != null && text.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static CommandResult OpenTab(string name)
        {
            MainButtonDef tab = FindTab(name);
            string label = Clean(tab.LabelCap.Resolve());
            AgentLog.About("Open the " + label + " tab");
            ActionOrigin origin = GameActions.Of(new[] { tab.tabWindowClass });
            Press.Check(origin);
            Refuse(WindowAccess.Closed(BridgeRuntime.Access));
            InspectTabOpener.RequireNoDialog();
            Refuse(tab.closesWorldView && InspectTabs.WorldShown() ? "The world view is on the player's screen, and this tab would close it. Show the colony first with focus_camera." : null);
            MainButtonDef open = Find.MainTabsRoot.OpenTab;
            if (open != null && open != MainButtonDefOf.Inspect)
            {
                RequireOurs(open);
            }
            return Report("Opened the " + label + " tab", label, origin, null, () => Find.MainTabsRoot.SetCurrentTab(tab));
        }

        internal static void RequireOurs(MainButtonDef open)
        {
            Interaction owner = Interactions.OwnerOf(open.TabWindow);
            if (owner == null)
            {
                throw new CommandException(HttpStatus.Conflict, "The player has the " + Clean(open.LabelCap.Resolve()) + " tab open, and only one can be; try again when they close it.");
            }
            Refuse(owner.Tool == Tool ? "Your " + Clean(open.LabelCap.Resolve()) + " tab is still open as " + owner.Id + "; close it first with answer_dialog and cancel." : null);
        }

        private static CommandResult OpenRecharge(CommandContext context, OpenWindowBody body)
        {
            Pawn mechanitor = CommandUtil.ResolvePlayerControlledPawn(context, body.MechanitorId);
            AgentLog.About("Open recharge settings", mechanitor);
            MechanitorControlGroup group = MechGroupService.GroupFor(mechanitor, body.Group);
            Refuse(WindowAccess.Closed(BridgeRuntime.Access));
            return Report("Opened recharge settings", "Recharge settings", new ActionOrigin(), mechanitor, () => Find.WindowStack.Add(new Dialog_RechargeSettings(group)));
        }

        // Its Permits tab is where a titled colonist's permit points are spent.
        private static CommandResult OpenCard(CommandContext context, string id)
        {
            Thing thing = CardThing(context, id);
            string subject = "information card of " + Clean(thing.LabelShortCap);
            AgentLog.About("Open the " + subject, thing);
            RequireNoCard();
            // One in a caravan can't be selected on a map, as the subject of a press is.
            return Report("Opened the " + subject, "Information card", new ActionOrigin(), thing.Spawned ? thing : null, () => Find.WindowStack.Add(new Dialog_InfoCard(thing)));
        }

        private static CommandResult OpenRename(CommandContext context, string id)
        {
            Thing thing = CardThing(context, id);
            string label = Clean(thing.LabelShortCap);
            AgentLog.About("Rename " + label, thing);
            Window window = RenameButton.For(thing);
            Refuse(window == null ? "The game has no rename button for " + label + ". A colonist's is in the Bio tab: open_window with inspect character." : null);
            return Report("Opened the rename window of " + label, "Rename " + label, new ActionOrigin(), thing.Spawned ? thing : null, () => Find.WindowStack.Add(window));
        }

        // Anything in sight on a map, and the colony's own people and animals wherever they are.
        private static Thing CardThing(CommandContext context, string id)
        {
            Thing thing = CameraCommandService.FindThing(null, id) ?? CommandUtil.FindColonyPawn(context, id);
            Pawn pawn = thing as Pawn;
            if (thing == null || pawn != null && pawn.IsHiddenFromPlayer())
            {
                throw new CommandException(HttpStatus.NotFound, "No visible thing or colony member '" + id + "'.");
            }
            return thing;
        }

        private static void RequireNoCard()
        {
            Dialog_InfoCard open = Find.WindowStack.WindowOfType<Dialog_InfoCard>();
            if (open == null)
            {
                return;
            }
            Interaction owner = Interactions.OwnerOf(open);
            Refuse(owner == null ? "The player has an information card open, and only one can be; try again when they close it."
                : "An information card is already open as " + owner.Id + "; close it first with answer_dialog and cancel.");
        }

        private static object InspectTarget(OpenWindowBody body)
        {
            if (body.WorldObjectId.HasValue)
            {
                return CameraCommandService.WorldTarget(body.WorldObjectId.Value);
            }
            if (OpenWindowBody.Given(body.Tile))
            {
                return CaravanTiles.RequireTile(body.Tile);
            }
            object target = OpenWindowBody.Given(body.ZoneId) ? (object)CameraCommandService.FindZone(null, body.ZoneId) : SelectableThing(body.ThingId);
            if (target == null)
            {
                throw new CommandException(HttpStatus.NotFound, "The player could select no '" + (body.ZoneId ?? body.ThingId) + "' on any map. For someone in a caravan, open the caravan's tabs with worldObjectId.");
            }
            return target;
        }

        // By the game's own rule, which leaves out what is in fog or hidden.
        private static Thing SelectableThing(string id)
        {
            Thing thing = CameraCommandService.FindThing(null, id);
            return thing != null && ThingSelectionUtility.SelectableByMapClick(thing) ? thing : null;
        }

        private static CommandResult Report(string done, string subject, ActionOrigin origin, Thing selected, Action open)
        {
            List<Window> before = FollowUps.Snapshot();
            PlayerView view = PlayerView.Now();
            open();
            view?.GiveBackTool();
            List<Window> opened = FollowUps.OpenedSince(before);
            if (opened.Count == 0)
            {
                throw new CommandException(HttpStatus.Conflict, "The game did not open it.");
            }
            Dictionary<string, object> data = Dto.Obj(Dto.Field("opened", subject));
            AgentLog.Done(done, selected);
            FollowUps.Report(data, Tool, subject, opened, null, selected, origin);
            return new CommandResult(true, data);
        }

        private static MainButtonDef FindTab(string name)
        {
            List<MainButtonDef> tabs = DefDatabase<MainButtonDef>.AllDefsListForReading.Where(def => def.tabWindowClass != null).ToList();
            MainButtonDef tab = tabs.FirstOrDefault(def => Named(def, name));
            if (tab == null)
            {
                throw new CommandException(HttpStatus.NotFound, "No main tab '" + name + "'. The tabs are " + string.Join(", ", tabs.Where(Offered).Select(def => def.defName).ToArray()) + ".");
            }
            Refuse(ShutReason(tab.defName, tab.tabWindowClass));
            Refuse(tab.Worker.Visible && !tab.Worker.Disabled ? null : "The game does not offer the " + tab.defName + " tab now.");
            return tab;
        }

        private static bool Offered(MainButtonDef tab)
        {
            return ShutReason(tab.defName, tab.tabWindowClass) == null && tab.Worker.Visible;
        }

        internal static string ShutReason(string defName, Type window)
        {
            string reason;
            return ShutTabs.TryGetValue(defName, out reason) ? "Agents cannot open the " + defName + " tab. " + reason : WindowDialog.Bar(window);
        }

        private static bool Named(MainButtonDef tab, string name)
        {
            return string.Equals(tab.defName, name.Trim(), StringComparison.OrdinalIgnoreCase) || string.Equals(Clean(tab.LabelCap.Resolve()), name.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private static void Refuse(string reason)
        {
            if (reason != null)
            {
                throw new CommandException(HttpStatus.Conflict, reason);
            }
        }
    }
}
