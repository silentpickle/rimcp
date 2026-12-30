#nullable disable
using System.Collections.Generic;

namespace RiMCP.Shared
{
    internal static partial class ToolManifest
    {
        private static Dictionary<string, object> ExpectedRevision()
        {
            return J(F("type", "integer"), F("minimum", 0), F("description", "get_setup's revision; refused if the setup changed since."));
        }

        private static Dictionary<string, object> RevisionInput(bool operation = false)
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["expectedRevision"] = ExpectedRevision();
            if (operation)
            {
                props["requestId"] = RequestIdProperty();
                props["waitSeconds"] = OperationWaitSeconds();
            }
            return ObjectSchema(props, "expectedRevision");
        }

        private static Dictionary<string, object> StartSetupInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["scenario"] = Str("Scenario name, as list_scenarios shows it, such as Crashlanded.");
            props["category"] = Str("The scenario's category from list_scenarios, such as FromDef for a built-in one or CustomLocal for the player's own. Needed only when two share a name.");
            props["saveFirst"] = SaveName("When a colony is loaded: save it under this name first. Give this or discardUnsaved.");
            props["discardUnsaved"] = Bool("When a colony is loaded: drop any unsaved changes. Give this or saveFirst.");
            props["overwrite"] = Bool("Let saveFirst replace an existing save with that name.");
            props["requestId"] = RequestIdProperty();
            props["waitSeconds"] = OperationWaitSeconds();
            return ObjectSchema(props, "scenario");
        }

        private static Dictionary<string, object> StorytellerSetupInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["storyteller"] = Str("StorytellerDef name, such as Cassandra, Phoebe, or Randy.");
            props["difficulty"] = Str("DifficultyDef name: a preset, such as Peaceful, Easy, Medium, Rough, Hard, or Extreme, or the custom difficulty.");
            props["custom"] = J(
                F("type", "object"),
                F("description", "With the custom difficulty: the panel's settings."),
                F("properties", J(
                    F("base", Str("A preset to start from, as the panel's Reset menu does.")),
                    F("settings", J(
                        F("type", "array"),
                        F("maxItems", 80),
                        F("items", J(
                            F("type", "object"),
                            F("properties", J(
                                F("setting", Str("The setting's name, as get_setup lists it, such as threatScale or allowMortars.")),
                                F("value", J(F("type", "number"), F("description", "A slider's value, in its range and steps."))),
                                F("enabled", Bool("A checkbox, as the panel shows it.")))),
                            F("required", A("setting")),
                            F("additionalProperties", false))))))),
                F("additionalProperties", false));
            props["commitmentMode"] = Bool("true for commitment mode (one save, kept as you play), false to save and reload any time.");
            props["expectedRevision"] = ExpectedRevision();
            return ObjectSchema(props, "storyteller", "difficulty", "commitmentMode", "expectedRevision");
        }

        private static Dictionary<string, object> WorldSetupInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["seed"] = Str("World seed.");
            props["coverage"] = J(F("type", "integer"), F("enum", WorldShape.Coverages), F("description", "Percent of the planet to generate. 5 is a small, quick world with few settlements."));
            props["rainfall"] = Str("Overall rainfall, as get_setup lists the options, such as Normal.");
            props["temperature"] = Str("Overall temperature, as get_setup lists the options, such as Normal.");
            props["population"] = Str("Overall population, as get_setup lists the options, such as Normal.");
            props["landmarkDensity"] = Str("Landmark density (Odyssey), as get_setup lists the options.");
            props["pollution"] = J(F("type", "number"), F("minimum", 0), F("maximum", 100), F("description", "Percent of the world polluted (Biotech)."));
            props["expectedRevision"] = ExpectedRevision();
            props["requestId"] = RequestIdProperty();
            props["waitSeconds"] = OperationWaitSeconds();
            return ObjectSchema(props, "expectedRevision");
        }

        private static Dictionary<string, object> SiteSearchInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["biomes"] = StrArray("BiomeDef names to accept, such as TemperateForest or AridShrubland.");
            props["hilliness"] = StrArray("Hilliness to accept: Flat, SmallHills, LargeHills, or Mountainous.");
            props["river"] = Bool("true for tiles with a river, false for tiles without.");
            props["road"] = Bool("true for tiles with a road, false for tiles without.");
            props["coastal"] = Bool("true for coastal tiles, false for inland ones.");
            props["minTemperature"] = J(F("type", "number"), F("description", "Lowest yearly average temperature, in C."));
            props["maxTemperature"] = J(F("type", "number"), F("description", "Highest yearly average temperature, in C."));
            props["minRainfall"] = J(F("type", "number"), F("minimum", 0), F("description", "Least rainfall, in mm a year."));
            props["maxRainfall"] = J(F("type", "number"), F("minimum", 0), F("description", "Most rainfall, in mm a year."));
            props["minGrowingDays"] = Int("Shortest growing period, in days of the 60-day year (60 is year-round).", 0, 60);
            props["minSettlementDistance"] = J(F("type", "number"), F("minimum", 0), F("description", "Least distance, in world tiles, to the nearest counted settlement."));
            props["maxSettlementDistance"] = J(F("type", "number"), F("minimum", 0), F("description", "Most distance, in world tiles, to the nearest counted settlement; a site needs one within it."));
            props["settlementRelations"] = StrArray("Which settlements count for the distances, by their faction's relation to the player: Ally, Neutral, or Hostile. All, when left out.");
            props["avoidEncroaching"] = Bool("Leave out tiles near enough to a settlement that its faction would lose goodwill, as the game warns.");
            props["limit"] = Int("Most sites to return. Defaults to 10.", 1, 50);
            props["requestId"] = RequestIdProperty();
            props["waitSeconds"] = OperationWaitSeconds();
            return ObjectSchema(props);
        }

        private static Dictionary<string, object> SiteSetupInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["tileId"] = J(F("type", "integer"), F("minimum", 0), F("description", "Surface tile id, as find_starting_sites gives it."));
            props["mapSize"] = J(F("type", "integer"), F("enum", A(200, 225, 250, 275, 300, 325)), F("description", "Map size in cells along each side. Defaults to the screen's choice."));
            props["startingSeason"] = Str("Starting season: Spring, Summer, Fall, Winter, or Undefined for the game's choice.");
            props["expectedRevision"] = ExpectedRevision();
            props["requestId"] = RequestIdProperty();
            props["waitSeconds"] = OperationWaitSeconds();
            return ObjectSchema(props, "tileId", "expectedRevision");
        }

        private static Dictionary<string, object> IdeoligionSetupInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["mode"] = EnumString("classic plays without ideoligion mechanics; preset starts from a preset; saved loads a saved ideoligion; customFixed and customFluid create one from structure and memes.", "classic", "preset", "saved", "customFixed", "customFluid");
            props["preset"] = Str("With mode preset: the IdeoPresetDef name, as get_setup lists them.");
            props["structure"] = Str("With mode preset: a structure MemeDef name, as get_setup lists them; defaults to the preset's own, or a random one. With a custom mode: the structure meme, required.");
            props["memes"] = StrArray("With a custom mode: the normal MemeDef names, 1 to 4 (exactly 1 for customFluid).");
            props["file"] = Str("With mode saved: the saved ideoligion's file name, as get_setup lists them.");
            props["requestId"] = RequestIdProperty();
            props["waitSeconds"] = OperationWaitSeconds();
            props["expectedRevision"] = ExpectedRevision();
            return ObjectSchema(props, "mode", "expectedRevision");
        }

        private static Dictionary<string, object> EditIdeoligionInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["randomize"] = EnumString("Randomize all, or only the precepts, as the screen's buttons do; applied first.", "all", "precepts");
            props["structure"] = Str("The structure MemeDef name.");
            props["memes"] = StrArray("The normal MemeDef names, replacing the current ones: 1 to 4, or exactly 1 on a new fluid ideoligion.");
            props["culture"] = Str("CultureDef name, as get_setup lists them.");
            props["styles"] = StrArray("Up to three StyleCategoryDef names, the most dominant first, as get_setup lists them.");
            props["precepts"] = J(
                F("type", "array"),
                F("maxItems", IdeoligionEditShape.MaxPreceptEdits),
                F("description", "Precept edits, in order. Each does one thing."),
                F("items", J(
                    F("type", "object"),
                    F("properties", J(
                        F("add", J(
                            F("type", "object"),
                            F("description", "Add an option an Add button offers, as get_setup with include preceptOptions lists it."),
                            F("properties", J(
                                F("precept", Str("PreceptDef name.")),
                                F("pattern", Str("RitualPatternDef name, for a ritual listed with one.")),
                                F("thing", Str("ThingDef name, for a building, apparel, or other thing choice.")),
                                F("weapons", Str("WeaponClassPairDef name, for noble and despised weapons.")),
                                F("xenotype", Str("XenotypeDef name, for a preferred xenotype.")))),
                            F("required", A("precept")),
                            F("additionalProperties", false))),
                        F("id", J(F("type", "integer"), F("description", "An existing precept's id, from get_setup."))),
                        F("replaceWith", Str("With id: another PreceptDef for the precept's issue, from its replaceWith.")),
                        F("regenerate", Bool("With id: regenerate it, where its box offers that.")),
                        F("rename", Str("With id: a new name, up to 32 letters, digits, spaces, apostrophes, and hyphens.")),
                        F("remove", Bool("With id: remove it, where its box offers that.")))),
                    F("additionalProperties", false))));
            props["name"] = Str("The ideoligion's name, up to 40 letters, digits, spaces, apostrophes, and hyphens.");
            props["adjective"] = Str("Its adjective, likewise.");
            props["memberName"] = Str("What a member is called, likewise.");
            props["done"] = Bool("After the edits, go on to the next screen, as Next does.");
            props["expectedRevision"] = ExpectedRevision();
            return ObjectSchema(props, "expectedRevision");
        }

        private static Dictionary<string, object> PawnsSetupInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["order"] = J(F("type", "array"), F("items", J(F("type", "integer"), F("minimum", 0))), F("maxItems", 50), F("description", "Every slot, once, in the new order, as get_setup's roster numbers them."));
            props["preferences"] = J(
                F("type", "array"),
                F("maxItems", 20),
                F("description", "Generation preferences per slot (Biotech). Changing one rerolls the colonist, except xenotype anyNonArchite."),
                F("items", J(
                    F("type", "object"),
                    F("properties", J(
                        F("slot", Int("Colonist slot, in the order after order.", 0, 50)),
                        F("stage", EnumString("Age stage.", "Adult", "Child", "Baby")),
                        F("xenotype", Str("XenotypeDef name, or anyNonArchite.")))),
                    F("required", A("slot")),
                    F("additionalProperties", false))));
            props["rerolls"] = J(
                F("type", "array"),
                F("maxItems", 20),
                F("description", "Colonists to reroll until they meet the criteria, in order."),
                F("items", J(
                    F("type", "object"),
                    F("properties", J(
                        F("slot", Int("Colonist slot, 0 first, as get_setup's roster shows it.", 0, 50)),
                        F("skills", J(
                            F("type", "array"),
                            F("maxItems", 12),
                            F("description", "Minimum skills."),
                            F("items", J(
                                F("type", "object"),
                                F("properties", J(
                                    F("skill", Str("SkillDef name, such as Shooting, Melee, Construction, Mining, Cooking, Plants, Animals, Crafting, Artistic, Medicine, Social, or Intellectual.")),
                                    F("min", Int("Lowest level.", 0, 20)),
                                    F("passion", EnumString("Least passion. Defaults to none.", "None", "Minor", "Major")))),
                                F("required", A("skill", "min")),
                                F("additionalProperties", false))))),
                        F("traits", StrArray("TraitDef names the colonist must have, such as Industriousness or Tough.")),
                        F("excludeTraits", StrArray("TraitDef names the colonist must not have, such as Pyromaniac.")),
                        F("canDo", StrArray("WorkTypeDef names the colonist must be able to do, such as Doctor, Hunting, or Firefighter.")),
                        F("xenotypes", StrArray("XenotypeDef names the colonist may be (Biotech), such as Baseliner or Hussar.")),
                        F("minAge", Int("Youngest biological age.", 0, 200)),
                        F("maxAge", Int("Oldest biological age.", 0, 200)),
                        F("maxAttempts", Int("Most rerolls for this slot. Defaults to 100.", 1, 500)))),
                    F("required", A("slot")),
                    F("additionalProperties", false))));
            props["names"] = J(
                F("type", "array"),
                F("maxItems", 20),
                F("description", "Names to give colonists, after any rerolls."),
                F("items", J(
                    F("type", "object"),
                    F("properties", J(
                        F("slot", Int("Colonist slot, 0 first.", 0, 50)),
                        F("first", Str("First name.")),
                        F("nick", Str("Nickname, shown in game. Defaults to the first name.")),
                        F("last", Str("Last name.")))),
                    F("required", A("slot", "first", "last")),
                    F("additionalProperties", false))));
            props["expectedRevision"] = ExpectedRevision();
            props["requestId"] = RequestIdProperty();
            props["waitSeconds"] = OperationWaitSeconds();
            return ObjectSchema(props, "expectedRevision");
        }

        private static Dictionary<string, object> AnswerInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["operationId"] = Str("The operation waiting for an answer.");
            props["confirmationId"] = Str("The confirmationId get_operation shows for the question.");
            props["accept"] = Bool("true to go ahead, as the game's confirm button; false to go back.");
            return ObjectSchema(props, "operationId", "confirmationId", "accept");
        }

        private static Dictionary<string, object> SaveName(string description)
        {
            return J(F("type", "string"), F("maxLength", SaveShape.MaxNameLength), F("description", description));
        }

        private static Dictionary<string, object> SaveGameInput()
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            props["name"] = SaveName("Save name: the file name without .rws, as list_saves shows it.");
            props["overwrite"] = Bool("Replace an existing save with this name.");
            props["requestId"] = J(F("type", "string"), F("maxLength", RequestIdShape.MaxLength), F("description", "Optional id for safe retries."));
            props["waitSeconds"] = OperationWaitSeconds();
            return ObjectSchema(props, "name");
        }

        private static Dictionary<string, object> ReplaceInput(bool load)
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            if (load)
            {
                props["name"] = Str("The save to load, as list_saves shows it.");
            }
            props["saveFirst"] = SaveName("Save the loaded colony under this name first. Give this or discardUnsaved when a colony is loaded.");
            props["discardUnsaved"] = Bool("Drop any unsaved changes to the loaded colony. Give this or saveFirst when a colony is loaded.");
            props["overwrite"] = Bool("Let saveFirst replace an existing save with that name.");
            props["requestId"] = J(F("type", "string"), F("maxLength", RequestIdShape.MaxLength), F("description", "Optional id for safe retries."));
            props["waitSeconds"] = OperationWaitSeconds();
            return load ? ObjectSchema(props, "name") : ObjectSchema(props);
        }
    }
}
