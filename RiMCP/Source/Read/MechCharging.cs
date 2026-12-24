using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace RiMCP.Read
{
    // What the game checks before a mech may use one recharger that takes its kind.
    internal struct ChargerFacts
    {
        public bool FullOfWaste;
        public bool Powered;
        public bool Forbidden;
        public bool InArea;
        public bool Reachable;
        public bool InUse;
        public bool Reservable;
    }

    // What decides whether a mech goes to recharge at all, before any recharger is looked at.
    internal struct MechChargeFacts
    {
        public bool Charging;
        public bool Controlled;
        public bool Drafted;
        public string WorkMode;
        // Its energy, and the level below which its group sends it to recharge, as parts of full.
        public float Energy;
        public float ChargeBelow;
        // Whether that level is its group's own setting. Without one the game's level is a full charge.
        public bool HasRange;
    }

    internal sealed class ChargeProblem
    {
        public Pawn Pawn;
        public float Energy;
        public string Why;
        // Rechargers for its kind by what stops each one.
        public Dictionary<string, object> Chargers;

        public object ToDto()
        {
            return Dto.Obj(
                Dto.Field("why", Why),
                Dto.Field("needs", Why == MechCharging.NoCharger ? MechanitorUtility.RechargerForMech(Pawn.def)?.defName : null),
                Dto.Field("rechargers", Chargers));
        }
    }

    // Why a mech low on energy is not recharging. Why: docs/DESIGN.md#mech-recharging
    internal static class MechCharging
    {
        public const string NoCharger = "noRecharger";
        public const string Waiting = "waitingForRecharger";
        public const string Free = "rechargerFree";
        private const string AboveRange = "aboveGroupChargeRange";
        // RimMCP's mark for low energy, for a mech its group's settings would not send yet.
        public const float LowEnergy = 0.25f;
        // Below this the mech is close to shutting itself down where it stands.
        public const float NearShutdown = 0.15f;
        private const string InUse = "inUse";
        private const string Reserved = "reserved";
        private const int Percent = 100;

        private sealed class Rule<T>
        {
            public string Why;
            public Func<T, bool> Applies;
        }

        // In the order that a player would have to fix them; the first that applies is the reason.
        private static readonly Rule<ChargerFacts>[] ChargerRules =
        {
            new Rule<ChargerFacts> { Why = "fullOfWastepacks", Applies = charger => charger.FullOfWaste },
            new Rule<ChargerFacts> { Why = "noPower", Applies = charger => !charger.Powered },
            new Rule<ChargerFacts> { Why = "outsideAllowedArea", Applies = charger => !charger.InArea },
            new Rule<ChargerFacts> { Why = "forbidden", Applies = charger => charger.Forbidden },
            new Rule<ChargerFacts> { Why = "unreachable", Applies = charger => !charger.Reachable },
            new Rule<ChargerFacts> { Why = InUse, Applies = charger => charger.InUse },
            new Rule<ChargerFacts> { Why = Reserved, Applies = charger => !charger.Reservable }
        };

        private static readonly Rule<MechChargeFacts>[] MechRules =
        {
            new Rule<MechChargeFacts> { Why = "notControlled", Applies = mech => !mech.Controlled },
            new Rule<MechChargeFacts> { Why = "drafted", Applies = mech => mech.Drafted },
            new Rule<MechChargeFacts> { Why = "escortMode", Applies = mech => mech.WorkMode == "Escort" },
            new Rule<MechChargeFacts> { Why = "dormantMode", Applies = mech => mech.WorkMode == "SelfShutdown" },
            new Rule<MechChargeFacts> { Why = AboveRange, Applies = mech => mech.Energy >= mech.ChargeBelow }
        };

        // Chosen by the player, or settled by waiting: listed for the mech, but no danger to the colony.
        private static readonly HashSet<string> Expected = new HashSet<string> { "drafted", "dormantMode", AboveRange, Waiting, Free };

        public static bool IsDanger(string why)
        {
            return !Expected.Contains(why);
        }

        public static string ChargerBlock(ChargerFacts charger)
        {
            return ChargerRules.FirstOrDefault(rule => rule.Applies(charger))?.Why;
        }

        public static string MechBlock(MechChargeFacts mech)
        {
            return MechRules.FirstOrDefault(rule => rule.Applies(mech))?.Why;
        }

        // The mech's orders come first, but a mech above its group's range still needs a recharger that
        // works once it drops below, so a lasting fault there is named instead.
        public static string Reason(string mechBlock, string chargerBlock)
        {
            return mechBlock == null || (mechBlock == AboveRange && IsDanger(chargerBlock)) ? chargerBlock : mechBlock;
        }

        // Low, or below the range set for its group, and not on a recharger.
        public static bool NeedsCharge(MechChargeFacts mech)
        {
            return !mech.Charging && (mech.Energy < LowEnergy || (mech.HasRange && mech.Energy < mech.ChargeBelow));
        }

        // The mech's reason from what stops each recharger for its kind; null means that one is free.
        public static string FromChargers(ICollection<string> blocks)
        {
            if (blocks.Count == 0)
            {
                return NoCharger;
            }
            if (blocks.Contains(null))
            {
                return Free;
            }
            if (blocks.Any(block => block == InUse || block == Reserved))
            {
                return Waiting;
            }
            return blocks.GroupBy(block => block).OrderByDescending(same => same.Count()).First().Key;
        }

        // Null when the mech has enough energy, is recharging, or uses none.
        public static ChargeProblem Of(Pawn mech)
        {
            Need_MechEnergy energy = mech.needs?.energy;
            if (energy == null || !mech.Spawned)
            {
                return null;
            }
            MechChargeFacts facts = FactsOf(mech, energy);
            if (!NeedsCharge(facts))
            {
                return null;
            }
            List<string> blocks = ChargersFor(mech).Select(charger => ChargerBlock(FactsOf(charger, mech))).ToList();
            return new ChargeProblem
            {
                Pawn = mech,
                Energy = facts.Energy,
                Why = Reason(MechBlock(facts), FromChargers(blocks)),
                Chargers = blocks.Count == 0 ? null : blocks.GroupBy(block => block ?? "free").ToDictionary(same => same.Key, same => (object)same.Count())
            };
        }

        // A mech's energy in percent, or null when it uses none.
        public static int? EnergyPercent(Pawn mech)
        {
            Need_MechEnergy energy = mech.needs?.energy;
            return energy == null ? (int?)null : ToPercent(energy.CurLevelPercentage);
        }

        public static int ToPercent(float part)
        {
            return (int)Math.Round(part * Percent);
        }

        private static MechChargeFacts FactsOf(Pawn mech, Need_MechEnergy energy)
        {
            MechWorkModeDef mode = mech.GetMechWorkMode();
            return new MechChargeFacts
            {
                Charging = energy.currentCharger != null,
                Controlled = mech.IsColonyMechPlayerControlled,
                Drafted = mech.Drafted,
                WorkMode = mode?.defName,
                Energy = energy.CurLevelPercentage,
                ChargeBelow = JobGiver_GetEnergy.GetMinAutorechargeThreshold(mech) / energy.MaxLevel,
                HasRange = mode != null && !mode.ignoreGroupChargeLimits
            };
        }

        private static List<Building_MechCharger> ChargersFor(Pawn mech)
        {
            return mech.Map.listerBuildings.AllBuildingsColonistOfClass<Building_MechCharger>()
                .Where(charger => charger.IsCompatibleWithCharger(mech.kindDef))
                .ToList();
        }

        private static ChargerFacts FactsOf(Building_MechCharger charger, Pawn mech)
        {
            return new ChargerFacts
            {
                FullOfWaste = charger.IsFullOfWaste,
                Powered = charger.Power.PowerNet != null && charger.IsPowered,
                InArea = charger.Position.InAllowedArea(mech),
                Forbidden = charger.IsForbidden(mech),
                Reachable = mech.CanReach(charger, PathEndMode.InteractionCell, Danger.Some),
                InUse = charger.CurrentlyChargingMech != null && charger.CurrentlyChargingMech != mech,
                Reservable = mech.CanReserve(charger)
            };
        }
    }

    // Mechs that are low on energy and stay so until the player does something, and rechargers that
    // take no mech until they are emptied, whether or not one is low yet.
    internal sealed class MechChargeProbe : DangerProbe
    {
        public readonly List<ChargeProblem> Found = new List<ChargeProblem>();
        public readonly List<Thing> FullRechargers = new List<Thing>();

        public override void Read(Map map, IList<Pawn> core, FoodSummary food)
        {
            if (!ModsConfig.BiotechActive)
            {
                return;
            }
            Found.AddRange(map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer)
                .Where(pawn => pawn.IsColonyMech)
                .Select(MechCharging.Of)
                .Where(problem => problem != null && MechCharging.IsDanger(problem.Why)));
            FullRechargers.AddRange(map.listerBuildings.AllBuildingsColonistOfClass<Building_MechCharger>().Where(charger => charger.IsFullOfWaste));
        }

        public override void AddRows(List<Dictionary<string, object>> rows)
        {
            AddMechRow(rows);
            AddFullRow(rows);
        }

        private void AddFullRow(List<Dictionary<string, object>> rows)
        {
            if (FullRechargers.Count == 0)
            {
                return;
            }
            rows.Add(DangerSnapshot.Row("mechs", "rechargersFull", DangerLevel.Minor,
                "Mech rechargers are full of toxic wastepacks and take no mech until the packs are hauled out.",
                FullRechargers.Count, "list_mech_groups", FullRechargers.Take(MaxExamples).Select(charger => Dto.Obj(
                    Dto.Field("id", ReadUtil.ThingId(charger)),
                    Dto.Field("def", charger.def.defName),
                    Dto.Field("position", ReadUtil.Cell(charger.Position))))));
        }

        private void AddMechRow(List<Dictionary<string, object>> rows)
        {
            if (Found.Count == 0)
            {
                return;
            }
            List<ChargeProblem> lowestFirst = Found.OrderBy(problem => problem.Energy).ToList();
            DangerLevel level = lowestFirst[0].Energy < MechCharging.NearShutdown ? DangerLevel.Major : DangerLevel.Minor;
            rows.Add(DangerSnapshot.Row("mechs", "mechsNotCharging", level,
                "Mechs low on energy are not recharging and will shut down: why says what stops each one.",
                Found.Count, "list_mech_groups", lowestFirst.Take(MaxExamples).Select(Example)));
        }

        private static object Example(ChargeProblem problem)
        {
            return DangerSnapshot.PawnExample(problem.Pawn,
                Dto.Field("energyPercent", MechCharging.ToPercent(problem.Energy)),
                Dto.Field("why", problem.Why),
                Dto.Field("rechargers", problem.Chargers));
        }
    }
}
