using System.Linq;
using System.Runtime.Serialization;

namespace RiMCP.Command
{
    // What open_window is asked to open.
    [DataContract]
    internal sealed class OpenWindowBody
    {
        [DataMember(Name = "tab")]
        public string Tab { get; set; }

        [DataMember(Name = "mechanitorId")]
        public string MechanitorId { get; set; }

        [DataMember(Name = "group")]
        public int? Group { get; set; }

        [DataMember(Name = "thingId")]
        public string ThingId { get; set; }

        [DataMember(Name = "card")]
        public bool? Card { get; set; }

        [DataMember(Name = "rename")]
        public bool? Rename { get; set; }

        [DataMember(Name = "zoneId")]
        public string ZoneId { get; set; }

        [DataMember(Name = "worldObjectId")]
        public int? WorldObjectId { get; set; }

        [DataMember(Name = "tile")]
        public string Tile { get; set; }

        [DataMember(Name = "inspect")]
        public string Inspect { get; set; }

        [DataMember(Name = "requestId")]
        public string RequestId { get; set; }

        public bool OnWorld
        {
            get { return WorldObjectId.HasValue || Given(Tile); }
        }

        // What is wrong with the fields given together, or null.
        public string Wrong()
        {
            if (new[] { Given(Tab), Given(MechanitorId), Given(ThingId), Given(ZoneId), Given(Tile), WorldObjectId.HasValue }.Count(each => each) != 1)
            {
                return "Give one thing to open: tab, a main tab such as Animals; mechanitorId with group; thingId with card, rename or inspect; or zoneId, worldObjectId or tile with inspect.";
            }
            if (Card == true && (!Given(ThingId) || Inspect != null))
            {
                return "card opens the information card of a thingId; give it without inspect.";
            }
            if (Rename == true && (!Given(ThingId) || Inspect != null || Card == true))
            {
                return "rename opens the rename window of a thingId; give it without card or inspect.";
            }
            return Inspect != null && (Given(Tab) || Given(MechanitorId)) ? "inspect names a tab of a thingId, zoneId, worldObjectId or tile." : null;
        }

        public static bool Given(string field)
        {
            return !string.IsNullOrWhiteSpace(field);
        }
    }
}
