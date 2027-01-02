using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Packages;
using Packaging.Plugins;

namespace Packaging.InstallChanges
{
    /// <summary>Windows Sandbox on the packager's PC. Tests have their own.</summary>
    internal interface ISandbox
    {
        /// <summary>Why it can't be used now. Empty when it can.</summary>
        string GetProblem();
        /// <summary>Returns the folder with the results.</summary>
        string Run(JObject work, string packageFolder, bool hasNetwork, TimeSpan limit);
    }

    /// <summary>Asks what to do, and shows what came out of the sandbox.</summary>
    internal sealed class ChangesPages
    {
        private const string Left = "left";
        private const string Updater = "updater";
        private const int MostRows = 4000;
        private const int LongestCell = 1000;

        private readonly ISandbox sandbox;
        private readonly string ownFolder;
        private readonly string templateFile;
        private readonly Action<string> log;
        private readonly Action<string> progress;

        public ChangesPages(ISandbox sandbox, string ownFolder, string templateFile, Action<string> log,
            Action<string> progress)
        {
            this.sandbox = sandbox;
            this.ownFolder = ownFolder;
            this.templateFile = templateFile;
            this.log = log;
            this.progress = progress;
        }

        public JObject Answer(JObject package, JObject state, IReadOnlyDictionary<string, string> answers)
        {
            var folder = (string)package["folder"] ?? "";
            string file = folder.Length == 0 ? "" : Path.Combine(folder, "Package.json");
            if (file.Length == 0 || !FileStore.FileExists(file))
            {
                return PluginPages.Finish("info", "This package isn't built yet", "There is nothing to install.",
                    "Build it first, and then start this again.");
            }
            string problem = sandbox.GetProblem();
            if (problem.Length > 0)
            {
                return PluginPages.Finish("warning", "Windows Sandbox can't be used now", problem,
                    "Nothing was started.");
            }
            JObject definition = JObject.Parse(FileStore.ReadText(file));
            return state == null ? Ask(package, CanUninstall(definition)) : Look(package, folder, definition, answers);
        }

        private static bool CanUninstall(JObject definition)
        {
            return definition.SelectTokens("$..actions").OfType<JArray>().First().Any(action =>
                (string)action == "Uninstall");
        }

        private static JObject Ask(JObject package, bool canUninstall)
        {
            var fields = new List<JObject>();
            if (canUninstall)
            {
                fields.Add(new JObject
                {
                    ["key"] = "uninstalls", ["title"] = "Uninstall it too, and list what is left", ["kind"] = "yesno",
                    ["value"] = "yes"
                });
            }
            fields.Add(new JObject
            {
                ["key"] = "network", ["title"] = "Let the sandbox go online", ["kind"] = "yesno", ["value"] = "no",
                ["hint"] = "Only for an installer that downloads its files. It can then reach whatever this PC can "
                    + "reach, also in your company's network."
            });
            return PluginPages.Show("What this installer changes", "The package is installed in Windows Sandbox, a "
                + "clean copy of Windows that forgets everything when it closes. Nothing is installed on this PC, and "
                + "the package stays as it is.", "_Start Windows Sandbox", new JObject(), new[]
                {
                    PluginPages.Row("Package", package["name"] + " " + package["version"]),
                    PluginPages.Row("Runs as", "SYSTEM, as with BMC and Intune"),
                    PluginPages.Row("Takes", "About 10 minutes, and longer for a large app. The sandbox closes by "
                        + "itself. Leave its window open until then")
                }, fields);
        }

        private JObject Look(JObject package, string folder, JObject definition,
            IReadOnlyDictionary<string, string> answers)
        {
            bool IsYes(string key) => answers.TryGetValue(key, out string answer) && answer == "yes";
            // Each step can take as long as the package allows, for the install and the uninstall.
            int minutes = 40 + 2 * definition.SelectTokens("$..timeoutMinutes").Sum(time => (int)time);
            progress("Looking, installing and looking again in Windows Sandbox. This takes about 10 minutes");
            log("Started Windows Sandbox for " + package["name"] + (IsYes("network") ? ", with a network" : ""));
            string results = sandbox.Run(new JObject
            {
                ["type"] = package["type"], ["name"] = package["name"],
                ["uninstalls"] = CanUninstall(definition) && IsYes("uninstalls")
            }, folder, IsYes("network"), TimeSpan.FromMinutes(minutes));
            ChangeReport report = ChangeReport.Read(results);
            if (!report.IsInstalled)
            {
                JObject failed = PluginPages.Finish("error", "The install failed in Windows Sandbox", "Exit code "
                    + report.InstallCode + ". So there is nothing to compare.", "The folder has the logs "
                    + "of the package, until the next run. Without a network, an installer that downloads its files "
                    + "fails.");
                failed["folder"] = results;
                return failed;
            }
            return Show(package, report);
        }

        private JObject Show(JObject package, ChangeReport report)
        {
            IReadOnlyList<Finding> findings = Finding.List(report);
            var rows = new List<JObject>();
            string target = Path.Combine(ownFolder, GetFileName(package["name"] + " " + package["version"]));
            string list = Path.Combine(target, "All changes.txt");
            FileStore.WriteText(list, WriteList(package, report));
            AddDetection(rows, report);
            string[] updaters = findings.Where(one => one.IsUpdater).Select(one => one.Kind + " " + one.Name)
                .ToArray();
            if (updaters.Length > 0)
            {
                rows.Add(PluginPages.Row("The app's own updates", Shorten(string.Join("; ", updaters)
                    + ". In the wizard, step 4, Updates turns them off.")));
            }
            if (report.UninstallCode != null) { AddLeftovers(rows, package, report, findings, target); }
            rows.Add(PluginPages.Row("All files and values", list));
            rows.Add(PluginPages.Row("Left out", report.OwnChanges + " things that Windows changed by itself before "
                + "the install" + (report.Unreadable.Count > 0 ? ", and " + report.Unreadable.Count + " places that "
                + "could not be read" : "") + ". The README names the places where this never looks."));
            if (report.Missing > 0 || findings.Count > MostRows)
            {
                rows.Insert(0, PluginPages.Row("Not complete", "There are too many changes. The table misses "
                    + Math.Max(0, findings.Count - MostRows) + " lines, and the file " + report.Missing + "."));
            }
            return new JObject
            {
                ["type"] = "page", ["title"] = "What the installer changes",
                ["intro"] = "From one run in Windows Sandbox. It has none of your PCs' drivers and other apps, so an "
                    + "empty list is a strong hint and no proof. Nothing here went into the package.",
                ["rows"] = new JArray(rows), ["numbers"] = MakeNumbers(findings, report),
                ["table"] = MakeTable(findings.Take(MostRows), report.UninstallCode != null)
            };
        }

        private static void AddDetection(List<JObject> rows, ChangeReport report)
        {
            IReadOnlyList<InstalledEntry> apps = InstalledEntry.List(report);
            if (apps.Count == 0)
            {
                rows.Add(PluginPages.Row("Detection", "Windows lists no new app. Detect this one by a file."));
            }
            foreach (InstalledEntry app in apps.Take(20))
            {
                NewProgram program = app.FindProgram(report.Programs);
                rows.Add(PluginPages.Row("Detection", Shorten("Windows lists " + app.Name + " " + app.Version
                    + (program == null ? ". Its main program isn't clear."
                        : ". Main program: " + program.Path + ", version " + program.Version))));
            }
        }

        private void AddLeftovers(List<JObject> rows, JObject package, ChangeReport report,
            IReadOnlyList<Finding> findings, string target)
        {
            if (!ChangeReport.IsGood(report.UninstallCode.Value))
            {
                rows.Insert(0, PluginPages.Row("The uninstall failed", "Exit code " + report.UninstallCode
                    + ". So what is marked as left may only be there because of that."));
                return;
            }
            int count = findings.Count(one => one.IsLeft);
            string script = Path.Combine(target, "Remove-Leftovers.ps1");
            // The one of an earlier run has another list.
            FileStore.DeleteFile(script);
            Leftovers left = Leftovers.List(report, findings, (string)package["name"]);
            if (count == 0)
            {
                rows.Add(PluginPages.Row("After the uninstall", "Nothing is left."));
            }
            else if (left.IsEmpty || !CleaningScript.IsSafe(left))
            {
                rows.Add(PluginPages.Row("After the uninstall", count + " lines of the table are left. None surely "
                    + "belongs to this app alone, so there is no suggestion for cleaning."));
            }
            else
            {
                File.WriteAllText(LongPath.Extend(script), CleaningScript.Fill(FileStore.ReadText(templateFile), left),
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                rows.Add(PluginPages.Row("After the uninstall", count + " lines of the table are left. This script "
                    + "removes the ones with the app's own name. Read it, and add it in step 4, Extra steps, as your "
                    + "own script after the uninstall: " + script));
            }
        }

        private static JArray MakeNumbers(IReadOnlyList<Finding> findings, ChangeReport report)
        {
            var numbers = new JArray();
            void Add(string title, string text, string tag, int count)
            {
                numbers.Add(new JObject
                {
                    ["title"] = title, ["value"] = count.ToString(), ["text"] = text, ["tag"] = tag
                });
            }
            void AddKinds(string title, string text, params string[] kinds)
            {
                Add(title, text, title, findings.Count(one => kinds.Contains(one.Kind)));
            }
            if (report.UninstallCode != null)
            {
                Add("Left", "Still there after the uninstall", Left, findings.Count(one => one.IsLeft));
            }
            Add("Updaters", "Have \"update\" in their name", Updater, findings.Count(one => one.IsUpdater));
            AddKinds("Services", "With drivers", Finding.Service, Finding.Driver);
            AddKinds("Tasks", "And programs that start with Windows", Finding.Task, Finding.Start);
            AddKinds("Shortcuts", "On the desktop, in the Start menu and elsewhere", Finding.Shortcut);
            AddKinds("Firewall rules", "Compare them with the package's own", Finding.Firewall);
            AddKinds("Files", "A new folder counts once", Finding.Files);
            AddKinds("Registry", "A new key counts once", Finding.Registry);
            return numbers;
        }

        private static JObject MakeTable(IEnumerable<Finding> findings, bool wasUninstalled)
        {
            var columns = new List<JObject>
            {
                Column("kind", "Kind"), Column("how", "Change"), Column("name", "What"), Column("detail", "Details")
            };
            if (wasUninstalled) { columns.Add(Column("left", "After the uninstall")); }
            return new JObject
            {
                ["columns"] = new JArray(columns),
                ["rows"] = new JArray(findings.Select(one =>
                {
                    var cells = new JObject
                    {
                        ["kind"] = one.Kind, ["how"] = one.How, ["name"] = Shorten(one.Name),
                        ["detail"] = Shorten(one.Detail)
                    };
                    if (wasUninstalled) { cells["left"] = one.IsLeft ? "Left" : ""; }
                    return new JObject
                    {
                        ["cells"] = cells, ["tags"] = new JArray(ListTags(one)), ["detail"] = Shorten(one.Place),
                        ["state"] = one.IsLeft || one.IsUpdater ? "warning" : "info"
                    };
                }))
            };
        }

        private static JObject Column(string key, string title)
        {
            return new JObject { ["key"] = key, ["title"] = title, ["kind"] = "text" };
        }

        private static IEnumerable<string> ListTags(Finding one)
        {
            if (one.IsLeft) { yield return Left; }
            if (one.IsUpdater) { yield return Updater; }
            switch (one.Kind)
            {
                case Finding.Service: case Finding.Driver: yield return "Services"; break;
                case Finding.Task: case Finding.Start: yield return "Tasks"; break;
                case Finding.Shortcut: yield return "Shortcuts"; break;
                case Finding.Firewall: yield return "Firewall rules"; break;
                case Finding.Files: yield return "Files"; break;
                case Finding.Registry: yield return "Registry"; break;
            }
        }

        private static string WriteList(JObject package, ChangeReport report)
        {
            var text = new StringBuilder();
            text.AppendLine("What " + package["name"] + " " + package["version"] + " changes, from one run in Windows "
                + "Sandbox");
            text.AppendLine("Change | After the uninstall | Place | Value | Content");
            foreach (Change change in report.Changes)
            {
                text.AppendLine(Clean(string.Join(" | ", change.How, report.UninstallCode == null ? "not tried"
                    : change.IsLeft ? "left" : "gone", change.Path + (change.IsFolder ? @"\" : ""), change.Name,
                    change.Text)));
            }
            foreach (string place in report.Unreadable) { text.AppendLine(Clean("Could not be read: " + place)); }
            return text.ToString();
        }

        /// <summary>An installer can write anything into a name, also signs that move the text around.</summary>
        private static string Clean(string text)
        {
            return new string((text ?? "").Select(sign => char.IsControl(sign) || char.GetUnicodeCategory(sign)
                == System.Globalization.UnicodeCategory.Format ? ' ' : sign).ToArray());
        }

        private static string Shorten(string text)
        {
            string clean = Clean(text);
            return clean.Length <= LongestCell ? clean : clean.Substring(0, LongestCell) + "...";
        }

        private static string GetFileName(string name)
        {
            return string.Concat(name.Split(Path.GetInvalidFileNameChars())).TrimEnd('.', ' ');
        }
    }
}
