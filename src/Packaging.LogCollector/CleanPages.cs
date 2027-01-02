using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Plugins;

namespace Packaging.LogCollector
{
    /// <summary>Deletes old results from the shared folder, after showing how many.</summary>
    internal sealed class CleanPages
    {
        private const int UsualDays = 90;
        private const int FewestDays = 30;

        private readonly string path;
        private readonly DateTime now;
        private readonly Action<string> log;
        private readonly Action<string, string> delete;

        /// <param name="path">The shared folder.</param>
        /// <param name="now">The time that the days count from.</param>
        /// <param name="log">Gets a line for each collection.</param>
        /// <param name="delete">Only a test gives another one.</param>
        public CleanPages(string path, DateTime now, Action<string> log, Action<string, string> delete = null)
        {
            this.delete = delete ?? SharedFolder.Delete;
            this.path = path;
            this.now = now;
            this.log = log;
        }

        public JObject Answer(JObject state, IDictionary<string, string> answers, Action<string> progress)
        {
            if (!FileStore.FolderExists(path))
            {
                throw new DirectoryNotFoundException("The shared folder " + path + " can't be reached.");
            }
            return state == null ? Ask() : state["before"] == null ? Review(answers) : Delete(state, progress);
        }

        private static JObject Ask()
        {
            return PluginPages.Show("Delete old package results", "Results say which PC had which problem, so they "
                + "should not stay longer than somebody needs them.", "_Next", new JObject(), new JObject[0], new[]
                {
                    new JObject
                    {
                        ["key"] = "days", ["title"] = "Keep the last so many days", ["kind"] = "number",
                        ["value"] = UsualDays.ToString(CultureInfo.InvariantCulture), ["required"] = true,
                        ["hint"] = "At least " + FewestDays
                    }
                });
        }

        private JObject Review(IDictionary<string, string> answers)
        {
            if (!int.TryParse(answers["days"], out int days) || days < FewestDays || days > 3650)
            {
                return PluginPages.Refuse("days", "Enter " + FewestDays + " to 3650.");
            }
            DateTime before = now.ToLocalTime().Date.AddDays(-days);
            IReadOnlyList<string> old = SharedFolder.ListOlder(path, before);
            if (old.Count == 0)
            {
                return PluginPages.Finish("info", "There is nothing to delete", "No result is older than " + days
                    + " days.", "");
            }
            return PluginPages.Show("Delete these?", "This can't be undone.", "_Delete " + old.Count, new JObject
            {
                ["before"] = before.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            }, new[]
            {
                PluginPages.Row("Shared folder", path),
                PluginPages.Row("To delete", old.Count + " collections of " + old.Select(name => name.Split('\\')[0])
                    .Distinct().Count() + " PCs, all from before " + before.ToString("d", CultureInfo.CurrentCulture)),
                PluginPages.Row("Oldest", old.Select(name => name.Split('\\')[1]).Min())
            }, new JObject[0]);
        }

        private JObject Delete(JObject state, Action<string> progress)
        {
            DateTime before = DateTime.ParseExact((string)state["before"], "yyyy-MM-dd", CultureInfo.InvariantCulture);
            IReadOnlyList<string> old = SharedFolder.ListOlder(path, before);
            int failed = 0;
            int denied = 0;
            for (int index = 0; index < old.Count; index++)
            {
                if (index % 50 == 0) { progress("Deleted " + index + " of " + old.Count); }
                try
                {
                    delete(path, old[index]);
                    log("Deleted " + old[index] + " in " + path);
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException
                    || error is InvalidDataException)
                {
                    failed++;
                    if (error is UnauthorizedAccessException) { denied++; }
                    log("Warning: " + old[index] + " was not deleted: " + error.Message);
                }
            }
            string done = old.Count - failed + " of " + old.Count + " collections were deleted.";
            if (failed == 0) { return PluginPages.Finish("success", "Old results are deleted", done, ""); }
            string reason = denied == 0 ? "" : " Windows did not let you delete " + (denied == old.Count ? "any"
                : denied.ToString(CultureInfo.InvariantCulture)) + " of them.";
            JObject answer = PluginPages.Finish(failed == old.Count ? "error" : "warning", failed
                + " could not be deleted", done + reason + " The log has the reason for each one that stayed.",
                denied == 0 ? "Read the log, then try again." : "Ask who looks after the shared folder whether you may "
                + "delete there.");
            answer["partly"] = true;
            return answer;
        }
    }
}
