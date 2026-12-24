using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Command;
using Verse;

namespace RiMCP.Read
{
    internal static class InfoCardReadService
    {
        // These are the info card's data producers. Calling them directly leaves its shared UI
        // selection, cache, and scroll state alone.
        private static readonly MethodInfo DefStats = StatsMethod(typeof(Def), typeof(ThingDef));
        private static readonly MethodInfo AbilityStats = StatsMethod(typeof(AbilityDef));
        private static readonly MethodInfo ThingStats = StatsMethod(typeof(Thing));

        private static MethodInfo StatsMethod(params Type[] types)
        {
            return typeof(StatsReportUtility).GetMethod("StatsToDraw", BindingFlags.Static | BindingFlags.NonPublic,
                null, types, null);
        }

        // What a card is about: a visible thing on a map, or a def with an optional material.
        private sealed class InfoSubject
        {
            public readonly ReadContext Context;
            public readonly Thing Thing;
            public readonly Def Def;
            public readonly ThingDef Stuff;

            public InfoSubject(ReadContext context, Thing thing, Def def, ThingDef stuff)
            {
                Context = context;
                Thing = thing;
                Def = def;
                Stuff = stuff;
            }
        }

        public static BridgeResponse GetInfo(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.From(request);
            RequireOneSubject(context.Request);
            InfoSubject subject = FindSubject(request, context);
            if (subject.Def == null)
            {
                return BridgeResponse.Error(HttpStatus.NotFound, "Def or visible thing not found.");
            }
            StatRequest statRequest = StatRequestFor(subject);
            Page<StatDrawEntry> page = new Page<StatDrawEntry>(MatchingEntries(subject, statRequest), subject.Context.Request);
            return Card(subject, statRequest, page);
        }

        // Exactly one of thingId and defName, and kind and stuff only describe a def.
        private static void RequireOneSubject(ReadRequest query)
        {
            string thingId = query.Get("thingId");
            if (string.IsNullOrWhiteSpace(thingId) == string.IsNullOrWhiteSpace(query.Get("defName")) ||
                thingId != null && (query.Get("kind") != null || query.Get("stuff") != null))
            {
                throw new BridgeException(HttpStatus.BadRequest, "Give thingId or defName. Only defName accepts kind and stuff.");
            }
        }

        // A thing is looked up on the request's map, which must exist; a def needs no map.
        private static InfoSubject FindSubject(BridgeRequest request, ReadContext context)
        {
            string thingId = context.Request.Get("thingId");
            return string.IsNullOrWhiteSpace(thingId) ? FindDefSubject(context) : FindThingSubject(request, thingId);
        }

        private static InfoSubject FindThingSubject(BridgeRequest request, string thingId)
        {
            ReadContext context = ReadContext.FromMap(request);
            Thing thing = Targets.FindVisibleThing(context.Map, thingId);
            return new InfoSubject(context, thing, thing?.def, null);
        }

        private static InfoSubject FindDefSubject(ReadContext context)
        {
            ReadRequest query = context.Request;
            Def def = DefReadService.FindDef(query.Get("defName"), query.Get("kind"));
            return new InfoSubject(context, null, def, Material(def, query.Get("stuff")));
        }

        // A material is optional, but one that is named must be a material the def, a ThingDef, can be made of.
        private static ThingDef Material(Def def, string stuffName)
        {
            if (string.IsNullOrWhiteSpace(stuffName))
            {
                return null;
            }
            ThingDef stuff = DefDatabase<ThingDef>.GetNamedSilentFail(stuffName);
            if (stuff == null || !(def is ThingDef materialTarget) || !GenStuff.AllowedStuffsFor(materialTarget).Contains(stuff))
            {
                throw new BridgeException(HttpStatus.BadRequest, "Give a material allowed for this ThingDef.");
            }
            return stuff;
        }

        private static StatRequest StatRequestFor(InfoSubject subject)
        {
            if (subject.Thing != null)
            {
                return StatRequest.For(subject.Thing);
            }
            return subject.Def is BuildableDef buildable ? StatRequest.For(buildable, subject.Stuff) : StatRequest.ForEmpty();
        }

        // The card's entries, or only those whose stat defName or label holds the query.
        private static IEnumerable<StatDrawEntry> MatchingEntries(InfoSubject subject, StatRequest statRequest)
        {
            string search = subject.Context.Request.Get("query");
            IEnumerable<StatDrawEntry> entries = Entries(subject.Def, subject.Thing, subject.Stuff, statRequest);
            if (string.IsNullOrWhiteSpace(search))
            {
                return entries;
            }
            return entries.Where(entry => Contains(entry.stat?.defName, search) || Contains(entry.LabelCap, search));
        }

        private static BridgeResponse Card(InfoSubject subject, StatRequest statRequest, Page<StatDrawEntry> page)
        {
            ReadRequest query = subject.Context.Request;
            Def def = subject.Def;
            Thing thing = subject.Thing;
            bool explain = query.Wants("explanations");
            return ReadEnvelope.Ok(subject.Context, Dto.Obj(
                Dto.Field("defName", def.defName),
                Dto.Field("label", ReadUtil.DefLabel(def)),
                Dto.Field("description", def.description?.StripTags()),
                Dto.Field("sourceMod", def.modContentPack?.PackageId),
                Dto.Field("thingId", ReadUtil.ThingId(thing)),
                Dto.Field("inspectText", InspectText(thing, query)),
                Dto.Field("stuff", (thing?.Stuff ?? subject.Stuff)?.defName),
                Dto.Field("prerequisites", Prerequisites(def)),
                Dto.Field("parts", Parts(def, thing, query.Wants("buttons"))),
                Dto.Field("art", query.Wants("art") ? ArtRead.Art(thing) : null),
                Dto.Field("book", query.Wants("art") ? ArtRead.Book(thing) : null),
                Dto.Field("stats", page.Items.Select(entry => Describe(entry, statRequest, explain)).ToArray())),
                page.Truncated, page.NextCursor, "stats");
        }

        private static string InspectText(Thing thing, ReadRequest query)
        {
            return thing != null && query.Wants("inspectText") ? ReadProjection.InspectText(thing) : null;
        }

        private static IEnumerable<StatDrawEntry> Entries(Def def, Thing thing, ThingDef stuff, StatRequest request)
        {
            MethodInfo method = thing != null ? ThingStats : def is AbilityDef ? AbilityStats : DefStats;
            if (method == null)
            {
                throw new BridgeException(HttpStatus.NotImplemented, "This game version does not expose the expected info-card data.");
            }
            object[] args = thing != null ? new object[] { thing } : def is AbilityDef ? new object[] { def } : new object[] { def, stuff };
            IEnumerable<StatDrawEntry> entries = (IEnumerable<StatDrawEntry>)method.Invoke(null, args);
            IEnumerable<StatDrawEntry> special = def.SpecialDisplayStats(request);
            IEnumerable<StatDrawEntry> visible = thing == null
                ? special.Concat(entries.Where(entry => entry.ShouldDisplay()))
                : special.Concat(entries).Where(entry => (entry.stat == null || entry.stat.showNonAbstract) && entry.ShouldDisplay(thing));
            return visible.OrderBy(entry => entry.category?.displayOrder ?? 0)
                .ThenByDescending(entry => entry.DisplayPriorityWithinCategory).ThenBy(entry => entry.LabelCap);
        }

        private static object Describe(StatDrawEntry entry, StatRequest request, bool explain)
        {
            return Dto.Obj(
                Dto.Field("defName", entry.stat?.defName),
                Dto.Field("category", entry.category?.defName),
                Dto.Field("label", entry.LabelCap.StripTags()),
                Dto.Field("value", entry.ValueString.StripTags()),
                Dto.Field("explanation", explain ? entry.GetExplanationText(request)?.StripTags() : null));
        }

        private static string[] Prerequisites(Def def)
        {
            IEnumerable<ResearchProjectDef> projects = (def as BuildableDef)?.researchPrerequisites ??
                (def as ResearchProjectDef)?.prerequisites;
            if (def is RecipeDef recipe)
            {
                projects = (recipe.researchPrerequisites ?? Enumerable.Empty<ResearchProjectDef>())
                    .Concat(recipe.researchPrerequisite == null ? Enumerable.Empty<ResearchProjectDef>() : new[] { recipe.researchPrerequisite });
            }
            return projects?.Select(project => project.defName).Distinct().ToArray() ?? Array.Empty<string>();
        }

        private static object Parts(Def def, Thing live, bool includeButtons)
        {
            ThingDef thing = def as ThingDef;
            BuildableDef buildable = def as BuildableDef;
            IEnumerable<Type> tabs = live != null
                ? live.GetInspectTabs()?.Where(tab => tab != null).Select(tab => tab.GetType())
                : thing?.inspectorTabs;
            object[] buttons = includeButtons && live != null
                ? GizmoService.Build(live).Select(entry => GameActions.PressedBy(entry.Command)).Distinct().Select(Part).ToArray()
                : null;
            return Dto.Obj(
                Dto.Field("thingClass", Part(thing?.thingClass)),
                Dto.Field("inspectTabs", tabs?.Distinct().Select(Part).ToArray()),
                Dto.Field("buttonActions", buttons),
                Dto.Field("comps", thing?.comps?.Select(comp => Part(comp.compClass)).Where(part => part != null).ToArray()),
                Dto.Field("placeWorkers", buildable?.placeWorkers?.Select(Part).Where(part => part != null).ToArray()));
        }

        private static object Part(Type type)
        {
            return type == null ? null : Dto.Obj(Dto.Field("class", type.FullName),
                Dto.Field("mod", GameActions.IsGame(type.Assembly) ? "RimWorld" : GameActions.ModName(type.Assembly)));
        }

        private static bool Contains(string text, string query)
        {
            return text != null && text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
