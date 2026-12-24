using RimWorld;
using Verse;

namespace RiMCP.Command
{
    // The window behind the rename button in the corner of the inspect pane, by the conditions of
    // MainTabWindow_Inspect.DoInspectPaneButtons. An animal's is on its Training tab.
    internal static class RenameButton
    {
        // Null where the game has no such button for this thing.
        public static Window For(Thing thing)
        {
            Pawn pawn = thing as Pawn;
            if (pawn != null)
            {
                return pawn.Faction == Faction.OfPlayer && (pawn.RaceProps.Animal || pawn.IsColonyMech) ? pawn.NamePawnDialog() : null;
            }
            IStorageGroupMember storage = thing as IStorageGroupMember;
            if (storage != null && storage.ShowRenameButton)
            {
                return OfStorage(thing, storage);
            }
            return thing.Spawned && thing.Faction == Faction.OfPlayer ? OfBuilding(thing) : null;
        }

        private static Window OfStorage(Thing thing, IStorageGroupMember storage)
        {
            if (storage.Group != null)
            {
                return new Dialog_RenameBuildingStorage(storage.Group);
            }
            return thing.Spawned ? new Dialog_RenameBuildingStorage_CreateNew(storage) : null;
        }

        private static Window OfBuilding(Thing thing)
        {
            CompAnimalPenMarker pen = thing.TryGetComp<CompAnimalPenMarker>();
            if (pen != null)
            {
                return new Dialog_RenameAnimalPen(thing.Map, pen);
            }
            CompPilotConsole console = thing.TryGetComp<CompPilotConsole>();
            if (console != null && console.engine != null)
            {
                return new Dialog_RenameGravship(console.engine);
            }
            IRenameable named = thing as IRenameable;
            return named == null ? null : new Dialog_RenameBuildingStorage(named);
        }
    }
}
