using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RiMCP.Read;
using RiMCP.Util;
using RimWorld;
using Verse;

namespace RiMCP.Command
{
    // Loading transport pods or a shuttle through the game's own loading window, opened and closed
    // within one call so nobody sees it. Why: docs/DESIGN.md#transport-pods-and-shuttles
    internal sealed class LaunchLoading
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly Type Window = typeof(Dialog_LoadTransporters);
        private static readonly FieldInfo Transferables = Window.GetField("transferables", Private);
        private static readonly MethodInfo CountsChanged = Window.GetMethod("CountToTransferChanged", Private);
        private static readonly MethodInfo NeedsConfirmation = Window.GetMethod("ErrorsRequireConfirmation", Private);
        private static readonly MethodInfo CheckForErrors = Window.GetMethod("CheckForErrors", Private);
        private static readonly MethodInfo TryAccept = Window.GetMethod("TryAccept", Private);
        private static readonly PropertyInfo MassUsage = Window.GetProperty("MassUsage", Private);
        private static readonly PropertyInfo MassCapacity = Window.GetProperty("MassCapacity", Private);
        private const string AlreadyLoading = "It is already loading or loaded, and a new load would put out whatever it does not name. Launch it, or use commit_launch with action cancel to unload it and start over.";
        private static readonly object[] Hooks = { Transferables, CountsChanged, NeedsConfirmation, CheckForErrors, TryAccept, MassUsage, MassCapacity };

        private readonly Dialog_LoadTransporters dialog;

        private LaunchLoading(Dialog_LoadTransporters dialog)
        {
            this.dialog = dialog;
        }

        public List<TransferableOneWay> Groups
        {
            get { return (List<TransferableOneWay>)Transferables.GetValue(dialog); }
        }

        private List<Pawn> Pawns
        {
            get { return TransferableUtility.GetPawnsFromTransferables(Groups); }
        }

        public static T With<T>(List<CompTransporter> pods, Func<LaunchLoading, T> use)
        {
            if (Hooks.Any(hook => hook == null))
            {
                throw new CommandException(HttpStatus.Conflict, "Loading pods is unavailable on this game build.");
            }
            if (Find.WindowStack.WindowOfType<Dialog_LoadTransporters>() != null)
            {
                throw new CommandException(HttpStatus.Conflict, "The player has the loading window open.");
            }
            Command_LoadToTransporter command = LoadCommand(pods);
            string message;
            if (!Targets.Captured(() => Opened(command) != null, out message))
            {
                throw new CommandException(HttpStatus.Conflict, message ?? "The game did not open loading for these pods.");
            }
            Dialog_LoadTransporters dialog = Find.WindowStack.WindowOfType<Dialog_LoadTransporters>();
            try
            {
                return use(new LaunchLoading(dialog));
            }
            finally
            {
                Find.WindowStack.TryRemove(dialog, false);
            }
        }

        private static Dialog_LoadTransporters Opened(Command_LoadToTransporter command)
        {
            command.ProcessInput(null);
            return Find.WindowStack.WindowOfType<Dialog_LoadTransporters>();
        }

        // The game's load button for a pod, or null when it offers none.
        public static Command_LoadToTransporter ButtonOf(CompTransporter pod)
        {
            return pod.CompGetGizmosExtra().OfType<Command_LoadToTransporter>().FirstOrDefault();
        }

        // Why no load can be ordered for a pod now, or null.
        public static string Refusal(CompTransporter pod)
        {
            return LoadRefusal(pod.LoadingInProgressOrReadyToLaunch, ButtonRefusal(pod));
        }

        // The game keeps its load button on a loading pod. Why: docs/DESIGN.md#transport-pods-and-shuttles
        internal static string LoadRefusal(bool loading, string button)
        {
            return loading ? AlreadyLoading : button;
        }

        public static void RequireLoadable(List<CompTransporter> pods)
        {
            RequireNone(pods, Refusal);
        }

        private static string ButtonRefusal(CompTransporter pod)
        {
            Command_LoadToTransporter button = ButtonOf(pod);
            if (button == null)
            {
                return "The game does not offer to load it now.";
            }
            return button.Disabled ? GameText.Clean(button.disabledReason) : null;
        }

        private static void RequireNone(List<CompTransporter> pods, Func<CompTransporter, string> refusalOf)
        {
            foreach (CompTransporter pod in pods)
            {
                string refusal = refusalOf(pod);
                if (refusal != null)
                {
                    throw new CommandException(HttpStatus.Conflict, GameText.Clean(pod.parent.LabelCap) + ": " + refusal);
                }
            }
        }

        // The buttons of the pods together, as if they were all selected when one was pressed.
        private static Command_LoadToTransporter LoadCommand(List<CompTransporter> pods)
        {
            RequireNone(pods, ButtonRefusal);
            if (pods.Count > 1 && (!pods[0].Groupable || pods.Any(pod => pod.parent.def != pods[0].parent.def)))
            {
                throw new CommandException(HttpStatus.Conflict, "Only pods of one kind can be loaded together, and a shuttle goes alone.");
            }
            Command_LoadToTransporter command = ButtonOf(pods[0]);
            foreach (CompTransporter pod in pods.Skip(1))
            {
                command.InheritInteractionsFrom(ButtonOf(pod));
            }
            return command;
        }

        // Makes the load exactly this: whatever is not named stays behind.
        public void Select(string[] pawnIds, LaunchSupply[] supplies)
        {
            List<TransferableOneWay> groups = Groups;
            Dictionary<TransferableOneWay, int> wanted = Wanted(groups, group => group.things.Select(ReadUtil.ThingId), group => group.AnyThing is Pawn, pawnIds, supplies);
            foreach (TransferableOneWay group in groups)
            {
                int count;
                wanted.TryGetValue(group, out count);
                if (!group.CanAdjustTo(count).Accepted)
                {
                    throw new CommandException(HttpStatus.Conflict, group.Label + ": " + count + " is more than the " + group.GetMaximumToTransfer() + " the game offers to load.");
                }
                group.AdjustTo(count);
            }
            CountsChanged.Invoke(dialog, null);
        }

        // How many of each group the ids ask for. Animals that are alike share a group, so ids add up.
        internal static Dictionary<T, int> Wanted<T>(IEnumerable<T> groups, Func<T, IEnumerable<string>> ids, Func<T, bool> isPawn, string[] pawnIds, LaunchSupply[] supplies)
        {
            var owner = new Dictionary<string, T>(StringComparer.Ordinal);
            foreach (T group in groups)
            {
                foreach (string id in ids(group))
                {
                    owner[id] = group;
                }
            }
            var wanted = new Dictionary<T, int>();
            foreach (LaunchSupply line in pawnIds.Select(id => new LaunchSupply { Id = id, Count = 1, Pawn = true }).Concat(supplies))
            {
                T group;
                if (!owner.TryGetValue(line.Id, out group) || isPawn(group) != line.Pawn)
                {
                    throw new CommandException(HttpStatus.Conflict, (line.Pawn ? "Pawn " : "Supply ") + line.Id + " is not among what can be loaded. Read preview_launch with view " + (line.Pawn ? "pawns." : "supplies."));
                }
                int sofar;
                wanted.TryGetValue(group, out sofar);
                wanted[group] = sofar + line.Count.Value;
            }
            return wanted;
        }

        public Dictionary<string, object> Describe()
        {
            List<Pawn> pawns = Pawns;
            string message;
            bool accepted = Targets.Captured(() => (bool)CheckForErrors.Invoke(dialog, new object[] { pawns }), out message);
            bool immobile = (bool)NeedsConfirmation.Invoke(dialog, new object[] { pawns });
            return Dto.Obj(
                Dto.Field("accepted", accepted),
                Dto.Field("blockedBy", accepted ? null : message ?? "The game refuses this load."),
                Dto.Field("massUsed", MassUsage.GetValue(dialog)),
                Dto.Field("massCapacity", MassCapacity.GetValue(dialog)),
                Dto.Field("pawnIds", pawns.Select(ReadUtil.ThingId).ToArray()),
                Dto.Field("supplies", Groups.Where(group => !(group.AnyThing is Pawn) && group.CountToTransfer > 0).Select(Row).ToArray()),
                Dto.Field("warning", immobile ? GameText.Clean("TransportersCaravanWillBeImmobile".Translate().Resolve()) : null));
        }

        public static Dictionary<string, object> Row(TransferableOneWay group)
        {
            return Dto.Obj(
                Dto.Field("id", ReadUtil.ThingId(group.AnyThing)),
                Dto.Field("def", group.ThingDef.defName),
                Dto.Field("label", GameText.Clean(group.AnyThing.LabelCapNoCount)),
                Dto.Field("available", group.GetMaximumToTransfer()),
                Dto.Field("count", group.CountToTransfer));
        }

        public void Accept()
        {
            string message;
            if (!Targets.Captured(() => (bool)TryAccept.Invoke(dialog, null), out message))
            {
                throw new CommandException(HttpStatus.Conflict, message ?? "The game refused this load.");
            }
        }
    }
}
