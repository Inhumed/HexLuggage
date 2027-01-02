using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using Packaging.Delivery;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Plugins
{
    /// <summary>
    /// One action of a plugin, from the first question to the last answer. The window and the command line both use it.
    /// The plugin gets facts to read, and only this class changes a record.
    /// </summary>
    public sealed class PluginRun
    {
        private readonly PackagesFolder packages;
        private readonly Plugin plugin;
        private readonly PluginAction action;
        private readonly IReadOnlyList<CatalogEntry> chosen;
        private readonly IReadOnlyDictionary<string, string> settings;
        private readonly PluginProcess process;
        private readonly PluginDataStore data;
        private readonly Action<string, string> log;
        private readonly string ownFolder;
        private readonly string theme;
        private readonly DeploymentSystems systems;
        private int step;

        /// <param name="packages">The Packages folder.</param>
        /// <param name="own">This person's settings.</param>
        /// <param name="plugin">The plugin, just checked by PluginStore.Open.</param>
        /// <param name="action">What to do.</param>
        /// <param name="chosen">What it works on. See ListChosen.</param>
        /// <param name="guard">Tells whether this program runs as administrator.</param>
        /// <param name="log">Gets the level and the text of what the plugin writes, and how each step ended.</param>
        public PluginRun(PackagesFolder packages, UserSettings own, Plugin plugin, PluginAction action,
            IReadOnlyList<CatalogEntry> chosen, FolderGuard guard, Action<string, string> log)
        {
            if (guard.IsAdministrator)
            {
                // It would get the same rights over the whole PC.
                throw new PackageException("Plugins don't run while this tool has administrator rights. Start it "
                    + "without them.");
            }
            this.packages = packages;
            this.plugin = plugin;
            this.action = action;
            this.chosen = action.TakesAll || action.TakesSelection ? chosen : new CatalogEntry[0];
            settings = new PluginSettings(packages, own).Read(plugin);
            process = new PluginProcess(plugin, log);
            data = own.PluginData;
            ownFolder = plugin.Manifest.KeepsFiles ? own.GetPluginFolder(plugin) : "";
            theme = own.GetTheme();
            systems = DeploymentSystems.Read(own);
            this.log = log;
        }

        /// <summary>The page that is open. Null before the first one.</summary>
        public PluginAnswer Page { get; private set; }

        /// <summary>A sentence for after Stop, when a window may still be open. Empty when none can be.</summary>
        public string LeftWindow => process.WasCutOff
            ? " It did not close in time, so a window of Windows, such as the one for a sign-in, may still be open. "
                + "Close it by hand." : "";

        /// <summary>What an action works on: every version of every package, or what was selected.</summary>
        /// <param name="packages">The Packages folder.</param>
        /// <param name="action">What to do.</param>
        /// <param name="selected">The packages that are selected.</param>
        /// <param name="systems">The deployment systems that this person uses. Null for all. See Catalog.List.</param>
        public static IReadOnlyList<CatalogEntry> ListChosen(PackagesFolder packages, PluginAction action,
            IReadOnlyList<SavedPackage> selected, DeploymentSystems systems = null)
        {
            if (!action.TakesAll && !action.TakesSelection) { return new CatalogEntry[0]; }
            // Read again also for a selection, because the list on the screen can be old.
            IReadOnlyList<CatalogEntry> all = Catalog.List(packages, withPast: true, systems: systems);
            if (action.TakesAll) { return all; }
            List<CatalogEntry> found = all.Where(entry => selected.Any(package => package.Type == entry.Package.Type
                && package.Name == entry.Package.Name && package.Published?.Id == entry.Package.Published?.Id))
                .ToList();
            if (found.Count == selected.Count) { return found; }
            throw new PackageException("A selected package is not there any more. Refresh the list and try again.");
        }

        /// <summary>Checks the entries on the open page without asking the plugin.</summary>
        public IReadOnlyDictionary<string, string> FindProblems(IReadOnlyDictionary<string, string> answers)
        {
            return Page.Fields.Select(field => new KeyValuePair<string, string>(field.Key,
                field.GetProblem(answers.TryGetValue(field.Key, out string value) ? value : "")))
                .Where(pair => pair.Value.Length > 0).ToDictionary(pair => pair.Key, pair => pair.Value);
        }

        /// <summary>Asks the plugin to go on. Saves what it wants to keep when it is done.</summary>
        /// <param name="answers">What was entered on the open page. Empty the first time.</param>
        /// <param name="progress">Gets a line to show while it works. Runs on another thread.</param>
        /// <param name="stop">Ends the plugin.</param>
        public PluginAnswer Continue(IReadOnlyDictionary<string, string> answers, Action<string> progress,
            CancellationToken stop)
        {
            step++;
            string work = plugin.Id + " " + plugin.Manifest.Version + ", " + action.Id + ", step " + step + ": ";
            DateTime start = DateTime.UtcNow;
            string GetTime() => (DateTime.UtcNow - start).TotalSeconds.ToString("0.0",
                System.Globalization.CultureInfo.InvariantCulture) + " seconds";
            log("Info", work + "started");
            PluginAnswer answer;
            try { answer = process.Ask(CreateQuestion(answers), progress, stop); }
            catch (Exception error)
            {
                bool isStopped = error is OperationCanceledException;
                log(isStopped ? "Warning" : "Error", work + (isStopped ? "stopped" : "ended without a usable "
                    + "answer") + " after " + GetTime());
                throw;
            }
            // Not its text, because what a plugin answers does not belong in a log.
            log(answer.Result == "error" ? "Error" : answer.Result == "warning" ? "Warning" : "Info", work
                + "ended with " + (answer.Kind == PluginAnswerKind.Done ? answer.Result
                    : answer.Kind.ToString().ToLowerInvariant()) + " after " + GetTime());
            if (answer.Kind == PluginAnswerKind.Problems && Page == null)
            {
                throw new PackageException(plugin.Name + " says that an entry is wrong, but there is no page yet. "
                    + answer.Text);
            }
            if (answer.Kind == PluginAnswerKind.Page) { Page = answer; }
            if (answer.Kind == PluginAnswerKind.Done) { Finish(answer); }
            return answer;
        }

        private JObject CreateQuestion(IReadOnlyDictionary<string, string> answers)
        {
            var question = new JObject
            {
                ["protocol"] = 1,
                ["toolVersion"] = ToolInfo.Version.ToString(),
                ["action"] = action.Id,
                ["step"] = step,
                ["answers"] = ToJson(answers),
                ["state"] = Page?.State?.DeepClone(),
                ["settings"] = ToJson(settings),
                // For a plugin that opens a window of its own.
                ["theme"] = theme,
                ["hiddenSystems"] = new JArray(DeploymentSystems.BuiltIn.Where(name => !systems.Uses(name))
                    .Cast<object>().ToArray()),
                ["packagesFolder"] = packages.Path,
                ["packages"] = new JArray(chosen.Select(Describe).Cast<object>().ToArray())
            };
            // Only for a plugin that says so, because the administrator saw that before approving it.
            if (plugin.Manifest.Reads.Count > 0)
            {
                question["data"] = data.Describe(packages, plugin.Manifest.Reads, text => log("Warning", text));
            }
            if (plugin.Manifest.SharesChoices)
            {
                question["choices"] = new PluginChoices(packages, plugin.Id).Read();
            }
            if (ownFolder.Length > 0)
            {
                FileStore.CreateFolder(ownFolder);
                question["ownFolder"] = ownFolder;
            }
            return question;
        }

        private static JObject ToJson(IEnumerable<KeyValuePair<string, string>> values)
        {
            var json = new JObject();
            foreach (KeyValuePair<string, string> pair in values) { json[pair.Key] = pair.Value; }
            return json;
        }

        /// <summary>What a plugin gets to know about a package. Never a hidden value.</summary>
        private JObject Describe(CatalogEntry entry)
        {
            SavedPackage package = entry.Package;
            PublishedVersion published = package.Published;
            string current = FileStore.Combine(packages.GetBuilt(package.Type, package.Name), "Current");
            return new JObject
            {
                ["type"] = package.Type, ["name"] = package.Name, ["app"] = package.AppName,
                ["version"] = package.AppVersion,
                // Empty for a build that nobody published.
                ["id"] = published?.Id ?? "",
                ["status"] = entry.Status, ["isLive"] = published?.IsLive == true,
                ["madeAt"] = package.MadeAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ",
                    System.Globalization.CultureInfo.InvariantCulture),
                ["publishedBy"] = published?.PublishedBy ?? "", ["note"] = published?.Note ?? "",
                ["downloadAddress"] = package.Details.Address,
                // Empty when nobody answered that question for this package.
                ["updatesItself"] = package.Updater.Answer == UpdaterAnswer.Unknown ? ""
                    : package.Updater.Answer == UpdaterAnswer.LeaveOn ? "yes" : "no",
                ["folder"] = package.PackageFolder ?? "",
                ["intuneFolder"] = entry.HasIntuneFiles
                    ? FileStore.Combine(current, package.Name + IntuneBuilder.Suffix) : "",
                ["attention"] = new JArray(entry.Attention.Cast<object>().ToArray()),
                ["saved"] = published?.GetPluginValues(plugin.Id) ?? new JObject()
            };
        }

        private void Finish(PluginAnswer answer)
        {
            if (answer.Data != null && answer.Result != "error") { Supply(answer); }
            if (answer.Choices.Count > 0) { Share(answer); }
            foreach (PluginSave save in answer.Saves)
            {
                bool isChosen = chosen.Any(entry => entry.Package.Published?.Id == save.Id
                    && entry.Package.Name == save.Name && entry.Package.Type == save.Type);
                if (!isChosen)
                {
                    answer.AddWarning("It wanted to save something with " + save.Name + " " + save.Id
                        + ", which it was not started for. That was not saved.");
                    continue;
                }
                try { Save(save); }
                catch (Exception error) when (error is PackageException || error is IOException
                    || error is UnauthorizedAccessException)
                {
                    // Its work is done, for example on a server, so this may not look like a failure of all of it.
                    answer.AddWarning("What it did with " + save.Name + " could not be written down: " + error.Message);
                }
            }
        }

        private void Supply(PluginAnswer answer)
        {
            PluginRows rows = answer.Data;
            string stranger = rows.Packages.FirstOrDefault(name => !chosen.Any(entry =>
                entry.Package.Type + "/" + entry.Package.Name == name));
            string problem = !plugin.Manifest.Supplies.Contains(rows.Format)
                ? "its Plugin.json doesn't say that it supplies " + rows.Format + "."
                : stranger != null ? "they are about " + stranger + ", which it was not started for." : "";
            try
            {
                if (problem.Length == 0) { data.Save(packages, plugin.Manifest, rows, DateTime.UtcNow); }
            }
            catch (Exception error) when (error is PackageException || error is IOException
                || error is UnauthorizedAccessException)
            {
                problem = error.Message;
            }
            if (problem.Length > 0) { answer.AddWarning("Its numbers were not saved: " + problem); }
        }

        private void Share(PluginAnswer answer)
        {
            string problem = plugin.Manifest.SharesChoices ? "" : "its Plugin.json doesn't say that it keeps any.";
            try
            {
                if (problem.Length == 0) { new PluginChoices(packages, plugin.Id).Change(answer.Choices); }
            }
            catch (Exception error) when (error is PackageException || error is IOException
                || error is UnauthorizedAccessException)
            {
                problem = error.Message;
            }
            if (problem.Length > 0) { answer.AddWarning("Its choices were not saved: " + problem); }
        }

        private void Save(PluginSave save)
        {
            string home = packages.GetBuilt(save.Type, save.Name);
            PackagePublisher.WithLock(home, () =>
            {
                PackageRecord record = PackageRecord.Open(home)
                    ?? throw new PackageException("The package is not published any more.");
                record.SetPluginValues(save.Id, plugin.Id, plugin.Manifest.Name, save.Values);
                record.Save();
            });
        }
    }
}
