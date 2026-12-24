using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Bridge;
using RiMCP.Read;
using UnityEngine;
using Verse;
using static RiMCP.Util.GameText;

namespace RiMCP.Command
{
    // Opens an inspect tab of a thing, zone, world object or world tile for an agent to read and press.
    // It shows on the player's screen, so it never moves their camera and gives way to them.
    // Why: docs/DESIGN.md#any-window
    internal static class InspectTabOpener
    {
        // Tabs that another tool does more directly, by the name of the class or of one it derives from.
        private static readonly Dictionary<string, string> Better = new Dictionary<string, string>
        {
            { "ITab_Bills", "add_bill_to_workshop and set_bill" },
            { "ITab_Storage", "set_storage" },
            { "ITab_Pawn_Health", "set_operation, and set_pawn_assignment for medical care" },
            { "ITab_Pawn_Visitor", "set_pawn_assignment" },
            { "ITab_Pawn_Training", "set_animal_training" },
            { "ITab_Pawn_Feeding", "set_pawn_assignment" },
            { "ITab_Entity", "set_pawn_assignment" },
            { "WITab_Caravan_Gear", "order_caravan with equip or unequip, as this tab is worked by dragging" },
            { "WITab_Caravan_Items", "drop_caravan_cargo" }
        };

        public static CommandResult Open(object target, string asked)
        {
            string label = LabelOf(target);
            AgentLog.About("Open the " + (asked ?? "inspect") + " tab of " + label, target);
            Press.Check(new ActionOrigin());
            Refuse(WindowDialog.Unreadable());
            Refuse(NotShown(CameraInspect.OfWorld(target), InspectTabs.WorldShown(), SamePlace(target)));
            Refuse(PlayersTurn(CameraWatch.HoldRemaining(Time.realtimeSinceStartup), WindowTurns.PlayerActing()));
            RequireNoneOpen();
            PlayerSelection before = new PlayerSelection();
            bool opened = false;
            try
            {
                object selected = CameraInspect.Select(target);
                InspectTabBase tab = TabNamed(asked, label);
                ActionOrigin origin = GameActions.Of(new[] { tab.GetType() });
                Press.Check(origin);
                Refuse(WindowDialog.Bar(tab.GetType()));
                InspectTabs.Show(InspectTabs.Pane(), tab);
                opened = InspectTabs.OpenNow(InspectTabs.Pane()) == tab;
                Refuse(opened ? null : "The game did not open it.");
                return Report(tab, label, selected, before, origin);
            }
            finally
            {
                if (!opened)
                {
                    before.Restore();
                }
            }
        }

        // The dialog of the inspect tab an agent has open now, or null.
        public static Interaction OpenDialog()
        {
            return Interactions.OpenNow.FirstOrDefault(each => each.PageKey is InspectTabDialog);
        }

        public static void RequireNoDialog()
        {
            Interaction ours = OpenDialog();
            Refuse(ours == null ? null : "Your " + ours.Subject + " is still open as " + ours.Id + "; close it first with answer_dialog and cancel.");
        }

        // The tool that does what a tab does in fewer calls, or null.
        internal static string BetterTool(Type tab)
        {
            string tool = null;
            for (Type each = tab; each != null && tool == null; each = each.BaseType)
            {
                Better.TryGetValue(each.Name, out tool);
            }
            return tool;
        }

        // Why this target's tabs can't be drawn on what the player is looking at, or null. Showing it is
        // focus_camera's to do, which knows when the camera is the player's.
        internal static string NotShown(bool ofWorld, bool worldShown, bool samePlace)
        {
            if (ofWorld && !worldShown)
            {
                return "Its tabs show only in the world view. Go there first with focus_camera and a worldObjectId, such as your colony's from list_world.";
            }
            if (!ofWorld && worldShown)
            {
                return "The world view is on the screen. Show it on its map first, with focus_camera and targetId.";
            }
            if (samePlace)
            {
                return null;
            }
            return ofWorld ? "That tile is on another layer of the planet than the one shown." : "It is on another map than the one shown. Show it first with focus_camera and targetId.";
        }

        private static bool SamePlace(object target)
        {
            if (target is PlanetTile)
            {
                return ((PlanetTile)target).Layer == PlanetLayer.Selected;
            }
            return target is WorldObject || MapOf(target) == Find.CurrentMap;
        }

        // The player's own hands come first: what they look at stays as it is while they are at it.
        internal static string PlayersTurn(float? hold, bool acting)
        {
            if (hold.HasValue)
            {
                return "The player moved the camera moments ago, so what they have selected stays. Try again in " + (int)Math.Ceiling(hold.Value) + " seconds.";
            }
            return acting ? "The player is using the mouse or keyboard in the game; try again in a moment." : null;
        }

        private static Map MapOf(object target)
        {
            Zone zone = target as Zone;
            return zone != null ? zone.Map : ((Thing)target).MapHeld;
        }

        private static string LabelOf(object target)
        {
            Thing thing = target as Thing;
            Zone zone = target as Zone;
            WorldObject worldObject = target as WorldObject;
            return thing != null ? Clean(thing.LabelShortCap) : zone != null ? Clean(zone.label) : worldObject != null ? Clean(worldObject.LabelCap) : "tile " + ReadUtil.TileId(target);
        }

        private static void RequireNoneOpen()
        {
            RequireNoDialog();
            MainButtonDef main = Find.MainTabsRoot.OpenTab;
            if (main != null && main != MainButtonDefOf.Inspect)
            {
                OpenWindowService.RequireOurs(main);
                // The world's inspect pane shows only with no main tab open.
                Find.MainTabsRoot.EscapeCurrentTab(false);
            }
            MainButtonDef showsPane = InspectTabs.WorldShown() ? null : MainButtonDefOf.Inspect;
            InspectTabBase open = main == showsPane ? InspectTabs.OpenNow(InspectTabs.Pane()) : null;
            Refuse(open == null ? null : "The player's screen has the " + InspectTabs.Name(open) + " inspect tab open. If focus_camera opened it for viewers, close it there with inspect none; else it is the player's, so try again when they close it.");
        }

        private static InspectTabBase TabNamed(string asked, string label)
        {
            IInspectPane pane = InspectTabs.Pane();
            InspectTabBase tab = asked == null ? null : InspectTabs.ByName(pane, asked);
            if (tab != null)
            {
                return tab;
            }
            string[] names = InspectTabs.Names(pane);
            string shown = names.Length == 0 ? "The game shows no tabs for " + label + " now." : "The tabs of " + label + " are " + string.Join(", ", names) + ".";
            if (asked == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Give inspect, the tab to open. " + shown);
            }
            throw new CommandException(HttpStatus.NotFound, "The game shows no '" + asked + "' tab here now. " + shown);
        }

        private static CommandResult Report(InspectTabBase tab, string label, object selected, PlayerSelection before, ActionOrigin origin)
        {
            string name = InspectTabs.Label(tab) ?? InspectTabs.Name(tab);
            string subject = name + " tab of " + label;
            Thing thing = selected as Thing;
            Dictionary<string, object> data = Dto.Obj(Dto.Field("opened", name), Dto.Field("of", label), Dto.Field("betterTool", BetterTool(tab.GetType())));
            AgentLog.Done("Opened the " + subject, thing);
            FollowUps.Offer(data, OpenWindowService.Tool, subject, new InspectTabDialog(selected, before).Adapter(), thing, origin);
            return new CommandResult(true, data);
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
