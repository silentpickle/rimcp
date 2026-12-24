using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using RimWorld;
using RimWorld.Planet;
using RiMCP.Read;
using Verse;

namespace RiMCP.Command
{
    // The targets any call that presses something may give. Every tool that presses takes the same ones.
    [DataContract]
    internal class AimedBody
    {
        [DataMember(Name = "aimId")] public string AimId { get; set; }
        [DataMember(Name = "aimX")] public int? AimX { get; set; }
        [DataMember(Name = "aimZ")] public int? AimZ { get; set; }
        [DataMember(Name = "aim2Id")] public string Aim2Id { get; set; }
        [DataMember(Name = "aim2X")] public int? Aim2X { get; set; }
        [DataMember(Name = "aim2Z")] public int? Aim2Z { get; set; }
        [DataMember(Name = "aimWorldObjectId")] public int? AimWorldObjectId { get; set; }
        [DataMember(Name = "aimTile")] public string AimTile { get; set; }
        [DataMember(Name = "irreversible")] public bool? Irreversible { get; set; }

        public bool GivesAim
        {
            get { return AimId != null || AimX.HasValue || AimZ.HasValue || Aim2Id != null || Aim2X.HasValue || Aim2Z.HasValue || AimWorldObjectId.HasValue || AimTile != null; }
        }

        public string AimKey()
        {
            return string.Join("|", new object[] { AimId, AimX, AimZ, Aim2Id, Aim2X, Aim2Z, AimWorldObjectId, AimTile, Irreversible == true }.Select(each => each == null ? "" : each.ToString()).ToArray());
        }

        public AimList Aims()
        {
            return new AimList(new MapAim(AimId, AimX, AimZ, "aim"), new MapAim(Aim2Id, Aim2X, Aim2Z, "aim2"), new WorldAim(AimWorldObjectId, AimTile), Irreversible == true);
        }
    }

    // A thing or a cell. The map is known only once the game asks: a landing is on another map.
    internal sealed class MapAim
    {
        private readonly string id;
        private readonly int? x;
        private readonly int? z;
        private readonly string field;

        public MapAim(string id, int? x, int? z, string field)
        {
            this.id = id;
            this.x = x;
            this.z = z;
            this.field = field;
            Targets.RequireShape(id, x, z, field);
        }

        public bool Given
        {
            get { return !string.IsNullOrWhiteSpace(id) || x.HasValue; }
        }

        public LocalTargetInfo On(Map map)
        {
            return Targets.Parse(map, id, x, z, field);
        }

        // A mistyped id is refused before anything is pressed.
        public void RequireThing()
        {
            if (!string.IsNullOrWhiteSpace(id) && Find.Maps?.Any(map => Targets.FindVisibleThing(map, id) != null) != true)
            {
                throw new CommandException(HttpStatus.NotFound, "No thing '" + id + "' on any map.");
            }
        }
    }

    internal sealed class WorldAim
    {
        private readonly int? objectId;
        private readonly string tile;

        public WorldAim(int? objectId, string tile)
        {
            this.objectId = objectId;
            this.tile = tile;
            if (objectId.HasValue && tile != null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Give aimWorldObjectId or aimTile, not both.");
            }
        }

        public bool Given
        {
            get { return objectId.HasValue || tile != null; }
        }

        public GlobalTargetInfo Target()
        {
            if (!Given)
            {
                return GlobalTargetInfo.Invalid;
            }
            if (objectId.HasValue)
            {
                WorldObject named = Find.WorldObjects.AllWorldObjects.FirstOrDefault(each => each.ID == objectId && each.Spawned);
                return named ?? throw new CommandException(HttpStatus.NotFound, "No world object with that id. Use list_world, or give aimTile.");
            }
            PlanetTile place = CaravanTiles.RequireTile(tile);
            // As a click there would: what stands on the tile comes before the tile.
            WorldObject there = Find.WorldObjects.ObjectsAt(place).Where(each => each.SelectableNow).OrderByDescending(each => each.def.expandingIconPriority).FirstOrDefault();
            return there != null ? there : new GlobalTargetInfo(place);
        }
    }

    // What a call aims at, given out as the game asks. Why: docs/DESIGN.md#options-that-ask-for-a-target
    internal sealed class AimList
    {
        private const string SecondField = "aim2Id, or as aim2X and aim2Z";
        private const string WorldFields = "aimWorldObjectId, or as aimTile";

        private readonly MapAim[] onMap;
        private readonly string firstField;
        private int asked;

        public readonly WorldAim World;
        // The caller agreed to what can't be taken back.
        public readonly bool Irreversible;

        public AimList(MapAim first, MapAim second, WorldAim world, bool irreversible, string firstField = "aimId, or as aimX and aimZ")
        {
            onMap = new[] { first, second };
            this.firstField = firstField;
            World = world;
            Irreversible = irreversible;
            if (second.Given && !first.Given)
            {
                throw new CommandException(HttpStatus.BadRequest, "Give the first target too: aimId, or aimX and aimZ.");
            }
        }

        public static AimList None
        {
            get { return Cell(null, null); }
        }

        // For a tool that takes one cell as x and z.
        public static AimList Cell(int? x, int? z)
        {
            return new AimList(new MapAim(null, x, z, "aim"), new MapAim(null, null, null, "aim2"), new WorldAim(null, null), false, "x and z");
        }

        public bool GivesFirst
        {
            get { return onMap[0].Given; }
        }

        public void RequireThings()
        {
            foreach (MapAim aim in onMap)
            {
                aim.RequireThing();
            }
            World.Target();
        }

        // The next target on the map, or an invalid one when the call gave no more.
        public LocalTargetInfo Next(Map map)
        {
            asked++;
            return asked > onMap.Length ? LocalTargetInfo.Invalid : onMap[asked - 1].On(map);
        }

        // How to give the target the game asked for last.
        public string HowTo()
        {
            return asked > onMap.Length ? " It asks for more targets than a call can give." : " Give it as " + (asked == 1 ? firstField : SecondField) + ".";
        }

        public static string HowToOnWorld()
        {
            return " Give it as " + WorldFields + ".";
        }
    }
}
