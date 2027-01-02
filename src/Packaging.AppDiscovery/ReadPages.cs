using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Plugins;

namespace Packaging.AppDiscovery
{
    /// <summary>
    /// Three pages: the file, its columns, and the first apps that come out. Only then are the numbers supplied, so a
    /// column with the names of PCs is seen before anything is kept.
    /// </summary>
    internal sealed class ReadPages
    {
        private const string FileKey = "file";
        private const string NotThere = "(The report doesn't have this)";
        private const string RowIsPc = "(Each row is one PC)";

        private sealed class Column
        {
            public string Key, Title, Hint, Missing;
            public Regex Likely;
        }

        private static readonly Column[] Wanted =
        {
            Make("name", "Name of the app", "", "", "^(display ?name|(software|application|app|product|program)[ _]?"
                + "(name|title)|name|title|software|application|product)$"),
            Make("publisher", "Publisher", "Without it, no package is suggested.", NotThere,
                "publisher|manufacturer|vendor|maker|company"),
            Make("version", "Version", "", NotThere, "version"),
            Make("pcs", "Number of PCs", "", RowIsPc,
                "count|number of|installations|installs|quantity|(devices|computers|machines|pcs)$")
        };

        private readonly Decisions decisions;
        private readonly int fewest;
        private readonly Action<string> log;

        public ReadPages(Decisions decisions, int fewest, Action<string> log)
        {
            this.decisions = decisions;
            this.fewest = fewest;
            this.log = log;
        }

        private static Column Make(string key, string title, string hint, string missing, string likely)
        {
            return new Column
            {
                Key = key, Title = title, Hint = hint, Missing = missing,
                Likely = new Regex(likely, RegexOptions.IgnoreCase)
            };
        }

        public JObject Answer(JObject state, IDictionary<string, string> answers, Action<string> progress)
        {
            if (state == null) { return AskForFile(); }
            if (state[FileKey] == null) { return AskForColumns(answers[FileKey], progress); }
            return state["columns"] == null ? Review(state, answers, progress) : Supply(state, progress);
        }

        private static JObject AskForFile()
        {
            return PluginPages.Show("Read a report of installed apps", "Export a report of the installed software from "
                + "BMC, Intune or another system, as CSV or XML. On the next page you choose its columns. The plugin "
                + "reads only the four that it needs: name, publisher, version and number of PCs.", "_Next",
                new JObject(), new JObject[0], new[]
                {
                    new JObject
                    {
                        ["key"] = FileKey, ["title"] = "The report", ["kind"] = "file", ["required"] = true,
                        ["hint"] = "An Excel file has to be saved as CSV first."
                    }
                });
        }

        private JObject AskForColumns(string path, Action<string> progress)
        {
            if (!FileStore.FileExists(path))
            {
                return PluginPages.Refuse(FileKey, "This file is not there. Choose another one.");
            }
            progress("Looking for the columns");
            string[] columns = ReportFile.Open(path).Columns.Where(name => name.Length > 0).ToArray();
            if (columns.Length > 200 || columns.Any(name => name.Length > 100))
            {
                throw new InvalidDataException("This doesn't look like a report: it has " + columns.Length
                    + " columns, or very long names for them.");
            }
            return PluginPages.Show("Choose the columns", "Which column holds what? Never choose one with the names of "
                + "PCs or people. Every other column is passed over.", "_Next", new JObject { [FileKey] = path },
                new[] { PluginPages.Row("Report", Path.GetFileName(path) + ", from " + ShowTime(path)) },
                Wanted.Select(column =>
                {
                    string[] choices = (column.Missing.Length > 0 ? new[] { column.Missing } : new string[0])
                        .Concat(columns).ToArray();
                    string last = decisions.Get("column:" + column.Key);
                    return new JObject
                    {
                        ["key"] = column.Key, ["title"] = column.Title, ["hint"] = column.Hint, ["kind"] = "choice",
                        ["choices"] = new JArray(choices.Cast<object>().ToArray()),
                        ["value"] = choices.Contains(last) ? last
                            : columns.FirstOrDefault(name => column.Likely.IsMatch(name)) ?? choices[0]
                    };
                }));
        }

        private static string ShowTime(string path)
        {
            return FileStore.GetTime(path).ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        }

        private static JObject Review(JObject state, IDictionary<string, string> answers, Action<string> progress)
        {
            const int shown = 15;
            List<string> chosen = Wanted.Select(column => answers[column.Key]).ToList();
            string twice = Wanted.Select(column => column.Key).FirstOrDefault(key =>
                chosen.Count(name => name == answers[key]) > 1 && answers[key] != NotThere);
            if (twice != null) { return PluginPages.Refuse(twice, "This column is chosen twice."); }
            var path = (string)state[FileKey];
            state["columns"] = new JObject(Wanted.Select(column => new JProperty(column.Key, answers[column.Key])));
            state["time"] = GetStamp(path);
            Inventory found = Count(state, progress, out int skipped);
            if (found.Apps.Count == 0)
            {
                return PluginPages.Refuse("name", "No row has an app with these columns. Choose other ones.");
            }
            return PluginPages.Show("Are these apps?", "These are the most common ones. Go on only if each name is an "
                + "app, and not a PC or a person. Nothing is kept yet.", "_Keep these apps", state,
                new[]
                {
                    PluginPages.Row("Apps found", found.Apps.Count.ToString(CultureInfo.CurrentCulture)),
                    PluginPages.Row("Rows without a name or a number", skipped.ToString(CultureInfo.CurrentCulture))
                }.Concat(found.Apps.Take(shown).Select(app => PluginPages.Row(app.Name, app.Publisher
                    + (app.Publisher.Length > 0 ? ", " : "") + app.Pcs + (app.Pcs == 1 ? " PC, " : " PCs, ")
                    + app.Versions.Count + (app.Versions.Count == 1 ? " version" : " versions")))), new JObject[0]);
        }

        private static string GetStamp(string path)
        {
            return FileStore.GetTime(path).ToUniversalTime().Ticks + " " + FileStore.GetSize(path);
        }

        private static Inventory Count(JObject state, Action<string> progress, out int skipped)
        {
            var path = (string)state[FileKey];
            progress("Counting the apps");
            string[] columns = Wanted.Select(column => (string)state["columns"][column.Key]).ToArray();
            bool countsRows = columns[3] == RowIsPc;
            return Inventory.Count(ReportFile.Open(path).ReadRows(columns.Select(name =>
                name == NotThere || name == RowIsPc ? "" : name).ToArray()), countsRows, FileStore.GetTime(path),
                out skipped);
        }

        private JObject Supply(JObject state, Action<string> progress)
        {
            if (GetStamp((string)state[FileKey]) != (string)state["time"])
            {
                throw new InvalidDataException("The report was changed in the meantime, so the apps that you saw may "
                    + "not be the ones in it.");
            }
            Inventory found = Count(state, progress, out int skipped);
            JObject data = found.Describe(decisions, fewest);
            log("Read " + found.Apps.Count + " apps from " + Path.GetFileName((string)state[FileKey])
                + ", and passed over " + skipped + " rows without a name or a number");
            int open = found.Apps.Count(app => decisions.Find(app) == null);
            string text = found.Apps.Count + " apps are kept, and " + open + " of them are not sorted yet.";
            if (found.LeftOut > 0) { text += " The " + found.LeftOut + " rarest ones didn't fit and are left out."; }
            if (skipped > 0) { text += " " + skipped + " rows had no name or no number."; }
            JObject done = PluginPages.Finish("success", "The report was read", text, open > 0
                ? "Choose Plugins > Sort the installed apps." : "Choose Plugins > Installed apps.");
            done["data"] = data;
            // The next report of the same kind has the same columns.
            done["choices"] = new JObject(Wanted.Select(column =>
                new JProperty("column:" + column.Key, (string)state["columns"][column.Key])));
            return done;
        }
    }
}
