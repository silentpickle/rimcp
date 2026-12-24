using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RiMCP.Read;
using RiMCP.Util;
using Verse;
using static RiMCP.Util.GameText;

namespace RiMCP.Command
{
    // Who takes part in an open ritual window, whatever kind of role the ritual uses.
    internal interface IRitualCast
    {
        bool TakesSpectators { get; }
        List<Pawn> Spectators { get; }
        List<Pawn> NotTakingPart { get; }
        List<RitualSlot> Slots();
        List<Pawn> In(string slotId);
        List<Pawn> CanFill(string slotId);
        string Refusal(DialogInput input);
        void Apply(DialogInput input);
    }

    // The window's own pawn list, asked and changed as dragging a portrait does. RoleType is a ritual's
    // role or a psychic ritual's; the game's list is generic over both.
    internal sealed class RitualCast<TRole> : IRitualCast where TRole : class, ILordJobRole
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Type Widget = typeof(PawnRoleSelectionWidgetBase<TRole>);
        private static readonly FieldInfo AssignmentsField = Widget.GetField("assignments", Instance);
        private static readonly FieldInfo PoolField = Widget.GetField("candidatePool", Instance);
        private static readonly MethodInfo CannotAssign = Widget.GetMethod("CannotAssignReason", Instance);

        private readonly PawnRoleSelectionWidgetBase<TRole> widget;
        private readonly ILordJobAssignmentsManager<TRole> assignments;
        private readonly ILordJobCandidatePool pool;

        public RitualCast(PawnRoleSelectionWidgetBase<TRole> widget)
        {
            this.widget = widget;
            assignments = (ILordJobAssignmentsManager<TRole>)AssignmentsField.GetValue(widget);
            pool = (ILordJobCandidatePool)PoolField.GetValue(widget);
        }

        public bool TakesSpectators
        {
            get { return assignments.SpectatorsAllowed; }
        }

        public List<Pawn> Spectators
        {
            get { return assignments.SpectatorsForReading.ToList(); }
        }

        public List<Pawn> NotTakingPart
        {
            get { return Everyone().Where(pawn => !assignments.PawnParticipating(pawn)).ToList(); }
        }

        public List<RitualSlot> Slots()
        {
            return assignments.RoleGroups().Select(Slot).ToList();
        }

        public List<Pawn> In(string slotId)
        {
            return Group(slotId).SelectMany(assignments.AssignedPawns).ToList();
        }

        public List<Pawn> CanFill(string slotId)
        {
            List<TRole> group = Group(slotId);
            return Everyone().Where(pawn => !group.Contains(assignments.RoleForPawn(pawn)) && Reason(pawn, group) == null).ToList();
        }

        // Why the window would not take this cast, or null. Asked before anything changes.
        public string Refusal(DialogInput input)
        {
            List<KeyValuePair<string, string>> pairs = RitualCastRules.Pairs(input.RolePawns);
            return RitualCastRules.Refusal(Slots(), pairs, input.SpectatorIds, TakesSpectators) ??
                UnknownPawn(pairs.Select(pair => pair.Value).Concat(input.SpectatorIds ?? Array.Empty<string>())) ??
                pairs.Select(pair => Reason(Find(pair.Value), Group(pair.Key))).FirstOrDefault(reason => reason != null) ??
                (input.SpectatorIds ?? Array.Empty<string>()).Select(id => WatchReason(Find(id))).FirstOrDefault(reason => reason != null);
        }

        // The roles named are emptied first, so two pawns can change places.
        public void Apply(DialogInput input)
        {
            List<KeyValuePair<string, string>> pairs = RitualCastRules.Pairs(input.RolePawns);
            foreach (Pawn pawn in pairs.Select(pair => pair.Key).Distinct().SelectMany(In).Where(pawn => !assignments.Required(pawn)).ToList())
            {
                assignments.TryUnassignAnyRole(pawn);
            }
            foreach (KeyValuePair<string, string> pair in pairs)
            {
                Assign(Find(pair.Value), Group(pair.Key));
            }
            if (input.SpectatorIds != null)
            {
                SetSpectators(input.SpectatorIds.Select(Find).ToList());
            }
            widget.Notify_AssignmentsChanged();
            RequireTaken(pairs);
        }

        private static RitualSlot Slot(IGrouping<string, TRole> group)
        {
            return new RitualSlot
            {
                Id = group.Key,
                Label = Clean(group.First().LabelCap.Resolve()),
                Required = group.Sum(role => role.MinCount),
                // The game reads 0 as no limit.
                Max = group.Any(role => role.MaxCount <= 0) ? (int?)null : group.Sum(role => role.MaxCount)
            };
        }

        private List<TRole> Group(string slotId)
        {
            IGrouping<string, TRole> found = assignments.RoleGroups().FirstOrDefault(group => string.Equals(group.Key, slotId, StringComparison.OrdinalIgnoreCase));
            return found == null ? new List<TRole>() : found.ToList();
        }

        private List<Pawn> Everyone()
        {
            return pool.AllCandidatePawns.Concat(pool.NonAssignablePawns).Distinct().ToList();
        }

        private Pawn Find(string id)
        {
            return Everyone().FirstOrDefault(pawn => pawn.HasId(id));
        }

        private string UnknownPawn(IEnumerable<string> ids)
        {
            string unknown = ids.FirstOrDefault(id => Find(id) == null);
            return unknown == null ? null : "No pawn '" + unknown + "' in this ritual window; roles and notTakingPart list who can be chosen.";
        }

        // The window's own words for refusing a drop, which a full role is not: the drop replaces someone.
        private string Reason(Pawn pawn, List<TRole> group)
        {
            string reason = (string)Reflect.Call(CannotAssign, widget, pawn, group, null, null, true);
            return string.IsNullOrEmpty(reason) ? null : ReadUtil.PawnName(pawn) + ": " + Clean(reason);
        }

        private string WatchReason(Pawn pawn)
        {
            return assignments.PawnSpectating(pawn) ? null : Reason(pawn, null);
        }

        private void Assign(Pawn pawn, List<TRole> group)
        {
            PsychicRitualRoleDef.Reason reason;
            foreach (TRole role in group)
            {
                if (assignments.TryAssign(pawn, role, out reason))
                {
                    return;
                }
            }
        }

        private void SetSpectators(List<Pawn> wanted)
        {
            foreach (Pawn pawn in Spectators.Where(each => !wanted.Contains(each) && !assignments.Required(each)))
            {
                assignments.RemoveParticipant(pawn);
            }
            foreach (Pawn pawn in wanted.Where(each => !assignments.PawnSpectating(each)))
            {
                assignments.TryAssignSpectate(pawn);
            }
        }

        private void RequireTaken(List<KeyValuePair<string, string>> pairs)
        {
            foreach (KeyValuePair<string, string> pair in pairs)
            {
                Pawn pawn = Find(pair.Value);
                if (!In(pair.Key).Contains(pawn))
                {
                    throw new CommandException(HttpStatus.Conflict, "The game did not take " + ReadUtil.PawnName(pawn) + " as " + pair.Key + "; read the dialog's new page for the cast now.");
                }
            }
        }
    }
}
