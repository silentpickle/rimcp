using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Shared;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    internal sealed class CommandContext
    {
        public readonly Map Map;
        public readonly int Tick;

        public CommandContext(string mapId)
        {
            Map = GameContext.ResolveMap(mapId);
            Tick = Current.Game == null || Find.TickManager == null ? 0 : Find.TickManager.TicksGame;
        }
    }

    internal sealed class CommandException : BridgeException
    {
        public CommandException(int statusCode, string message) : base(statusCode, message)
        {
        }
    }

    internal static class CommandEnvelope
    {
        public static BridgeResponse Ok(CommandContext context, bool changed, object data, ReadRequest budget = null, string detailSection = null, string[] priorityFields = null)
        {
            var envelope = Dto.Obj(
                Dto.Field("schemaVersion", ReadEnvelope.SchemaVersion),
                Dto.Field("loadId", GameContext.LoadId),
                Dto.Field("tick", context.Tick),
                Dto.Field("mapId", context.Map == null ? null : context.Map.uniqueID.ToString()),
                Dto.Field("changed", changed),
                Dto.Field("data", data));
            BridgeResponse response = BridgeResponse.Json(HttpStatus.Ok, budget == null ? Json.Serialize(envelope)
                : ReadReplyBudget.Serialize(envelope, budget, detailSection: detailSection, priorityFields: priorityFields));
            response.Changed = changed;
            response.Rebuild = () => Ok(context, changed, data, budget, detailSection, priorityFields);
            return response;
        }
    }

    internal static class CommandUtil
    {
        // One serializer for each kind of body, made on its first use.
        private static class BodySerializer<T>
        {
            public static readonly DataContractJsonSerializer Instance = new DataContractJsonSerializer(typeof(T));
        }

        public static T ReadBody<T>(BridgeRequest request) where T : class, new()
        {
            if (string.IsNullOrWhiteSpace(request.Body))
            {
                return new T();
            }

            try
            {
                byte[] bytes = Encoding.UTF8.GetBytes(request.Body);
                using (MemoryStream stream = new MemoryStream(bytes))
                {
                    T body = BodySerializer<T>.Instance.ReadObject(stream) as T;
                    return body ?? new T();
                }
            }
            catch (Exception ex)
            {
                throw new CommandException(HttpStatus.BadRequest, "Invalid JSON body: " + ex.Message);
            }
        }

        public static CommandContext ContextFor(string mapId)
        {
            return new CommandContext(mapId);
        }

        public static void RequireMap(CommandContext context)
        {
            if (context.Map == null)
            {
                throw new CommandException(HttpStatus.Conflict, "No active map is loaded.");
            }
        }

        // The game's designators and right-click options read Find.CurrentMap, so commands built on
        // them act on the map shown in game.
        public static void RequireCurrentMap(CommandContext context)
        {
            RequireMap(context);
            if (context.Map != Find.CurrentMap)
            {
                throw new CommandException(HttpStatus.Conflict, "This command acts on the map shown in game (map " + Find.CurrentMap.uniqueID + "). Switch to map " + context.Map.uniqueID + " in game first.");
            }
        }

        // Refused for this reason, or not at all when there is none.
        public static void Refuse(string reason)
        {
            if (reason != null)
            {
                throw new CommandException(HttpStatus.Conflict, reason);
            }
        }

        public static void RequireField(object value, string field)
        {
            if (value == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field '" + field + "'.");
            }
        }

        public static string ValidateRequestId(string requestId)
        {
            if (requestId != null && (requestId.Trim().Length == 0 || requestId.Length > RequestIdShape.MaxLength))
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'requestId' must be 1 to " + RequestIdShape.MaxLength + " characters.");
            }
            return requestId;
        }

        public static Pawn ResolveSpawnedPawn(CommandContext context, string pawnId)
        {
            Pawn pawn = PawnReadService.FindPawn(context.Map, pawnId);
            if (pawn == null)
            {
                throw new CommandException(HttpStatus.NotFound, "Pawn not found.");
            }
            if (pawn.Dead || !pawn.Spawned)
            {
                throw new CommandException(HttpStatus.Conflict, "Pawn is not alive and spawned.");
            }
            return pawn;
        }

        public static Pawn ResolveColonyPawn(CommandContext context, string pawnId)
        {
            Pawn pawn = FindColonyPawn(context, pawnId);
            if (pawn == null)
            {
                throw new CommandException(HttpStatus.NotFound, "Pawn not found.");
            }
            return pawn;
        }

        // A pawn on the map, or one of the colony's or its guests anywhere else: in a caravan, a pod or a casket.
        public static Pawn FindColonyPawn(CommandContext context, string pawnId)
        {
            return PawnReadService.FindPawnOrHeld(context.Map, pawnId)
                ?? PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive.FirstOrDefault(each =>
                    each.HasId(pawnId) && (each.Faction == Faction.OfPlayer || each.HostFaction == Faction.OfPlayer));
        }

        public static Pawn ResolvePlayerControlledPawn(CommandContext context, string pawnId)
        {
            Pawn pawn = ResolveSpawnedPawn(context, pawnId);
            RequirePlayerControlled(pawn);
            return pawn;
        }

        public static void RequirePlayerControlled(Pawn pawn)
        {
            if (pawn == null || !pawn.IsPlayerControlled)
            {
                throw new CommandException(HttpStatus.Conflict, "Pawn is not player-controlled.");
            }
        }

        public static void RequireColonyPrisoner(Pawn pawn)
        {
            if (pawn == null || pawn.guest == null || !pawn.IsPrisonerOfColony)
            {
                throw new CommandException(HttpStatus.Conflict, "Pawn is not a colony prisoner.");
            }
        }

        // As the game's Hunt and Tame designators accept: animals and wild people.
        public static void RequireAnimalOrWildPerson(Pawn pawn)
        {
            if (pawn == null || !pawn.AnimalOrWildMan())
            {
                throw new CommandException(HttpStatus.Conflict, "Pawn is neither an animal nor a wild person.");
            }
        }

        public static void RequireColonyAnimal(Pawn pawn)
        {
            if (pawn == null || !pawn.IsColonyAnimal)
            {
                throw new CommandException(HttpStatus.Conflict, "Pawn is not a colony animal.");
            }
        }

        public static T ResolveDef<T>(string defName, string fieldName, string kind) where T : Def
        {
            if (string.IsNullOrWhiteSpace(defName))
            {
                throw new CommandException(HttpStatus.BadRequest, "Missing required field '" + fieldName + "'.");
            }

            T def = DefDatabase<T>.GetNamedSilentFail(defName);
            if (def == null)
            {
                throw new CommandException(HttpStatus.NotFound, kind + " not found.");
            }
            return def;
        }

        // One of the colors a tool offers, by defName, refused with the list.
        public static ColorDef RequireColor(string name, IEnumerable<ColorDef> offered)
        {
            List<ColorDef> colors = offered.ToList();
            ColorDef color = name == null ? null : colors.FirstOrDefault(each => string.Equals(each.defName, name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (color == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Field 'color' must be one of " + string.Join(", ", colors.Select(each => each.defName).ToArray()) + ".");
            }
            return color;
        }

        public static object DefSummary(Def def)
        {
            return SummaryDto.Def(def);
        }

        public static object PawnSummary(Pawn pawn)
        {
            return SummaryDto.Pawn(pawn);
        }
    }
}
