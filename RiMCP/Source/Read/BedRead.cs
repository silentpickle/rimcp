using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RiMCP.Shared;
using Verse;
using Verse.AI;

namespace RiMCP.Read
{
    // What decides who lies down in a bed without an order.
    internal struct BedFacts
    {
        // One of the kinds in BedRead: colonist, slave, prisoner or animal.
        public string For;
        public bool Medical;
        // A crib, which is too small for a child.
        public bool Babies;
        public bool Deathrest;
        // On fire, in vacuum, or a prisoner bed outside a closed cell.
        public bool Unusable;
        public int Slots;
        public int OwnerSlots;
        public int Owners;
        public int Occupants;
    }

    // Who a bed is for, and how many more of them would take it by themselves. Why: docs/DESIGN.md#owners-and-beds
    internal static class BedRead
    {
        private const string Colonist = "colonist";
        private const string Slave = "slave";
        private const string Prisoner = "prisoner";
        private const string Animal = "animal";
        // The game's own mark for a bed without a size limit, and the vacuum it lets nobody sleep in.
        private const float NoSizeLimit = 9999f;
        private const float HarmfulVacuum = 0.5f;

        // The beds each kind of sleeper takes. ReadShape.SleeperKinds offers the names.
        private static readonly Dictionary<string, Func<BedFacts, bool>> Kinds = new Dictionary<string, Func<BedFacts, bool>>(StringComparer.OrdinalIgnoreCase)
        {
            { Colonist, bed => bed.For == Colonist && !bed.Medical && !bed.Babies },
            { Slave, bed => bed.For == Slave && !bed.Medical },
            { Prisoner, bed => bed.For == Prisoner && !bed.Medical },
            { "baby", bed => bed.For == Colonist && !bed.Medical },
            { Animal, bed => bed.For == Animal && !bed.Medical },
            { "patient", bed => bed.For == Colonist && bed.Medical && !bed.Babies }
        };

        public static bool IsKind(string name)
        {
            return Kinds.ContainsKey(name);
        }

        public static bool HasRoomFor(string kind, Building_Bed bed, CompAssignableToPawn owners)
        {
            return Welcomes(kind, FactsOf(bed, owners));
        }

        internal static bool Welcomes(string kind, BedFacts bed)
        {
            return Kinds[kind](bed) && Free(bed) > 0;
        }

        // How many more of the kind it is for would lie down in it by themselves. None is given for a deathrest casket,
        // which is no bed for a night.
        internal static int? Free(BedFacts bed)
        {
            if (bed.Deathrest)
            {
                return null;
            }
            int empty = bed.Unusable ? 0 : Math.Max(0, bed.Slots - bed.Occupants);
            if (bed.Medical)
            {
                return empty;
            }
            if (bed.For == Slave || bed.For == Prisoner)
            {
                return Math.Min(empty, Math.Max(0, bed.OwnerSlots - bed.Owners));
            }
            // Lying down makes the bed theirs, and nobody joins an owner who isn't their partner.
            return bed.Owners == 0 ? Math.Min(empty, 1) : 0;
        }

        public static object Describe(Building_Bed bed, CompAssignableToPawn owners)
        {
            BedFacts facts = FactsOf(bed, owners);
            float limit = bed.def.building.bed_maxBodySize;
            return Dto.Obj(
                Dto.Field("for", facts.For),
                Dto.Field("medical", OnlyIf(facts.Medical)),
                Dto.Field("babies", OnlyIf(facts.Babies)),
                Dto.Field("deathrest", OnlyIf(facts.Deathrest)),
                Dto.Field("maxBodySize", limit < NoSizeLimit ? limit : (float?)null),
                Dto.Field("inPrisonCell", OutsideCell(bed) ? false : (bool?)null),
                Dto.Field("boundTo", BoundTo(bed)),
                Dto.Field("occupants", OwnerRead.People(bed.CurOccupants)),
                Dto.Field("free", bed.Faction == Faction.OfPlayer ? Free(facts) : null));
        }

        // Whether the bed is of the pawn's own type: made for its kind and size of body, and set for colonists, slaves or
        // prisoners as the pawn is one. Owners, medical use, the allowed area and the way there are for the caller to ask.
        public static bool IsTypeFor(Building_Bed bed, Pawn pawn)
        {
            GuestStatus? status = StatusInBed(pawn);
            return RestUtility.CanUseBedEver(pawn, bed.def)
                && bed.ForPrisoners == (status == GuestStatus.Prisoner)
                && bed.ForSlaves == (status == GuestStatus.Slave);
        }

        // Whether someone lying downed can be brought in only as a prisoner: Rescue is not offered for an enemy.
        public static bool OnlyByCapture(Pawn pawn)
        {
            return pawn.Downed && pawn.HostFaction != Faction.OfPlayer && pawn.Faction.HostileTo(Faction.OfPlayer);
        }

        private static GuestStatus? StatusInBed(Pawn pawn)
        {
            return OnlyByCapture(pawn) ? GuestStatus.Prisoner : pawn.GuestStatus;
        }

        // Whether the pawn would lie in the bed as things stand, by the game's own search for one (RestUtility.FindBedFor)
        // without its route there. A downed stranger counts, because someone brings them.
        public static bool WouldUse(Building_Bed bed, Pawn pawn)
        {
            bool cared = pawn.Faction == Faction.OfPlayer || pawn.HostFaction == Faction.OfPlayer
                || (pawn.Downed && (!OnlyByCapture(pawn) || pawn.CanBeCaptured()));
            return cared && !pawn.Dead && (bed.Medical || Sleeps(pawn))
                && RestUtility.CanUseBedNow(bed, pawn, checkSocialProperness: false, allowMedBedEvenIfSetToNoCare: false, guestStatusOverride: StatusInBed(pawn));
        }

        public static bool Airless(Building_Bed bed)
        {
            return bed.Position.GetVacuum(bed.Map) >= HarmfulVacuum;
        }

        // Dryads rest by their tree, and some people and creatures have no need for rest.
        private static bool Sleeps(Pawn pawn)
        {
            return pawn.needs?.rest != null && !pawn.RaceProps.Dryad;
        }

        private static BedFacts FactsOf(Building_Bed bed, CompAssignableToPawn owners)
        {
            return new BedFacts
            {
                For = OwnerType(bed),
                Medical = bed.Medical,
                Babies = bed.ForHumanBabies,
                Deathrest = owners is CompAssignableToPawn_DeathrestCasket,
                Unusable = OutsideCell(bed) || bed.IsBurning() || Airless(bed),
                Slots = bed.SleepingSlotsCount,
                OwnerSlots = owners.MaxAssignedPawnsCount,
                Owners = owners.AssignedPawnsForReading.Count,
                Occupants = bed.CurOccupants.Count()
            };
        }

        // An animal's bed always reads as a colonist's in the game.
        private static string OwnerType(Building_Bed bed)
        {
            if (!bed.def.building.bed_humanlike)
            {
                return Animal;
            }
            return bed.ForPrisoners ? Prisoner : bed.ForSlaves ? Slave : Colonist;
        }

        // A prisoner bed whose cell is open keeps its setting, and nobody can use it.
        public static bool OutsideCell(Building_Bed bed)
        {
            return bed.ForPrisoners && !bed.Position.IsInPrisonCell(bed.Map);
        }

        private static object BoundTo(Building_Bed bed)
        {
            Pawn bound = bed.TryGetComp<CompDeathrestBindable>()?.BoundPawn;
            return bound == null ? null : DangerSnapshot.PawnExample(bound);
        }

        private static bool? OnlyIf(bool value)
        {
            return value ? true : (bool?)null;
        }
    }
}
