using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RiMCP.Bridge;
using Verse;
using Verse.AI;

namespace RiMCP.Read
{
    internal static class DefReadService
    {
        private static readonly object DefKindLock = new object();
        private static Dictionary<string, DefKind> defKindsByKey;
        private static List<DefKind> defKinds;
        // Only touched from the main thread, like every bridge handler.
        private static readonly Dictionary<Type, DefIndex> indexes = new Dictionary<Type, DefIndex>();
        private static readonly Dictionary<ThingCategory, string> ThingCategoryNames = Enum.GetValues(typeof(ThingCategory))
            .Cast<ThingCategory>()
            .Distinct()
            .ToDictionary(category => category, category => category.ToString());

        public static BridgeResponse SearchDefs(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.From(request);
            if (!string.IsNullOrWhiteSpace(context.Request.Get("architect")))
            {
                return SearchArchitect(context);
            }
            string kind = string.IsNullOrWhiteSpace(context.Request.Get("kind")) ? "thing" : context.Request.Get("kind");
            string query = context.Request.Get("query") ?? "";
            string category = context.Request.Get("category");

            IEnumerable<Def> source;
            if (IsAllKind(kind))
            {
                source = DatabaseKinds()
                    .OrderBy(item => item.Kind, StringComparer.Ordinal)
                    .SelectMany(DefsForKind);
                kind = "all";
            }
            else
            {
                DefKind resolved;
                if (!TryResolveKind(kind, out resolved))
                {
                    return UnknownKind(kind);
                }
                source = DefsForKind(resolved);
                // A subclass has its parent's kind, but asking for it finds only its own defs.
                kind = resolved.Type == resolved.DatabaseType ? resolved.Kind : TrimDefSuffix(kind);
            }

            // Indexes are already sorted, so the page stops scanning once it is full.
            source = source
                .Where(def => MatchesQuery(def, query))
                .Where(def => MatchesCategory(def, category));

            Page<Def> page = new Page<Def>(source, context.Request);
            return ReadEnvelope.Ok(context, Dto.Obj(
                Dto.Field("kind", kind),
                Dto.Field("query", query),
                Dto.Field("category", category),
                Dto.Field("defs", page.Items.Select(def => SerializeDef(def, ReadDetail.Summary)).ToArray())),
                page.Truncated,
                page.NextCursor, "defs");
        }

        private static BridgeResponse SearchArchitect(ReadContext context)
        {
            string category = context.Request.Get("architect");
            string query = context.Request.Get("query") ?? "";
            Page<BuildableDef> page = new Page<BuildableDef>(ArchitectMenu.Offered(category).Where(def => MatchesQuery(def, query)), context.Request);
            return ReadEnvelope.Ok(context, Dto.Obj(
                Dto.Field("architect", category),
                Dto.Field("orders", context.Request.Cursor == 0 ? ArchitectOrders.Rows(category, query) : null),
                Dto.Field("defs", page.Items.Select(ArchitectMenu.Row).ToArray())), page.Truncated, page.NextCursor, "defs");
        }

        public static BridgeResponse GetDef(BridgeRequest request, RouteMatch route)
        {
            ReadContext context = ReadContext.From(request);
            string defName = route["defName"];
            string kind = context.Request.Get("kind");

            Def def = FindDef(defName, kind);
            return def == null ? BridgeResponse.Error(HttpStatus.NotFound, "Def not found.") : ReadEnvelope.Ok(context, SerializeDef(def, ReadDetail.Full));
        }

        internal static Def FindDef(string defName, string kind)
        {
            IEnumerable<DefKind> kinds;
            if (string.IsNullOrWhiteSpace(kind) || IsAllKind(kind))
            {
                kinds = DatabaseKinds();
            }
            else
            {
                DefKind resolved;
                if (!TryResolveKind(kind, out resolved))
                {
                    throw new BridgeException(HttpStatus.BadRequest, UnknownKind(kind).ErrorMessage);
                }
                kinds = new[] { resolved };
            }

            return kinds.Select(item => FindNamed(item, defName)).FirstOrDefault(found => found != null);
        }

        private static bool TryResolveKind(string kind, out DefKind resolved)
        {
            return DefKindsByKey().TryGetValue(NormalizeKind(kind), out resolved);
        }

        // Kinds that own a DefDatabase. Subclass kinds read their ancestor's database.
        private static IEnumerable<DefKind> DatabaseKinds()
        {
            return DefKinds().Where(kind => kind.Type == kind.DatabaseType);
        }

        private static IEnumerable<Def> DefsForKind(DefKind kind)
        {
            Def[] sorted = Index(kind.DatabaseType).Sorted;
            return kind.Type == kind.DatabaseType ? sorted : sorted.Where(def => kind.Type.IsInstanceOfType(def));
        }

        private static Def FindNamed(DefKind kind, string defName)
        {
            Def def;
            return defName != null && Index(kind.DatabaseType).ByName.TryGetValue(defName, out def) && kind.Type.IsInstanceOfType(def) ? def : null;
        }

        private static DefIndex Index(Type databaseType)
        {
            IList defs = DatabaseList(databaseType);
            DefIndex index;
            // DefDatabase contents are fixed after load; the count catches late additions.
            if (!indexes.TryGetValue(databaseType, out index) || index.Count != defs.Count)
            {
                index = new DefIndex(defs);
                indexes[databaseType] = index;
            }
            return index;
        }

        private static IList DatabaseList(Type databaseType)
        {
            PropertyInfo property = typeof(DefDatabase<>).MakeGenericType(databaseType)
                .GetProperty("AllDefsListForReading", BindingFlags.Public | BindingFlags.Static);
            return (property == null ? null : property.GetValue(null, null) as IList) ?? new Def[0];
        }

        private static Dictionary<string, DefKind> DefKindsByKey()
        {
            EnsureDefKinds();
            return defKindsByKey;
        }

        private static List<DefKind> DefKinds()
        {
            EnsureDefKinds();
            return defKinds;
        }

        private static void EnsureDefKinds()
        {
            if (defKindsByKey != null)
            {
                return;
            }

            lock (DefKindLock)
            {
                if (defKindsByKey != null)
                {
                    return;
                }

                Dictionary<Type, DefKind> byType = new Dictionary<Type, DefKind>();
                Dictionary<string, DefKind> byKey = new Dictionary<string, DefKind>();
                // Listed types first, so "thing" is ThingDef and not a mod's subclass of it.
                foreach (Type type in DiscoverDefTypes().OrderBy(ListedFirst))
                {
                    DefKind kind = new DefKind(type, DatabaseTypeFor(type), KindForType(type), LegacyKindSortIndex(type));
                    byType[type] = kind;
                    AddKindKey(byKey, kind.Kind, kind);
                    AddKindKey(byKey, type.Name, kind);
                    AddKindKey(byKey, TrimDefSuffix(type.Name), kind);
                }

                AddAlias(byKey, byType, typeof(ResearchProjectDef), "research");
                AddAlias(byKey, byType, typeof(WorkTypeDef), "work");
                AddAlias(byKey, byType, typeof(WorkTypeDef), "work_type");
                AddAlias(byKey, byType, typeof(PawnKindDef), "pawn_kind");
                AddAlias(byKey, byType, typeof(DesignationCategoryDef), "designation");

                defKinds = byType.Values
                    .OrderBy(kind => kind.SortIndex)
                    .ThenBy(kind => kind.Kind)
                    .ToList();
                defKindsByKey = byKey;
            }
        }

        private static IEnumerable<Type> DiscoverDefTypes()
        {
            HashSet<Type> seen = new HashSet<Type>();
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            foreach (Assembly assembly in assemblies)
            {
                Type[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    types = ex.Types;
                }
                catch
                {
                    continue;
                }

                foreach (Type type in types)
                {
                    if (type == null || type.IsAbstract || !typeof(Def).IsAssignableFrom(type) || type == typeof(Def))
                    {
                        continue;
                    }
                    if (seen.Add(type))
                    {
                        yield return type;
                    }
                }
            }
        }

        // Mirrors GenDefDatabase.AllDefTypesWithDatabases: a def type owns a database unless a
        // non-abstract ancestor does, in which case its defs live in the topmost such ancestor's.
        private static Type DatabaseTypeFor(Type type)
        {
            Type database = type;
            for (Type ancestor = type.BaseType; ancestor != null && ancestor != typeof(Def); ancestor = ancestor.BaseType)
            {
                if (!ancestor.IsAbstract)
                {
                    database = ancestor;
                }
            }
            return database;
        }

        private static void AddAlias(Dictionary<string, DefKind> byKey, Dictionary<Type, DefKind> byType, Type type, string alias)
        {
            DefKind kind;
            if (byType.TryGetValue(type, out kind))
            {
                AddKindKey(byKey, alias, kind);
            }
        }

        private static void AddKindKey(Dictionary<string, DefKind> byKey, string key, DefKind kind)
        {
            string normalized = NormalizeKind(key);
            if (normalized.Length > 0 && !byKey.ContainsKey(normalized))
            {
                byKey[normalized] = kind;
            }
        }

        private static string NormalizeKind(string kind)
        {
            string text = TrimDefSuffix(kind ?? "");
            string normalized = "";
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c != '_' && c != '-' && !char.IsWhiteSpace(c))
                {
                    normalized += char.ToLowerInvariant(c);
                }
            }
            return normalized;
        }

        private static string TrimDefSuffix(string text)
        {
            return text != null && text.EndsWith("Def", StringComparison.OrdinalIgnoreCase)
                ? text.Substring(0, text.Length - 3)
                : (text ?? "");
        }

        private static bool IsAllKind(string kind)
        {
            return string.Equals(kind, "all", StringComparison.OrdinalIgnoreCase);
        }

        private static BridgeResponse UnknownKind(string kind)
        {
            string examples = string.Join(", ", DefKinds().Select(item => item.Kind).Distinct().Take(12).ToArray());
            return BridgeResponse.Error(HttpStatus.BadRequest, "Unknown def kind '" + kind + "'. Use any loaded Def type name without the Def suffix, or one of: all, " + examples + ".");
        }

        private static bool MatchesQuery(Def def, string query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return true;
            }
            return ContainsIgnoreCase(def.defName, query) ||
                   ContainsIgnoreCase(def.label, query) ||
                   ContainsIgnoreCase(def.description, query);
        }

        private static bool MatchesCategory(Def def, string category)
        {
            if (string.IsNullOrWhiteSpace(category))
            {
                return true;
            }
            ThingDef thing = def as ThingDef;
            if (thing != null)
            {
                string categoryName;
                if (ThingCategoryNames.TryGetValue(thing.category, out categoryName) && ContainsIgnoreCase(categoryName, category))
                {
                    return true;
                }
                return thing.thingCategories != null && thing.thingCategories.Any(cat => ContainsIgnoreCase(cat.defName, category));
            }
            return ContainsIgnoreCase(def.GetType().Name, category);
        }

        private static bool ContainsIgnoreCase(string text, string needle)
        {
            return text != null && text.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static object SerializeDef(Def def, ReadDetail detail)
        {
            Dictionary<string, object> dto = Dto.Obj(
                Dto.Field("kind", KindForDef(def)),
                Dto.Field("typeName", def.GetType().FullName),
                Dto.Field("defName", def.defName),
                Dto.Field("label", ReadUtil.DefLabel(def)),
                Dto.Field("description", detail == ReadDetail.Summary ? null : def.description));

            if (def.modContentPack != null)
            {
                dto["sourceMod"] = Dto.Obj(
                    Dto.Field("packageId", def.modContentPack.PackageId),
                    Dto.Field("name", def.modContentPack.Name));
            }

            ThingDef thing = def as ThingDef;
            if (thing != null)
            {
                dto["thing"] = SerializeThingDef(thing, detail);
            }
            RecipeDef recipe = def as RecipeDef;
            if (recipe != null)
            {
                dto["recipe"] = SerializeRecipeDef(recipe, detail);
            }
            ResearchProjectDef research = def as ResearchProjectDef;
            if (research != null)
            {
                dto["research"] = ResearchReadService.SerializeProject(research, detail);
            }
            WorkTypeDef workType = def as WorkTypeDef;
            if (workType != null)
            {
                dto["workType"] = Dto.Obj(
                    Dto.Field("naturalPriority", workType.naturalPriority),
                    Dto.Field("workTags", workType.workTags.ToString()));
            }
            StatDef stat = def as StatDef;
            if (stat != null)
            {
                dto["stat"] = Dto.Obj(
                    Dto.Field("category", stat.category == null ? null : stat.category.defName),
                    Dto.Field("toStringStyle", stat.toStringStyle.ToString()));
            }
            TerrainDef terrain = def as TerrainDef;
            BuildableDef buildable = def as BuildableDef;
            if (detail != ReadDetail.Summary && buildable?.designationCategory != null)
            {
                dto["build"] = ArchitectMenu.Placement(buildable);
            }
            if (terrain != null)
            {
                dto["terrain"] = Dto.Obj(
                    Dto.Field("fertility", terrain.fertility),
                    Dto.Field("pathCost", terrain.pathCost),
                    Dto.Field("affordances", terrain.affordances == null ? new object[0] : terrain.affordances.Select(a => a.defName).ToArray()));
            }
            return dto;
        }

        private static object SerializeThingDef(ThingDef def, ReadDetail detail)
        {
            Dictionary<string, object> dto = Dto.Obj(
                Dto.Field("category", def.category.ToString()),
                Dto.Field("thingCategories", def.thingCategories == null ? new object[0] : def.thingCategories.Select(cat => cat.defName).OrderBy(name => name).ToArray()),
                Dto.Field("size", Dto.Obj(Dto.Field("x", def.size.x), Dto.Field("z", def.size.z))),
                Dto.Field("selectable", def.selectable),
                Dto.Field("haulable", def.EverHaulable),
                Dto.Field("nutrition", ResourceReadService.NutritionPerUnit(def)));

            if (detail != ReadDetail.Summary)
            {
                dto["race"] = def.race == null ? null : Dto.Obj(
                    Dto.Field("humanlike", def.race.Humanlike),
                    Dto.Field("animal", def.race.Animal),
                    Dto.Field("fleshType", def.race.FleshType == null ? null : def.race.FleshType.defName));
                dto["plant"] = def.plant == null ? null : Dto.Obj(
                    Dto.Field("sowTags", def.plant.sowTags),
                    Dto.Field("harvestYield", def.plant.harvestYield),
                    Dto.Field("growDays", def.plant.growDays));
                dto["building"] = def.building == null ? null : Dto.Obj(
                    Dto.Field("isEdifice", def.building.isEdifice),
                    Dto.Field("buildingTags", def.building.buildingTags));
                dto["statBases"] = def.statBases == null
                    ? new object[0]
                    : def.statBases.OrderBy(stat => stat.stat.defName).Select(stat => Dto.Obj(
                        Dto.Field("stat", stat.stat.defName),
                        Dto.Field("value", stat.value))).ToArray();
            }
            return dto;
        }

        private static object SerializeRecipeDef(RecipeDef recipe, ReadDetail detail)
        {
            Dictionary<string, object> dto = Dto.Obj(
                Dto.Field("workAmount", recipe.WorkAmountTotal(null)),
                Dto.Field("workSkill", recipe.workSkill == null ? null : recipe.workSkill.defName),
                Dto.Field("workSpeedStat", recipe.workSpeedStat == null ? null : recipe.workSpeedStat.defName));
            if (detail != ReadDetail.Summary)
            {
                dto["products"] = recipe.products == null
                    ? new object[0]
                    : recipe.products.Select(product => Dto.Obj(
                        Dto.Field("defName", product.thingDef == null ? null : product.thingDef.defName),
                        Dto.Field("count", product.count))).ToArray();
                dto["ingredients"] = recipe.ingredients == null
                    ? new object[0]
                    : recipe.ingredients.Select(ingredient => Dto.Obj(
                        Dto.Field("count", ingredient.GetBaseCount()),
                        Dto.Field("filterSummary", ingredient.filter == null ? null : ingredient.filter.Summary))).ToArray();
            }
            return dto;
        }

        // The def types with a fixed kind name, in the legacy sort order. Other types are named for
        // themselves and sort after these.
        private static readonly ListedKind[] ListedKinds =
        {
            new ListedKind(typeof(ThingDef), "thing"),
            new ListedKind(typeof(RecipeDef), "recipe"),
            new ListedKind(typeof(ResearchProjectDef), "research"),
            new ListedKind(typeof(WorkTypeDef), "workType"),
            new ListedKind(typeof(StatDef), "stat"),
            new ListedKind(typeof(TerrainDef), "terrain"),
            new ListedKind(typeof(BiomeDef), "biome"),
            new ListedKind(typeof(PawnKindDef), "pawnKind"),
            new ListedKind(typeof(DesignationCategoryDef), "designation"),
            new ListedKind(typeof(JobDef), "job"),
            new ListedKind(typeof(WeatherDef), "weather"),
        };

        private const int UnlistedSortIndex = 1000;

        private static string KindForDef(Def def)
        {
            return KindForType(def.GetType());
        }

        // A listed type's name for it and for its subclasses, so a mod's ThingDef subclass is a
        // "thing"; any other type is named for itself.
        private static string KindForType(Type type)
        {
            int index = ListedIndex(type);
            if (index >= 0)
            {
                return ListedKinds[index].Kind;
            }
            string name = TrimDefSuffix(type.Name);
            return name.Length == 0 ? type.Name : char.ToLowerInvariant(name[0]) + name.Substring(1);
        }

        private static int LegacyKindSortIndex(Type type)
        {
            int index = ListedIndex(type);
            return index >= 0 ? index : UnlistedSortIndex;
        }

        // The place in ListedKinds of the type, or of the listed type it derives from, or -1.
        private static int ListedIndex(Type type)
        {
            return Array.FindIndex(ListedKinds, entry => entry.Type.IsAssignableFrom(type));
        }

        // 0 for a listed type itself, which sorts before every other type's 1.
        private static int ListedFirst(Type type)
        {
            return ListedKinds.Any(entry => entry.Type == type) ? 0 : 1;
        }

        private sealed class ListedKind
        {
            public readonly Type Type;
            public readonly string Kind;

            public ListedKind(Type type, string kind)
            {
                Type = type;
                Kind = kind;
            }
        }

        private sealed class DefKind
        {
            public readonly Type Type;
            public readonly Type DatabaseType;
            public readonly string Kind;
            public readonly int SortIndex;

            public DefKind(Type type, Type databaseType, string kind, int sortIndex)
            {
                Type = type;
                DatabaseType = databaseType;
                Kind = kind;
                SortIndex = sortIndex;
            }
        }

        private sealed class DefIndex
        {
            public readonly int Count;
            public readonly Def[] Sorted;
            public readonly Dictionary<string, Def> ByName = new Dictionary<string, Def>(StringComparer.Ordinal);

            public DefIndex(IList defs)
            {
                Count = defs.Count;
                Sorted = defs.OfType<Def>().OrderBy(def => def.defName, StringComparer.Ordinal).ToArray();
                foreach (Def def in Sorted)
                {
                    if (def.defName != null && !ByName.ContainsKey(def.defName))
                    {
                        ByName[def.defName] = def;
                    }
                }
            }
        }
    }
}
