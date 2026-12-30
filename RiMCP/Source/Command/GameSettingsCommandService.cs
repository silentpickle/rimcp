using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using RimWorld;
using RiMCP.Bridge;
using RiMCP.Read;
using RiMCP.Util;
using Verse;

namespace RiMCP.Command
{
    internal static class GameSettingsCommandService
    {
        // The harness puts its own in, so a check never writes the player's options file.
        internal static Action SavePreferences = Prefs.Save;

        public static BridgeResponse SetSettings(BridgeRequest request, RouteMatch route)
        {
            SettingsBody body = ReadBody(request);
            Storyteller storyteller = Current.Game == null ? null : Current.Game.storyteller;
            if ((body.StorytellerDefName != null || body.DifficultyDefName != null) && storyteller == null)
            {
                throw new CommandException(HttpStatus.Conflict, "No colony storyteller is loaded.");
            }

            StorytellerDef storytellerDef = FindStoryteller(body.StorytellerDefName);
            DifficultyDef difficultyDef = FindDifficulty(body.DifficultyDefName);

            CommandContext context = CommandUtil.ContextFor(null);
            object previous = GameSettingsReadService.Snapshot();
            bool storytellerChanged = storytellerDef != null && storyteller.def != storytellerDef;
            bool difficultyChanged = difficultyDef != null && Differs(storyteller, difficultyDef);
            if (difficultyChanged)
            {
                ApplyDifficulty(storyteller, difficultyDef);
            }
            if (storytellerChanged)
            {
                storyteller.def = storytellerDef;
                storyteller.Notify_DefChanged();
            }

            bool preferencesChanged = ApplyPreferences(body);
            if (preferencesChanged)
            {
                SavePreferences();
            }
            LogChanges(storytellerChanged ? storytellerDef : null, difficultyChanged ? difficultyDef : null, preferencesChanged);
            return CommandEnvelope.Ok(context, storytellerChanged || difficultyChanged || preferencesChanged, Dto.Obj(
                Dto.Field("previous", previous),
                Dto.Field("current", GameSettingsReadService.Snapshot())));
        }

        // Null when the body names none; so too for the difficulty.
        private static StorytellerDef FindStoryteller(string defName)
        {
            if (defName == null)
            {
                return null;
            }
            StorytellerDef found = GameSettingsReadService.SelectableStorytellers().FirstOrDefault(def => def.defName == defName);
            if (found == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Unknown or unavailable storytellerDefName. Read get_game_settings for available choices.");
            }
            return found;
        }

        private static DifficultyDef FindDifficulty(string defName)
        {
            if (defName == null)
            {
                return null;
            }
            DifficultyDef found = GameSettingsReadService.DifficultyPresets().FirstOrDefault(def => def.defName == defName);
            if (found == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "Unknown or custom difficultyDefName. Choose a preset from get_game_settings.");
            }
            return found;
        }

        // Anomaly options can differ from the named preset without switching to Custom.
        private static bool Differs(Storyteller storyteller, DifficultyDef preset)
        {
            return storyteller.difficultyDef != preset ||
                storyteller.difficulty == null ||
                storyteller.difficulty.anomalyThreatsInactiveFraction != preset.anomalyThreatsInactiveFraction ||
                storyteller.difficulty.anomalyThreatsActiveFraction != preset.anomalyThreatsActiveFraction ||
                storyteller.difficulty.studyEfficiencyFactor != preset.studyEfficiencyFactor;
        }

        private static void ApplyDifficulty(Storyteller storyteller, DifficultyDef preset)
        {
            if (storyteller.difficulty == null)
            {
                storyteller.difficulty = new Difficulty(preset);
            }
            else
            {
                storyteller.difficulty.CopyFrom(preset);
            }
            storyteller.difficultyDef = preset;
            foreach (ThingDef def in DefDatabase<ThingDef>.AllDefs.Where(def => def.costListForDifficulty != null))
            {
                def.costListForDifficulty.RecacheApplies();
            }
            RecipeDefGenerator.ResetRecipeIngredientsForDifficulty();
        }

        // Null for a storyteller or a difficulty that stayed as it was.
        private static void LogChanges(StorytellerDef storyteller, DifficultyDef difficulty, bool preferences)
        {
            List<string> changes = new List<string>();
            if (storyteller != null)
            {
                changes.Add("storyteller " + storyteller.label);
            }
            if (difficulty != null)
            {
                changes.Add("difficulty " + difficulty.label);
            }
            if (preferences)
            {
                changes.Add("game options");
            }
            if (changes.Count == 0)
            {
                AgentLog.NoChange("The game settings were already so");
                return;
            }
            AgentLog.Done("Changed " + string.Join(", ", changes.ToArray()));
        }

        // Each option the body names is set when it differs from the game's; true when any changed.
        private static bool ApplyPreferences(SettingsBody body)
        {
            bool changed = false;
            changed |= ApplyChange(body.RunInBackground, () => Prefs.RunInBackground, value => Prefs.RunInBackground = value);
            changed |= ApplyChange(body.PauseOnLoad, () => Prefs.PauseOnLoad, value => Prefs.PauseOnLoad = value);
            changed |= ApplyChange(body.AutomaticPauseMode, () => Prefs.AutomaticPauseMode, value => Prefs.AutomaticPauseMode = value);
            changed |= ApplyChange(body.AutosaveIntervalDays, () => Prefs.AutosaveIntervalDays, value => Prefs.AutosaveIntervalDays = value);
            changed |= ApplyChange(body.VolumeMaster, () => Prefs.VolumeMaster, value => Prefs.VolumeMaster = value);
            changed |= ApplyChange(body.VolumeMusic, () => Prefs.VolumeMusic, value => Prefs.VolumeMusic = value);
            return changed;
        }

        private static bool ApplyChange<T>(T? wanted, Func<T> current, Action<T> set) where T : struct
        {
            if (!wanted.HasValue || EqualityComparer<T>.Default.Equals(current(), wanted.Value))
            {
                return false;
            }
            set(wanted.Value);
            return true;
        }

        // How each setting is read into the body, by its JSON name.
        private static readonly Dictionary<string, Action<XElement, SettingsBody>> FieldReaders = new Dictionary<string, Action<XElement, SettingsBody>>(StringComparer.Ordinal)
        {
            { "storytellerDefName", (field, body) => body.StorytellerDefName = ReadString(field) },
            { "difficultyDefName", (field, body) => body.DifficultyDefName = ReadString(field) },
            { "runInBackground", (field, body) => body.RunInBackground = ReadBool(field) },
            { "pauseOnLoad", (field, body) => body.PauseOnLoad = ReadBool(field) },
            { "automaticPauseMode", (field, body) => body.AutomaticPauseMode = ReadPauseMode(field) },
            { "autosaveIntervalDays", (field, body) => body.AutosaveIntervalDays = ReadAutosaveInterval(field) },
            { "volumeMaster", (field, body) => body.VolumeMaster = ReadVolume(field) },
            { "volumeMusic", (field, body) => body.VolumeMusic = ReadVolume(field) },
        };

        private static SettingsBody ReadBody(BridgeRequest request)
        {
            XElement root = ParseJson(request.Body);
            // The router has checked the load; it is no setting.
            List<XElement> fields = root.Elements().Where(field => field.Name.LocalName != RequestEnvelope.ExpectedLoadIdKey).ToList();
            if ((string)root.Attribute("type") != "object" || fields.Count == 0)
            {
                throw new CommandException(HttpStatus.BadRequest, "Provide an object containing at least one supported setting.");
            }

            SettingsBody body = new SettingsBody();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (XElement field in fields)
            {
                string name = field.Name.LocalName;
                if (!seen.Add(name))
                {
                    throw new CommandException(HttpStatus.BadRequest, "Duplicate setting '" + name + "'.");
                }
                Action<XElement, SettingsBody> read;
                if (!FieldReaders.TryGetValue(name, out read))
                {
                    throw new CommandException(HttpStatus.BadRequest, "Unknown setting '" + name + "'.");
                }
                read(field, body);
            }
            return body;
        }

        private static XElement ParseJson(string json)
        {
            try
            {
                using (XmlDictionaryReader reader = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(json ?? ""), XmlDictionaryReaderQuotas.Max))
                {
                    return XElement.Load(reader);
                }
            }
            catch (Exception ex) when (ex is XmlException || ex is ArgumentException || ex is InvalidOperationException)
            {
                throw new CommandException(HttpStatus.BadRequest, "Invalid JSON body.");
            }
        }

        private static AutomaticPauseMode ReadPauseMode(XElement field)
        {
            string mode = ReadString(field);
            string canonicalMode = Enum.GetNames(typeof(AutomaticPauseMode)).FirstOrDefault(value => string.Equals(value, mode, StringComparison.OrdinalIgnoreCase));
            if (canonicalMode == null)
            {
                throw new CommandException(HttpStatus.BadRequest, "automaticPauseMode must be Never, MajorThreat, AnyThreat, or AnyLetter.");
            }
            return (AutomaticPauseMode)Enum.Parse(typeof(AutomaticPauseMode), canonicalMode);
        }

        private static float ReadAutosaveInterval(XElement field)
        {
            double interval = ReadNumber(field);
            if (!GameSettingsReadService.AutosaveIntervals.Any(value => value == interval))
            {
                throw new CommandException(HttpStatus.BadRequest, "autosaveIntervalDays must be " + GameText.AnyOf(GameSettingsReadService.AutosaveIntervals.Select(days => days.ToString(CultureInfo.InvariantCulture)).ToArray()) + ".");
            }
            return (float)interval;
        }

        private static string ReadString(XElement field)
        {
            RequireType(field, "string");
            if (string.IsNullOrWhiteSpace(field.Value))
            {
                throw new CommandException(HttpStatus.BadRequest, field.Name.LocalName + " must not be empty.");
            }
            return field.Value;
        }

        private static bool ReadBool(XElement field)
        {
            RequireType(field, "boolean");
            return field.Value == "true";
        }

        private static double ReadNumber(XElement field)
        {
            RequireType(field, "number");
            double value;
            if (!double.TryParse(field.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value) || double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new CommandException(HttpStatus.BadRequest, field.Name.LocalName + " must be a finite number.");
            }
            return value;
        }

        private static float ReadVolume(XElement field)
        {
            double value = ReadNumber(field);
            if (value < 0 || value > 1)
            {
                throw new CommandException(HttpStatus.BadRequest, field.Name.LocalName + " must be between 0 and 1.");
            }
            return (float)value;
        }

        private static void RequireType(XElement field, string type)
        {
            if ((string)field.Attribute("type") != type || field.HasElements)
            {
                throw new CommandException(HttpStatus.BadRequest, field.Name.LocalName + " must be a JSON " + type + ".");
            }
        }

        private sealed class SettingsBody
        {
            public string StorytellerDefName;
            public string DifficultyDefName;
            public bool? RunInBackground;
            public bool? PauseOnLoad;
            public AutomaticPauseMode? AutomaticPauseMode;
            public float? AutosaveIntervalDays;
            public float? VolumeMaster;
            public float? VolumeMusic;
        }
    }
}
