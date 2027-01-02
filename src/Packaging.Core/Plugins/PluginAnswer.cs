using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Packages;

namespace Packaging.Plugins
{
    public enum PluginAnswerKind
    {
        /// <summary>A line to show while it works. The only answer that isn't the last one.</summary>
        Progress,
        /// <summary>A page to show. The plugin gets what was entered on it.</summary>
        Page,
        /// <summary>What is wrong with the entries on the page that is open.</summary>
        Problems,
        /// <summary>It is finished.</summary>
        Done
    }

    /// <summary>What a plugin wants to keep with one published version.</summary>
    public sealed class PluginSave
    {
        internal PluginSave(string type, string name, string id, IReadOnlyDictionary<string, string> values)
        {
            Type = type;
            Name = name;
            Id = id;
            Values = values;
        }

        public string Type { get; }
        public string Name { get; }
        /// <summary>The version, by the name of its folder.</summary>
        public string Id { get; }
        /// <summary>An empty value removes what was kept.</summary>
        public IReadOnlyDictionary<string, string> Values { get; }
    }

    /// <summary>One line that a plugin wrote.</summary>
    public sealed class PluginAnswer
    {
        internal const int MostValues = 20;
        internal const int LongestValue = 1000;
        private const int LongText = 4000;

        private PluginAnswer() { }

        public PluginAnswerKind Kind { get; private set; }
        public string Text { get; private set; } = "";

        /// <summary>A page's title, or the heading of the result.</summary>
        public string Title { get; private set; } = "";
        /// <summary>The page's button.</summary>
        public string Button { get; private set; } = "";
        public IReadOnlyList<PluginField> Fields { get; private set; } = new PluginField[0];
        /// <summary>Names and values that the page only shows.</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Rows { get; private set; } =
            new KeyValuePair<string, string>[0];
        /// <summary>Large numbers on top of the page.</summary>
        public IReadOnlyList<PluginNumber> Numbers { get; private set; } = new PluginNumber[0];
        /// <summary>Charts between the numbers and the table.</summary>
        public IReadOnlyList<PluginChart> Charts { get; private set; } = new PluginChart[0];
        /// <summary>Null for a page without a table.</summary>
        public PluginTable Table { get; private set; }
        /// <summary>True for a page that only shows something, so there is nothing to go on with.</summary>
        public bool IsLast => Kind == PluginAnswerKind.Done || Table != null && Button.Length == 0 && Fields.Count == 0;
        /// <summary>Whatever the plugin wants to have back with the next question.</summary>
        internal JToken State { get; private set; }

        /// <summary>For each field, what is wrong with it.</summary>
        public IReadOnlyDictionary<string, string> Problems { get; private set; } = new Dictionary<string, string>();

        /// <summary>success, warning, error or info.</summary>
        public string Result { get; internal set; } = "";
        /// <summary>Whether part of what was asked for wasn't done. A warning alone can also be about something else.</summary>
        public bool IsPartly { get; private set; }
        public string Next { get; private set; } = "";
        /// <summary>A folder that the person may want to open.</summary>
        public string Folder { get; private set; } = "";
        /// <summary>
        /// The name that the folder could get in Intake. The person decides, and the tool copies it. Empty when the
        /// folder is not meant for Intake.
        /// </summary>
        public string IntakeName { get; private set; } = "";
        /// <summary>
        /// A file with the choices of a new package, as Export choices makes it. The person gives it an installer and
        /// looks it over. Empty when there is none.
        /// </summary>
        public string NewPackage { get; private set; } = "";
        /// <summary>Numbers for other plugins. Null when it has none.</summary>
        internal PluginRows Data { get; private set; }
        internal IReadOnlyList<PluginSave> Saves { get; private set; } = new PluginSave[0];

        /// <summary>What to keep for everybody who uses the Packages folder. An empty value removes one.</summary>
        internal IReadOnlyDictionary<string, string> Choices { get; private set; } = new Dictionary<string, string>();

        internal static PluginAnswer Read(string line, string plugin)
        {
            string place = "The answer of " + plugin;
            JObject data = PluginJson.Parse(line, place);
            switch ((data["type"] as JValue)?.Value as string)
            {
                case "progress": return ReadProgress(PluginJson.Read(data, place, "type", "text"));
                case "page":
                    return ReadPage(PluginJson.Read(data, place, "type", "title", "intro", "button", "fields", "rows",
                        "numbers", "charts", "table", "state"), place);
                case "problems": return ReadProblems(PluginJson.Read(data, place, "type", "text", "problems"), place);
                case "done":
                    return ReadDone(PluginJson.Read(data, place, "type", "result", "heading", "text", "next", "folder",
                        "intake", "newPackage", "save", "choices", "data", "partly"), place);
                default: throw PluginJson.Refuse(place + " needs a type: progress, page, problems or done");
            }
        }

        private static PluginAnswer ReadProgress(PluginJson json)
        {
            return new PluginAnswer { Kind = PluginAnswerKind.Progress, Text = json.GetText("text", 200) };
        }

        private static PluginAnswer ReadPage(PluginJson json, string place)
        {
            const int mostRows = 1000;
            const int mostNumbers = 8;
            JToken table = json["table"];
            if (table != null && !(table is JObject)) { throw PluginJson.Refuse(place + ": table must be an object"); }
            var page = new PluginAnswer
            {
                Kind = PluginAnswerKind.Page,
                Title = json.GetText("title", 100, isRequired: true),
                Text = json.GetText("intro", LongText),
                Button = json.GetText("button", 40),
                Fields = PluginField.ReadAll(json, "fields", place, isSetting: false),
                Rows = json.GetObjects("rows", row => ReadRow(row, place)),
                Numbers = json.GetObjects("numbers", number => PluginNumber.Read(number, place)),
                Charts = json.GetObjects("charts", chart => PluginChart.Read(chart, place)),
                Table = table == null ? null : PluginTable.Read((JObject)table, place),
                State = json["state"]
            };
            if (page.Numbers.Count > mostNumbers)
            {
                throw PluginJson.Refuse(place + " has more than " + mostNumbers + " numbers");
            }
            if (page.Charts.Count > PluginChart.MostCharts)
            {
                throw PluginJson.Refuse(place + " has more than " + PluginChart.MostCharts + " charts");
            }
            if (page.Rows.Count > mostRows) { throw PluginJson.Refuse(place + " has more than " + mostRows + " rows"); }
            return page;
        }

        private static KeyValuePair<string, string> ReadRow(JObject data, string place)
        {
            PluginJson row = PluginJson.Read(data, "A row in " + place, "name", "value");
            return new KeyValuePair<string, string>(row.GetText("name", 200), row.GetText("value", LongText));
        }

        private static PluginAnswer ReadProblems(PluginJson json, string place)
        {
            var problems = new PluginAnswer
            {
                Kind = PluginAnswerKind.Problems, Text = json.GetText("text", LongText),
                Problems = json.GetValues("problems", 40, 500)
            };
            if (problems.Text.Length > 0 || problems.Problems.Any(pair => pair.Value.Length > 0)) { return problems; }
            throw PluginJson.Refuse(place + " says that something is wrong, but not what");
        }

        private static PluginAnswer ReadDone(PluginJson json, string place)
        {
            string folder = json.GetText("folder", 1000);
            string intake = json.GetText("intake", 100);
            string newPackage = json.GetText("newPackage", 1000);
            JToken data = json["data"];
            if (data != null && !(data is JObject)) { throw PluginJson.Refuse(place + ": data must be an object"); }
            if (intake.Length > 0 && folder.Length == 0)
            {
                throw PluginJson.Refuse(place + " has something for Intake, but doesn't say in which folder");
            }
            if (intake.Length > 0 && newPackage.Length > 0)
            {
                throw PluginJson.Refuse(place + " can have something for Intake or a new package, but not both");
            }
            return new PluginAnswer
            {
                Kind = PluginAnswerKind.Done,
                Result = json.GetChoice("result", "success", "warning", "error", "info"),
                IsPartly = json.GetFlag("partly"),
                Title = json.GetText("heading", 200, isRequired: true),
                Text = json.GetText("text", LongText),
                Next = json.GetText("next", 500),
                Folder = folder, IntakeName = intake, NewPackage = newPackage,
                Data = data == null ? null : PluginRows.Read((JObject)data, place),
                Choices = json.GetValues("choices", PluginChoices.MostAtOnce, LongestValue),
                Saves = json.GetObjects("save", save => ReadSave(save, place))
            };
        }

        private static PluginSave ReadSave(JObject data, string place)
        {
            PluginJson save = PluginJson.Read(data, "What to save in " + place, "type", "name", "id", "values");
            IReadOnlyDictionary<string, string> values = save.GetValues("values", MostValues, LongestValue);
            string wrong = values.Keys.FirstOrDefault(key => !PluginField.IsKey(key));
            if (wrong != null) { throw PluginJson.Refuse(place + " can't save a value with the name " + wrong); }
            return new PluginSave(save.GetText("type", 40, true), save.GetText("name", 200, true),
                save.GetText("id", 200, true), values);
        }

        /// <summary>Tells about something that the plugin itself could not know.</summary>
        internal void AddWarning(string text)
        {
            if (Result != "error") { Result = "warning"; }
            IsPartly = true;
            Text = (Text + "\n\n" + text).Trim();
        }
    }
}
