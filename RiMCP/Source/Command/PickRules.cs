using System;
using System.Collections.Generic;
using System.Linq;
using RiMCP.Read;

namespace RiMCP.Command
{
    // One thing a window lets the player tick.
    internal sealed class PickChoice
    {
        public string Id;
        public string Label;
        public string Detail;
        public string DisabledReason;

        public object ToDto()
        {
            return Dto.Obj(Dto.Field("id", Id), Dto.Field("label", Label), Dto.Field("detail", Detail), Dto.Field("disabledReason", DisabledReason));
        }
    }

    // Choices of which so many must be ticked, such as a child's passions.
    internal sealed class PickGroup
    {
        public string Role;
        public int Choose;
        public List<PickChoice> Choices = new List<PickChoice>();

        public object ToDto()
        {
            return Dto.Obj(Dto.Field("role", Role), Dto.Field("choose", Choose), Dto.Field("choices", Choices.Select(choice => choice.ToDto()).ToArray()));
        }
    }

    internal static class PickRules
    {
        // Why these picks don't answer the window, or null.
        public static string Refusal(IList<PickGroup> groups, string[] picks)
        {
            string[] given = picks ?? Array.Empty<string>();
            string repeated = given.GroupBy(id => id).Where(same => same.Count() > 1).Select(same => same.Key).FirstOrDefault();
            if (repeated != null)
            {
                return "'" + repeated + "' is picked twice.";
            }
            return given.Select(id => ChoiceRefusal(groups, id)).FirstOrDefault(refusal => refusal != null) ??
                groups.Where(group => In(group, given).Count != group.Choose).Select(group => "Give picks with " + group.Choose + " " + group.Role + ", from fields.").FirstOrDefault();
        }

        // The group's choices that are picked, in the order the window shows them.
        public static List<PickChoice> In(PickGroup group, string[] picks)
        {
            return group.Choices.Where(choice => (picks ?? Array.Empty<string>()).Contains(choice.Id)).ToList();
        }

        // What must be picked, for the option's text.
        public static string Wanted(IList<PickGroup> groups)
        {
            return groups.Count == 0 ? "nothing left to pick" : string.Join(", ", groups.Select(group => group.Choose + " " + group.Role));
        }

        private static string ChoiceRefusal(IList<PickGroup> groups, string id)
        {
            PickChoice choice = groups.SelectMany(group => group.Choices).FirstOrDefault(each => each.Id == id);
            if (choice == null)
            {
                return "This window has no choice '" + id + "'; fields lists them.";
            }
            return choice.DisabledReason == null ? null : "'" + choice.Label + "' can't be picked: " + choice.DisabledReason;
        }
    }
}
