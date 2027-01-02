using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using Packaging.Delivery;
using Packaging.Files;
using Packaging.Packages;
using Packaging.Plugins;
using Xunit;

namespace Packaging.Tests
{
    public class PluginTests : TemporaryFolder
    {
        internal const string Id = "Sample.Helper";
        private const string App = "Sample.Script";

        private static readonly Dictionary<string, string> NoAnswers = new Dictionary<string, string>();

        /// <summary>The tests don't run as administrator, and can't give a folder to one.</summary>
        internal sealed class TestGuard : FolderGuard
        {
            public bool IsAdmin { get; set; }
            public string Problem { get; set; } = "";

            public override bool IsAdministrator => IsAdmin;
            public override string GetProblem(string path) => Problem;
            public override void Protect(string folder) => FileStore.CreateFolder(folder);
            public override void GiveToAdministrators(string path) { }
        }

        private readonly TestGuard guard = new TestGuard();
        private readonly PluginStore store;
        private readonly PackagesFolder packages;
        private readonly UserSettings own;
        private readonly List<string> log = new List<string>();
        private readonly List<string> progress = new List<string>();
        private bool keepsFiles;

        public PluginTests()
        {
            store = new PluginStore(Path.Combine(Root, "Approved"), guard);
            packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            own = new UserSettings(Path.Combine(Root, "Own"));
        }

        internal static JObject Describe(params string[] actions)
        {
            return new JObject
            {
                ["schemaVersion"] = 1, ["id"] = Id, ["name"] = "Helper", ["version"] = "1.0.0", ["maker"] = "Sample",
                ["description"] = "Helps the tests.", ["run"] = "Packaging.TestPlugin.exe",
                ["actions"] = new JArray(actions.Select(action => new JObject
                {
                    ["id"] = action, ["title"] = "Do " + action, ["menus"] = new JArray("plugins", "package"),
                    ["packages"] = "all"
                }).Cast<object>().ToArray()),
                ["settings"] = new JArray(
                    new JObject { ["key"] = "mode", ["title"] = "Mode", ["value"] = "plain", ["scope"] = "everyone" },
                    new JObject { ["key"] = "count", ["title"] = "Count", ["kind"] = "number" })
            };
        }

        /// <summary>Makes the folder of a plugin, with the program that does what the action says.</summary>
        internal static string Make(string root, JObject manifest)
        {
            string folder = Path.Combine(root, "Source");
            FileStore.DeleteFolder(folder);
            FileStore.WriteText(Path.Combine(folder, "Plugin.json"), manifest.ToString());
            const string program = "Packaging.TestPlugin.exe";
            FileStore.CopyFile(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, program),
                Path.Combine(folder, program));
            return folder;
        }

        private Plugin Approve(params string[] actions)
        {
            JObject manifest = Describe(actions);
            if (keepsFiles) { manifest["keepsFiles"] = true; }
            string folder = Make(Root, manifest);
            guard.IsAdmin = true;
            try { return store.Approve(folder, Plugin.Read(folder).GetFingerprint()); }
            finally { guard.IsAdmin = false; }
        }

        private PluginRun Start(string action)
        {
            Plugin plugin = Approve(action);
            PluginAction chosen = plugin.Manifest.FindAction(action);
            return new PluginRun(packages, own, plugin, chosen,
                PluginRun.ListChosen(packages, chosen, new SavedPackage[0]), guard, AddToLog);
        }

        // A plugin's two outputs are read at the same time, and a list can't take two lines at once.
        private void AddToLog(string level, string line)
        {
            lock (log) { log.Add(level + " " + line); }
        }

        private PluginAnswer Run(string action, CancellationToken stop = default(CancellationToken))
        {
            return Start(action).Continue(NoAnswers, progress.Add, stop);
        }

        private void Publish()
        {
            string file = Write("Set-Sample.ps1", "'x'");
            var wrapper = new WrapperFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Package"));
            new PackageBuilder(packages, wrapper).BuildPlain(PlainSource.Read(file), new PackageOptions
            {
                Use = PackageUse.Plain, Name = App, AppName = "S\u00e4mple", AppVersion = "1.0"
            });
            new PackagePublisher(packages, new PackageChecker(wrapper)).Publish("Applications", App, "2020-01-01");
        }

        // ----- Plugin.json -----

        [Fact]
        public void Reads_what_a_plugin_says_about_itself()
        {
            PluginManifest manifest = PluginManifest.Parse(Describe("first", "second").ToString());
            Assert.Equal(new[] { "first", "second" }, manifest.Actions.Select(action => action.Id));
            Assert.True(manifest.Settings[0].IsForEveryone);
            Assert.False(manifest.Settings[1].IsForEveryone);
        }

        [Theory]
        [InlineData("run", "\"..\\\\other.exe\"")]
        [InlineData("run", "\"script.cmd\"")]
        [InlineData("run", "\"D:\\\\other.exe\"")]
        [InlineData("id", "\"Helper\"")]
        [InlineData("id", "\"..\\\\Helper.X\"")]
        [InlineData("version", "\"new\"")]
        [InlineData("name", "5")]
        [InlineData("schemaVersion", "2")]
        [InlineData("minimumToolVersion", "\"99.0.0\"")]
        [InlineData("extra", "true")]
        [InlineData("actions", "[]")]
        [InlineData("actions", "[{\"id\":\"a\",\"title\":\"A\",\"menus\":[\"file\"]}]")]
        [InlineData("actions", "[{\"id\":\"a\",\"title\":\"A\",\"menus\":[\"plugins\"],\"packages\":\"some\"}]")]
        [InlineData("settings", "[{\"key\":\"a\",\"title\":\"A\",\"kind\":\"password\"}]")]
        [InlineData("settings", "[{\"key\":\"a\",\"title\":\"A\",\"kind\":\"choice\"}]")]
        [InlineData("settings", "[{\"key\":\"a\",\"title\":\"A\"},{\"key\":\"A\",\"title\":\"B\"}]")]
        [InlineData("settings", "[{\"key\":\"a\",\"title\":\"A\",\"kind\":\"number\",\"value\":\"x\"}]")]
        public void Refuses_what_it_does_not_know(string name, string value)
        {
            JObject manifest = Describe("first");
            manifest[name] = JToken.Parse(value);
            Assert.Throws<PackageException>(() => PluginManifest.Parse(manifest.ToString()));
        }

        [Fact]
        public void Brings_plugins_that_this_version_can_read()
        {
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Plugins", "Packager.StatusReport");
            PluginManifest manifest = Plugin.Read(folder).Manifest;
            Assert.Equal(Path.GetFileName(folder), manifest.Id);
            Assert.Empty(manifest.ConnectsTo);
        }

        // ----- Approval -----

        [Fact]
        public void Uses_a_plugin_after_an_administrator_approved_it()
        {
            string folder = Make(Root, Describe("echo"));
            string fingerprint = Plugin.Read(folder).GetFingerprint();
            Assert.Throws<PackageException>(() => store.Approve(folder, fingerprint));
            Assert.Empty(store.List());

            guard.IsAdmin = true;
            Assert.Throws<PackageException>(() => store.Approve(folder, "00"));
            Assert.Empty(store.List());
            Plugin plugin = store.Approve(folder, fingerprint.ToLowerInvariant());
            Assert.Equal(Environment.UserName, plugin.ApprovedBy);
            Assert.True(DateTime.Now - plugin.ApprovedAt < TimeSpan.FromMinutes(5));
            Assert.Equal("", Assert.Single(store.List()).Problem);

            // The same again, as for a new version. Nothing is left beside it.
            store.Approve(folder, fingerprint);
            Assert.Equal(Id, Path.GetFileName(Assert.Single(Directory.GetDirectories(Path.Combine(Root, "Approved")))));
            store.Remove(Id);
            Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(Root, "Approved")));
        }

        [Fact]
        public void Does_not_use_a_plugin_that_changed()
        {
            Plugin plugin = Approve("echo");
            string added = Path.Combine(plugin.Folder, "added.dll");
            File.WriteAllText(added, "x");
            Assert.Contains("changed", Assert.Throws<PackageException>(() => store.Open(Id)).Message);
            File.Delete(added);
            Assert.Equal("", store.Open(Id).Problem);
            File.AppendAllText(Path.Combine(plugin.Folder, "Plugin.json"), " ");
            Assert.Contains("changed", Assert.Single(store.List()).Problem);
        }

        [Fact]
        public void Does_not_use_a_plugin_that_others_could_change()
        {
            Approve("echo");
            guard.Problem = "Everyone can change it";
            Assert.Contains("Everyone can change it", Assert.Throws<PackageException>(() => store.Open(Id)).Message);
            guard.Problem = "";
            File.Delete(Path.Combine(Root, "Approved", Id + ".json"));
            Assert.Contains("approved", Assert.Throws<PackageException>(() => store.Open(Id)).Message);
        }

        [Fact]
        public void Sees_that_a_normal_folder_is_not_safe()
        {
            // Everybody who runs the tests owns this folder, or may at least write in it.
            Assert.NotEqual("", new FolderGuard().GetProblem(Root));
        }

        [Fact]
        public void Makes_a_folder_that_only_administrators_can_change()
        {
            var real = new FolderGuard();
            // Only an administrator can give a folder away. GitHub's test machine runs the tests as one.
            if (!real.IsAdministrator) { return; }
            string folder = Path.Combine(Root, "Safe");
            real.Protect(folder);
            Assert.Equal("", real.GetProblem(folder));
            string file = Path.Combine(folder, "file.txt");
            File.WriteAllText(file, "x");
            real.GiveToAdministrators(file);
            Assert.Equal("", real.GetProblem(file));
            Assert.Equal("x", File.ReadAllText(file));
        }

        [Fact]
        public void Does_not_run_a_plugin_as_administrator()
        {
            Plugin plugin = Approve("echo");
            guard.IsAdmin = true;
            Assert.Throws<PackageException>(() => new PluginRun(packages, own, plugin, plugin.Manifest.Actions[0],
                new CatalogEntry[0], guard, AddToLog));
        }

        // ----- Running -----

        [Fact]
        public void Tells_the_plugin_about_every_package()
        {
            Publish();
            PluginAnswer answer = Run("echo");
            Assert.Equal("success", answer.Result);
            string sent = Encoding.UTF8.GetString(Convert.FromBase64String(answer.Text));
            Assert.All(sent, letter => Assert.True(letter < 128));
            JObject question = PluginJson.Parse(sent, "x");
            Assert.Equal("plain", (string)question["settings"]["mode"]);
            JToken package = Assert.Single(question["packages"]);
            Assert.Equal("S\u00e4mple", (string)package["app"]);
            Assert.Equal("1.0-b1", (string)package["id"]);
            Assert.True((bool)package["isLive"]);
            Assert.True(FileStore.FolderExists((string)package["folder"]));
        }

        [Fact]
        public void Goes_through_a_page_with_its_entries_and_state()
        {
            PluginRun run = Start("form");
            PluginAnswer page = run.Continue(NoAnswers, progress.Add, CancellationToken.None);
            Assert.Equal(PluginAnswerKind.Page, page.Kind);
            Assert.Equal("Now", page.Fields[1].Value);
            Assert.Equal("plain", page.Rows[0].Value);
            var entered = new Dictionary<string, string> { ["owner"] = "", ["when"] = "Never" };
            Assert.Equal(new[] { "owner", "when" }, run.FindProblems(entered).Keys);

            entered["owner"] = "nobody";
            entered["when"] = "Later";
            Assert.Empty(run.FindProblems(entered));
            PluginAnswer wrong = run.Continue(entered, progress.Add, CancellationToken.None);
            Assert.Equal("That is nobody.", wrong.Problems["owner"]);
            Assert.Same(page, run.Page);

            entered["owner"] = "somebody";
            PluginAnswer done = run.Continue(entered, progress.Add, CancellationToken.None);
            Assert.Equal("somebody Later", done.Title);
            Assert.Equal("2020-01-01T00:00:00Z", done.Text);
        }

        [Fact]
        public void Shows_progress_and_logs_everything_else()
        {
            Assert.Equal("Finished", Run("noise").Title);
            Assert.Equal(new[] { "Halfway \u00e9" }, progress);
            Assert.Contains("Info " + Id + ": Some program says hello", log);
            Assert.Contains("Info " + Id + ": A warning", log);
            Assert.Contains("Warning " + Id + ": nobody asked", log);
            Assert.Contains("Error " + Id + ": it broke", log);
            Assert.Contains("Info " + Id + ": Sent with --token (hidden)", log);
            Assert.Equal("Info " + Id + " 1.0.0, noise, step 1: started", log[0]);
            Assert.StartsWith("Info " + Id + " 1.0.0, noise, step 1: ended with success after ", log.Last());
        }

        [Fact]
        public void Gives_a_folder_for_its_own_files_only_to_a_plugin_that_says_so()
        {
            Assert.DoesNotContain("ownFolder", Echo());
            Assert.False(Directory.Exists(Path.Combine(Path.Combine(Root, "Own"), "PluginFiles")));
            keepsFiles = true;
            string kept = (string)JObject.Parse(Echo())["ownFolder"];
            Assert.Equal(Path.Combine(Path.Combine(Root, "Own"), "PluginFiles", Id), kept);
            Assert.True(Directory.Exists(kept));
            Plugin tried = Plugin.Read(Make(Root, Describe("echo")));
            Assert.Equal(Id + "~try", Path.GetFileName(own.GetPluginFolder(tried)));
        }

        [Theory]
        [InlineData("look", "Warning ")]
        [InlineData("fail", "Error ")]
        public void Logs_how_a_step_ended_with_its_level(string action, string level)
        {
            Run(action);
            Assert.StartsWith(level + Id + " 1.0.0, " + action + ", step 1: ended with ", log.Last());
        }

        private string Echo() => Encoding.UTF8.GetString(Convert.FromBase64String(Run("echo").Text));

        [Theory]
        [InlineData("silent", "exit code 3")]
        [InlineData("crash", "without an answer")]
        [InlineData("wrong", "unknown entry")]
        [InlineData("flood", "too much")]
        public void Survives_a_plugin_that_fails(string action, string message)
        {
            Assert.Contains(message, Assert.Throws<PackageException>(() => Run(action)).Message);
            Assert.Contains(log, line => line.StartsWith("Error ") && line.Contains("ended without a usable answer"));
        }

        [Fact]
        public void Goes_on_when_a_plugin_writes_many_errors() => Assert.Equal("Finished", Run("complain").Title);

        [Fact]
        public void Ends_a_plugin_that_stays_after_its_answer()
        {
            Stopwatch time = Stopwatch.StartNew();
            Assert.Equal("Finished", Run("linger").Title);
            Assert.True(time.Elapsed < TimeSpan.FromSeconds(30));
        }

        [Fact]
        public void Waits_until_everything_in_a_job_has_ended()
        {
            string program = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Packaging.TestPlugin.exe");
            using (var job = new ProcessJob())
            {
                Assert.True(job.WaitUntilEmpty(0));
                Process[] started = Enumerable.Range(0, 2).Select(number => Process.Start(
                    new ProcessStartInfo(program, "wait") { UseShellExecute = false, CreateNoWindow = true }))
                    .ToArray();
                foreach (Process process in started) { job.Add(process); }
                Assert.False(job.WaitUntilEmpty(100));
                job.End();
                Assert.True(job.WaitUntilEmpty(5000));
                Assert.All(started, process => Assert.True(process.WaitForExit(1000)));
            }
        }

        [Fact]
        public void Stops_a_plugin_with_everything_it_started()
        {
            using (var stop = new CancellationTokenSource())
            {
                Process child = null;
                PluginRun run = Start("tree");
                Assert.Throws<OperationCanceledException>(() => run.Continue(NoAnswers, line =>
                {
                    child = Process.GetProcessById(int.Parse(line));
                    stop.Cancel();
                }, stop.Token));
                Assert.True(child.WaitForExit(5000));
                Assert.StartsWith("Warning " + Id + " 1.0.0, tree, step 1: stopped after ", log.Last());
            }
        }

        [Theory]
        [InlineData("finish", false)]
        [InlineData("neverFinish", true)]
        public void Lets_a_plugin_close_its_window_after_Stop(string action, bool isCutOff)
        {
            using (var stop = new CancellationTokenSource())
            {
                PluginRun run = Start(action);
                Stopwatch time = null;
                Assert.Throws<OperationCanceledException>(() => run.Continue(NoAnswers, line =>
                {
                    time = Stopwatch.StartNew();
                    stop.Cancel();
                }, stop.Token));
                // It never ends by itself, so without an end there would be no time.
                Assert.InRange(time.Elapsed.TotalSeconds, isCutOff ? 4.5 : 0.9, isCutOff ? 20 : 4.5);
                Assert.Equal(isCutOff, run.LeftWindow.Contains("may still be open"));
                Assert.Contains("Info " + Id + ": Closing the window", log);
                Assert.Equal(!isCutOff, log.Contains("Info " + Id + ": Closed the window"));
                Assert.Equal(isCutOff, log.Any(line => line.StartsWith("Warning " + Id + ": It did not finish")));
            }
        }

        [Fact]
        public void Tells_a_plugin_about_Stop_only_while_it_asks_for_that()
        {
            int self = Process.GetCurrentProcess().Id;
            Assert.False(PluginStop.Ask(self));
            using (var stop = new PluginStop())
            {
                Assert.True(PluginStop.IsFinishing(self));
                Assert.False(stop.IsAsked);
                Assert.True(PluginStop.Ask(self));
                Assert.True(stop.IsAsked);
                Assert.True(stop.Token.WaitHandle.WaitOne(5000));
            }
            Assert.False(PluginStop.IsFinishing(self));
        }

        [Fact]
        public void Tells_a_plugin_the_colors_of_the_wizard()
        {
            own.SetTheme("Dark");
            string question = Encoding.UTF8.GetString(Convert.FromBase64String(Run("echo").Text));
            Assert.Equal("Dark", (string)JObject.Parse(question)["theme"]);
        }

        [Fact]
        public void Tells_a_plugin_which_systems_a_person_hides()
        {
            JArray Ask() => (JArray)JObject.Parse(Echo())["hiddenSystems"];
            Assert.Empty(Ask());
            DeploymentSystems.Show(own, DeploymentSystems.Bmc, false);
            Assert.Equal("BMC", (string)Assert.Single(Ask()));
        }

        [Fact]
        public void Writes_the_report_that_comes_with_the_tool()
        {
            Publish();
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Plugins", "Packager.StatusReport");
            guard.IsAdmin = true;
            Plugin plugin = store.Approve(folder, Plugin.Read(folder).GetFingerprint());
            guard.IsAdmin = false;
            PluginAction action = plugin.Manifest.FindAction("all");
            var run = new PluginRun(packages, own, plugin, action,
                PluginRun.ListChosen(packages, action, new SavedPackage[0]), guard, AddToLog);
            PluginAnswer page = run.Continue(NoAnswers, progress.Add, CancellationToken.None);
            Assert.Equal("Package status", page.Title);

            string reports = Path.Combine(Root, "Reports");
            FileStore.CreateFolder(reports);
            Dictionary<string, string> answers = page.Fields.ToDictionary(field => field.Key, field => field.Value);
            answers["folder"] = reports;
            PluginAnswer done = run.Continue(answers, progress.Add, CancellationToken.None);
            Assert.True(done.Result == "success", done.Title + " " + done.Text + string.Join(" ", log));
            string report = File.ReadAllText(Assert.Single(Directory.GetFiles(reports, "*.csv")));
            Assert.Contains(App, report);
            Assert.Contains("S\u00e4mple", report);
        }

        // ----- What it keeps -----

        [Fact]
        public void Keeps_values_with_the_version_it_was_started_for()
        {
            Publish();
            Assert.Equal("Had", Run("save").Title);
            Assert.Equal("Had T-1", Run("save").Title);
            string home = packages.GetBuilt("Applications", App);
            PackageRecord record = PackageRecord.Open(home);
            Assert.Equal("T-1", (string)record.Live.GetPluginValues(Id)["ticket"]);
            Assert.Empty(record.Live.GetPluginValues("Other.Plugin"));
            Assert.Equal("Helper saved: ticket", record.History[0].Note);

            PluginAnswer other = Run("saveOther");
            Assert.Equal("warning", other.Result);
            Assert.Contains("not saved", other.Text);
            Assert.Single(PackageRecord.Open(home).Versions);
        }

        [Fact]
        public void Keeps_the_settings_of_everyone_and_of_one_person_apart()
        {
            Plugin plugin = Approve("echo");
            var settings = new PluginSettings(packages, own);
            settings.Save(plugin, new Dictionary<string, string> { ["mode"] = "fast", ["count"] = "3" });
            Assert.Equal("fast", settings.Read(plugin)["mode"]);
            Assert.Equal("3", settings.Read(plugin)["count"]);
            var others = new PluginSettings(packages, new UserSettings(Path.Combine(Root, "Other")));
            Assert.Equal("fast", others.Read(plugin)["mode"]);
            Assert.Equal("", others.Read(plugin)["count"]);
            Assert.Throws<PackageException>(() => settings.Save(plugin,
                new Dictionary<string, string> { ["count"] = "many" }));

            Assert.True(PluginSettings.IsOn(own, Id));
            PluginSettings.TurnOn(own, Id, false);
            Assert.False(PluginSettings.IsOn(own, Id));
            Assert.Equal("3", settings.Read(plugin)["count"]);
            PluginSettings.TurnOn(own, Id, true);
            Assert.True(PluginSettings.IsOn(own, Id));
        }
    }
}
