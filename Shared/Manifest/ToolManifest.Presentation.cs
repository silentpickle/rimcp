#nullable disable
using System.Collections.Generic;

namespace RiMCP.Shared
{
    internal static partial class ToolManifest
    {
        private static Dictionary<string, object> FocusCameraInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["mapId"] = Str("Map to show. With targetId, where to look for it; without, the map shown in game. Defaults to the map shown, then other maps for targetId.");
            props["targetId"] = Str("A pawn's, building's or item's ThingID or load id, or a zone's id from list_zones, to centre on.");
            props["x"] = Int("Cell x to centre on, with z.", 0, 1000);
            props["z"] = Int("Cell z to centre on, with x.", 0, 1000);
            props["zoom"] = EnumString("The game's zoom level; omit to keep the current zoom.", "closest", "close", "middle", "far", "furthest");
            props["motion"] = EnumString("pan (default) moves smoothly; cut jumps at once.", "pan", "cut");
            props["seconds"] = J(F("type", "number"), F("minimum", 0), F("maximum", 5), F("description", "Pan duration in seconds for a move of 70 cells or more; shorter moves are quicker, as in game. Default 1."));
            props["inspect"] = Str("With targetId or worldObjectId: select it and open this inspect tab for viewers, such as health, log, bills or storage. none clears the selection and closes the pane; with nothing to look at it leaves the camera where it is.");
            props["worldObjectId"] = Int("A caravan's or world object's id from list_caravans or list_world, to show in the world view.", 0, int.MaxValue);
            return ObjectSchema(props);
        }

        private static Dictionary<string, object> PlayTourInput()
        {
            Dictionary<string, object> shot = (Dictionary<string, object>)FocusCameraInput()["properties"];
            shot["hold"] = J(F("type", "number"), F("minimum", TourShape.MinHold), F("maximum", TourShape.MaxHold), F("description", "Seconds to stay once the camera is there. Defaults to " + TourShape.DefaultHold + "."));
            shot["inspect"] = Str("With targetId or worldObjectId: select it and open this inspect tab for viewers, such as health, log, bills or storage. The tour closes it again before the next shot and at its end.");
            shot["caption"] = J(F("type", "string"), F("maxLength", CaptionShape.MaxLength), F("description", "A line to show under your name while it is held, as set_caption does."));
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["shots"] = J(F("type", "array"), F("minItems", 1), F("maxItems", TourShape.MaxShots), F("description", "The places to show, in order."), F("items", ObjectSchema(shot)));
            props["stop"] = Bool("true ends the tour and leaves the camera where it is.");
            return ObjectSchema(props);
        }

        private static Dictionary<string, object> SetCaptionInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["text"] = J(F("type", "string"), F("maxLength", CaptionShape.MaxLength), F("description", "The line to show."));
            props["seconds"] = Int("How long to show it, in real seconds. Defaults to " + CaptionShape.DefaultSeconds + ".", 1, CaptionShape.MaxSeconds);
            props["clear"] = Bool("true takes your caption away.");
            return ObjectSchema(props);
        }

        private static Dictionary<string, object> HideInterfaceInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["seconds"] = Int("How long to hide it, in real seconds. Defaults to " + CleanShotShape.DefaultSeconds + ".", 1, CleanShotShape.MaxSeconds);
            props["show"] = Bool("true brings the interface back now.");
            return ObjectSchema(props);
        }

        private static Dictionary<string, object> PawnCardInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["pawnId"] = Str("The person's ThingID or load id.");
            props["seconds"] = Int("How long to show it, in real seconds. Defaults to " + PawnCardShape.DefaultSeconds + ".", 1, PawnCardShape.MaxSeconds);
            props["hide"] = Bool("true closes the card now.");
            return ObjectSchema(props);
        }

        private static Dictionary<string, object> FollowCameraInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["targetIds"] = StringItems("A pawn's ThingID or load id.", FollowShape.MaxTargets);
            props["worldObjectId"] = Int("A caravan's id from list_caravans.", 0, int.MaxValue);
            props["zoom"] = EnumString("The game's zoom level on the map; omit to keep the current zoom, or to fit a group.", "closest", "close", "middle", "far", "furthest");
            props["stop"] = Bool("true stops following and leaves the camera where it is.");
            return ObjectSchema(props);
        }
    }
}
