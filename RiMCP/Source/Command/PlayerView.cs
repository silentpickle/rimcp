using System;
using System.Linq;
using System.Reflection;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace RiMCP.Command
{
    // What the player was looking at and holding, put back after targeting that a press started: the
    // game shows the world map or another map to pick a place on it.
    internal sealed class PlayerView
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        // Where the map's camera is, and the pan it may be on.
        private static readonly FieldInfo[] CameraFields = { typeof(CameraDriver).GetField("rootPos", Private), typeof(CameraDriver).GetField("panner", Private) };

        private Map map;
        private object[] camera;
        private WorldRenderMode mode;
        private Quaternion rotation;
        private float altitude;
        private PlanetLayer layer;
        private MainButtonDef tab;
        private Designator designator;

        // Null when no game is showing.
        public static PlayerView Now()
        {
            if (Current.Game == null || Find.World == null || !(Find.UIRoot is UIRoot_Play))
            {
                return null;
            }
            return new PlayerView
            {
                map = Find.CurrentMap,
                camera = CameraKept ? CameraFields.Select(kept => kept.GetValue(Find.CameraDriver)).ToArray() : Array.Empty<object>(),
                mode = Find.World.renderer.wantedMode,
                rotation = Find.WorldCameraDriver.sphereRotation,
                altitude = Find.WorldCameraDriver.altitude,
                layer = PlanetLayer.Selected,
                tab = Find.MainTabsRoot.OpenTab,
                designator = Find.DesignatorManager.SelectedDesignator
            };
        }

        // Whether the game still keeps its camera where this looks for it.
        internal static bool CameraKept
        {
            get { return CameraFields.All(kept => kept != null); }
        }

        public void Restore()
        {
            RestoreCamera();
            if (Find.MainTabsRoot.OpenTab != tab)
            {
                Find.MainTabsRoot.SetCurrentTab(tab, false);
            }
            GiveBackTool();
        }

        // After a press that may have gone to look at something else, which closes the main tab too.
        public void RestoreLook()
        {
            RestoreCamera();
            if (Find.MainTabsRoot.OpenTab == null && tab != null)
            {
                Find.MainTabsRoot.SetCurrentTab(tab, false);
            }
        }

        private void RestoreCamera()
        {
            if (map != null && Find.Maps.Contains(map) && Find.CurrentMap != map)
            {
                Current.Game.CurrentMap = map;
            }
            Find.World.renderer.wantedMode = mode;
            Find.WorldCameraDriver.sphereRotation = rotation;
            Find.WorldCameraDriver.altitude = altitude;
            if (PlanetLayer.Selected != layer)
            {
                PlanetLayer.Selected = layer;
            }
            for (int i = 0; i < camera.Length; i++)
            {
                CameraFields[i].SetValue(Find.CameraDriver, camera[i]);
            }
        }

        // Pressing a button puts down the tool the player was placing or marking with.
        public void GiveBackTool()
        {
            if (designator != null && Find.DesignatorManager.SelectedDesignator == null)
            {
                Find.DesignatorManager.Select(designator);
            }
        }
    }
}
