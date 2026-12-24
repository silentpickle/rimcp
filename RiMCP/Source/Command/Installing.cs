using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RiMCP.Read;
using RiMCP.Util;
using UnityEngine;
using Verse;

namespace RiMCP.Command
{
    // The Install and Reinstall buttons. The game gives the player the building to put down with the
    // mouse; a call gives the cell instead. Why: docs/DESIGN.md#options-that-ask-for-a-target
    internal static class Installing
    {
        private static readonly FieldInfo Facing = typeof(Designator_Place).GetField("placingRot", BindingFlags.Instance | BindingFlags.NonPublic);
        private const string AsksWhere = "It asks where to put it.";
        private const string Refused = "The game does not allow it there.";

        // Runs with the building or its packed item selected, which is what the button moves.
        public static void Place(Designator_Install button, Thing thing, AimList aims, string rotation, Dictionary<string, object> data)
        {
            if (Facing == null)
            {
                throw new CommandException(HttpStatus.Conflict, "Choosing which way it faces is unavailable on this game build.");
            }
            LocalTargetInfo aim = aims.Next(Find.CurrentMap);
            if (!aim.IsValid)
            {
                throw new CommandException(HttpStatus.Conflict, AsksWhere + aims.HowTo());
            }
            Rot4 facing = FacingOf((ThingDef)button.PlacingDef, thing, rotation);
            object before = Facing.GetValue(button);
            Facing.SetValue(button, facing);
            try
            {
                AcceptanceReport allowed = button.CanDesignateCell(aim.Cell);
                if (!allowed.Accepted)
                {
                    throw new CommandException(HttpStatus.Conflict, string.IsNullOrEmpty(allowed.Reason) ? Refused : GameText.Clean(allowed.Reason));
                }
                List<AimedOptions.Said> said = AimedOptions.Hear(() => PutDown(button, aim.Cell, facing));
                Blueprint_Install placed = InstallBlueprintUtility.ExistingBlueprintFor(thing);
                data["target"] = Targets.Describe(aim.Cell);
                data["rotation"] = placed == null ? null : BuildPlacement.RotationName(placed.Rotation);
                data["gameSays"] = said.Count == 0 ? null : string.Join(" ", said.Select(each => each.Text).ToArray());
            }
            finally
            {
                Facing.SetValue(button, before);
            }
        }

        // Taking the tool up turns it to the usual facing, so the one that was checked is set again.
        internal static void PutDown(Designator_Install button, IntVec3 cell, Rot4 facing)
        {
            button.ProcessInput(new Event());
            Facing.SetValue(button, facing);
            button.DesignateSingleCell(cell);
        }

        // As asked, or as it stands now; one that can't be turned faces north, as the game puts it.
        internal static Rot4 FacingOf(ThingDef def, Thing thing, string rotation)
        {
            if (!def.rotatable)
            {
                return Rot4.North;
            }
            if (string.IsNullOrWhiteSpace(rotation))
            {
                return thing is Building ? thing.Rotation : def.defaultPlacingRot;
            }
            return BuildPlacement.ParseRotation(rotation) ?? throw new CommandException(HttpStatus.BadRequest, "Field 'rotation' must be north, east, south, or west.");
        }
    }
}
