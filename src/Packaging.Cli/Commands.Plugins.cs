using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Packaging.Delivery;
using Packaging.Files;
using Packaging.Packages;
using Packaging.Plugins;

namespace Packaging.Cli
{
    /// <summary>The commands that approve plugins and start them.</summary>
    internal sealed partial class Commands
    {
        // A page after each answer. More than this is a plugin that goes round in circles.
        private const int MostPages = 20;

        private const int UsualPluginMinutes = 60;
        private const int MostPluginMinutes = 1440;

        /// <summary>How long a minute of the time limit for a plugin is. Shorter in the tests.</summary>
        internal TimeSpan PluginMinute { private get; set; } = TimeSpan.FromMinutes(1);

        private int RunPluginCommand()
        {
            switch (line.Values.FirstOrDefault()?.ToLowerInvariant() ?? "")
            {
                case "list": return ListPlugins();
                case "show": return ShowPlugin();
                case "approve": return ApprovePlugin();
                case "remove": return RemovePlugin();
                case "settings": return ChangePluginSettings();
                case "run": return RunPlugin();
                case "try": return TryPlugin();
                default:
                    throw new UsageException("plugin needs one of: list, show, approve, remove, settings, run, try");
            }
        }

        private int ListPlugins()
        {
            line.Allow();
            IReadOnlyList<Plugin> found = plugins.List();
            foreach (Plugin plugin in found)
            {
                output.WriteLine(plugin.Id);
                if (plugin.Problem.Length > 0) { Write("Not used", plugin.Problem); continue; }
                Write("Name", plugin.Name + " " + plugin.Manifest.Version);
                Write("Approved", "by " + plugin.ApprovedBy + " on " + plugin.ApprovedAt.ToString("g"));
                WriteActions(plugin.Manifest);
            }
            if (found.Count == 0) { output.WriteLine("No plugin was approved on this PC."); }
            return found.Any(plugin => plugin.Problem.Length > 0) ? DoneWithProblems : Done;
        }

        private int ShowPlugin()
        {
            line.Allow();
            string folder = GetPluginValue("a folder");
            Plugin plugin = Plugin.Read(folder);
            PluginManifest manifest = plugin.Manifest;
            string fingerprint = plugin.GetFingerprint();
            Write("Name", manifest.Name + " " + manifest.Version);
            Write("Plugin", manifest.Id);
            Write("Maker", manifest.Maker + " (not checked)");
            Write("Description", manifest.Description);
            Write("Runs", manifest.Run);
            Write("Connects to", manifest.ConnectsTo.Count == 0 ? "nothing, it says"
                : string.Join(", ", manifest.ConnectsTo) + ", it says");
            if (manifest.GetDataText().Length > 0) { Write("Data", manifest.GetDataText()); }
            WriteActions(manifest);
            string[] changes = ChangeNotes.Read(plugin);
            foreach (string change in changes) { Write("Changes", change); }
            if (changes.Length == 0) { Write("Changes", "no notes about version " + manifest.Version); }
            foreach (string file in FileStore.ListFiles(plugin.Folder)) { Write("File", file); }
            Write("Fingerprint", fingerprint);
            output.WriteLine();
            output.WriteLine("A plugin can do everything that the person who starts it can do. Approve it only when "
                + "you trust its maker or read all of it.");
            output.WriteLine("Next, as administrator: packager plugin approve \"" + plugin.Folder + "\" --fingerprint "
                + fingerprint);
            string reused = plugins.FindReusedVersion(plugin);
            if (reused.Length == 0) { return Done; }
            output.WriteLine("Warning: " + reused);
            return DoneWithProblems;
        }

        private int ApprovePlugin()
        {
            line.Allow("--fingerprint");
            string folder = GetPluginValue("a folder");
            string fingerprint = line.Get("--fingerprint")
                ?? throw new UsageException("plugin approve needs --fingerprint. Get it with: packager plugin show");
            Plugin plugin = plugins.Approve(folder, fingerprint);
            output.WriteLine("Approved on this PC: " + plugin.Name + " " + plugin.Manifest.Version);
            output.WriteLine("Folder: " + plugin.Folder);
            output.WriteLine("Next: open the wizard again without administrator rights. The plugin is in its menus.");
            return Done;
        }

        private int RemovePlugin()
        {
            line.Allow();
            string id = GetPluginValue("a plugin");
            plugins.Remove(id);
            output.WriteLine("Removed from this PC: " + id);
            return Done;
        }

        private int ChangePluginSettings()
        {
            line.Allow("--packages", "--set", "--clear");
            Plugin plugin = plugins.Open(GetPluginValue("a plugin"));
            var saved = new PluginSettings(OpenPackages(), settings);
            Dictionary<string, string> values = saved.Read(plugin).ToDictionary(pair => pair.Key, pair => pair.Value);
            foreach (string entry in line.GetAll("--set"))
            {
                PluginField field = FindSetting(plugin, SplitSetting(entry, out string value));
                values[field.Key] = value;
            }
            foreach (string key in line.GetAll("--clear"))
            {
                PluginField field = FindSetting(plugin, key);
                values[field.Key] = field.Value;
            }
            if (line.Has("--set") || line.Has("--clear")) { saved.Save(plugin, values); }
            foreach (PluginField field in plugin.Manifest.Settings)
            {
                string value = values[field.Key];
                Write(field.Key, (value.Length == 0 ? "-" : value) + (field.IsForEveryone ? "  (everybody)" : ""));
            }
            if (values.Count == 0) { output.WriteLine(plugin.Name + " has no settings."); }
            return Done;
        }

        private static PluginField FindSetting(Plugin plugin, string key)
        {
            return plugin.Manifest.Settings.FirstOrDefault(field =>
                field.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                ?? throw new PackageException(plugin.Name + " has no setting " + key + ".");
        }

        private int RunPlugin()
        {
            line.Allow("--packages", "--answer", "--yes", "--timeout");
            return StartPlugin(OpenPackages(), plugins.Open(GetPluginWord(1, "a plugin")));
        }

        /// <summary>For the maker of a plugin. Nobody approved it, so it stays away from the real packages.</summary>
        private int TryPlugin()
        {
            line.Allow("--packages", "--answer", "--yes", "--timeout");
            string path = line.Get("--packages")
                ?? throw new UsageException("plugin try needs --packages with a folder for tests");
            PackagesFolder packages = PackagesFolder.Open(path);
            string real = settings.GetPackagesFolder();
            if (real.Length > 0 && Normalize(packages.Path).Equals(Normalize(real), StringComparison.OrdinalIgnoreCase))
            {
                throw new PackageException("This is your own Packages folder. Try a plugin with another one, and make "
                    + "that with: packager folder <path> --create");
            }
            return StartPlugin(packages, Plugin.Read(GetPluginWord(1, "a folder")));
        }

        private static string Normalize(string path) => LongPath.Shorten(LongPath.Extend(path)).TrimEnd('\\');

        private int StartPlugin(PackagesFolder packages, Plugin plugin)
        {
            int minutes = ReadNumber("--timeout") ?? UsualPluginMinutes;
            if (minutes < 1 || minutes > MostPluginMinutes)
            {
                throw new UsageException("--timeout needs 1 to " + MostPluginMinutes + " minutes");
            }
            PluginAction action = plugin.Manifest.FindAction(GetPluginWord(2, "an action"));
            IReadOnlyList<SavedPackage> named = FindNamed(packages, line.Values.Skip(3).ToList());
            if (!action.TakesSelection && named.Count > 0)
            {
                throw new UsageException(action.Id + " takes no package names");
            }
            if (!action.Fits(named.Count))
            {
                throw new UsageException(action.Id + " needs " + (named.Count == 0 ? "a package name"
                    : "only one package name"));
            }
            var run = new PluginRun(packages, settings, plugin, action,
                PluginRun.ListChosen(packages, action, named, DeploymentSystems.Read(settings)), plugins.Guard,
                (level, text) =>
                {
                    WriteLog(level, text);
                    if (level != "Info") { text = level + ": " + text; }
                    Console.Error.WriteLine(text);
                });
            // Nobody may be there to press Stop, as in the wizard.
            using (var stop = new CancellationTokenSource(TimeSpan.FromTicks(PluginMinute.Ticks * minutes)))
            {
                try { return Answer(run, stop.Token); }
                catch (OperationCanceledException)
                {
                    throw new PackageException(plugin.Name + " was stopped, because it was not done after " + minutes
                        + " minutes. What it did before that stays. For more time, use --timeout."
                        + run.LeftWindow);
                }
            }
        }

        /// <summary>The live version of each package, or its build when it was never published.</summary>
        private static IReadOnlyList<SavedPackage> FindNamed(PackagesFolder packages, IReadOnlyList<string> names)
        {
            if (names.Count == 0) { return new SavedPackage[0]; }
            IReadOnlyList<SavedPackage> all = SavedPackage.List(packages);
            return names.Distinct(StringComparer.OrdinalIgnoreCase).Select(name => all.Where(package =>
                package.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(package => package.Published != null).FirstOrDefault()
                ?? throw new PackageException("There is no package " + name + ".")).ToList();
        }

        private int Answer(PluginRun run, CancellationToken stop)
        {
            Dictionary<string, string> given = ReadAnswers();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            IReadOnlyDictionary<string, string> answers = new Dictionary<string, string>();
            for (int page = 0; page <= MostPages; page++)
            {
                PluginAnswer answer = run.Continue(answers, text => output.WriteLine(text), stop);
                if (answer.Kind == PluginAnswerKind.Done)
                {
                    return ShowPluginResult(answer, given.Keys.Except(used, StringComparer.OrdinalIgnoreCase));
                }
                if (answer.Kind == PluginAnswerKind.Problems) { return ShowProblems(answer.Text, answer.Problems); }
                answers = answer.Fields.ToDictionary(field => field.Key, field =>
                    given.TryGetValue(field.Key, out string value) ? value : field.Value);
                used.UnionWith(answers.Keys);
                ShowPage(answer, answers);
                if (answer.IsLast) { return Done; }
                IReadOnlyDictionary<string, string> problems = run.FindProblems(answers);
                if (problems.Count > 0) { return ShowProblems("", problems); }
                if (!line.Has("--yes"))
                {
                    output.WriteLine("Nothing was done yet. Add --yes to go on with these answers, and change them "
                        + "with --answer.");
                    return Done;
                }
            }
            throw new PackageException("The plugin shows one page after the other, so it was not asked again.");
        }

        private Dictionary<string, string> ReadAnswers()
        {
            var answers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string entry in line.GetAll("--answer"))
            {
                int equals = entry.IndexOf('=');
                if (equals < 1) { throw new UsageException("--answer needs name=value"); }
                answers[entry.Substring(0, equals)] = entry.Substring(equals + 1);
            }
            return answers;
        }

        private void ShowPage(PluginAnswer page, IReadOnlyDictionary<string, string> answers)
        {
            output.WriteLine(page.Title);
            if (page.Text.Length > 0) { output.WriteLine(page.Text); }
            foreach (KeyValuePair<string, string> row in page.Rows) { Write(row.Key, row.Value); }
            foreach (PluginNumber number in page.Numbers)
            {
                Write(number.Title, number.Value + (number.Text.Length > 0 ? "  (" + number.Text + ")" : ""));
            }
            foreach (PluginChart chart in page.Charts)
            {
                output.WriteLine();
                output.WriteLine(chart.Title + (chart.Text.Length > 0 ? "  (" + chart.Text + ")" : ""));
                foreach (PluginBar bar in chart.All)
                {
                    Write(bar.Title, bar.Text);
                }
            }
            if (page.Table != null) { ShowTable(page.Table); }
            foreach (PluginField field in page.Fields)
            {
                string value = answers[field.Key];
                Write(field.Key, (value.Length == 0 ? "-" : value) + "  (" + field.Title
                    + (field.Choices.Count > 0 ? ": " + string.Join(", ", field.Choices) : "") + ")");
            }
            output.WriteLine();
        }

        private void ShowTable(PluginTable table)
        {
            foreach (PluginTableRow row in table.Rows)
            {
                output.WriteLine();
                foreach (PluginColumn column in table.Columns.Where(column => row[column.Key].Length > 0))
                {
                    Write(column.Title, row[column.Key]);
                }
            }
        }

        private int ShowProblems(string text, IReadOnlyDictionary<string, string> problems)
        {
            if (text.Length > 0) { output.WriteLine("Problem: " + text); }
            foreach (KeyValuePair<string, string> problem in problems)
            {
                output.WriteLine("Problem: " + problem.Key + ": " + problem.Value);
            }
            return DoneWithProblems;
        }

        private int ShowPluginResult(PluginAnswer answer, IEnumerable<string> unused)
        {
            const int failed = 2;
            foreach (string name in unused) { output.WriteLine("Warning: no page asked for " + name); }
            string result = char.ToUpperInvariant(answer.Result[0]) + answer.Result.Substring(1);
            output.WriteLine(result + ": " + answer.Title);
            if (answer.Text.Length > 0) { output.WriteLine(answer.Text); }
            if (answer.Next.Length > 0) { output.WriteLine("Next: " + answer.Next); }
            if (answer.Folder.Length > 0) { output.WriteLine("Folder: " + answer.Folder); }
            if (answer.IntakeName.Length > 0)
            {
                output.WriteLine("Then: packager intake add \"" + answer.Folder + "\" --name \"" + answer.IntakeName
                    + "\"");
            }
            if (answer.NewPackage.Length > 0)
            {
                output.WriteLine("Then: packager import \"" + answer.NewPackage + "\" <installer>");
            }
            return answer.Result == "error" ? failed : answer.IsPartly ? DoneWithProblems : Done;
        }

        private void WriteActions(PluginManifest manifest)
        {
            foreach (PluginAction action in manifest.Actions) { Write("Action", action.Id + ": " + action.Title); }
        }

        /// <summary>The one word after list, show and so on.</summary>
        private string GetPluginValue(string what)
        {
            if (line.Values.Count > 2)
            {
                throw new UsageException("plugin " + line.Values[0] + " needs only " + what
                    + ". Put quotes around a path with spaces");
            }
            return GetPluginWord(1, what);
        }

        private string GetPluginWord(int number, string what)
        {
            return line.Values.Count > number ? line.Values[number]
                : throw new UsageException("plugin " + line.Values[0] + " needs " + what);
        }
    }
}
