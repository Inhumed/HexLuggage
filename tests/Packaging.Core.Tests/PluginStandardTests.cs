using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Packages;
using Packaging.Plugins;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>The starter plugin and the finished ones, through the real tool. See docs/plugin-standard.md.</summary>
    public class PluginStandardTests : TemporaryFolder
    {
        private static readonly string ToolFolder = AppDomain.CurrentDomain.BaseDirectory;

        private readonly List<string> log = new List<string>();

        [Fact]
        public void Runs_the_starter_from_the_first_page_to_the_result()
        {
            PackagesFolder packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            PublishSample(packages);
            string reports = Path.Combine(Root, "Reports");
            Directory.CreateDirectory(reports);

            Plugin plugin = Plugin.Read(Path.Combine(ToolFolder, "SamplePlugins", "Sample.Starter"));
            PluginAction action = plugin.Manifest.FindAction("count");
            var run = new PluginRun(packages, new UserSettings(Path.Combine(Root, "Own")), plugin, action,
                PluginRun.ListChosen(packages, action, new SavedPackage[0]), new PluginTests.TestGuard(), AddToLog);
            PluginAnswer Continue(string folder) => run.Continue(new Dictionary<string, string>
            {
                ["folder"] = folder
            }, delegate { }, CancellationToken.None);

            Assert.Equal("Count the packages", Continue("").Title);
            Assert.Equal(PluginAnswerKind.Problems, Continue(Path.Combine(Root, "missing")).Kind);
            Assert.Equal("_Write 1 file", Continue(reports).Button);
            Assert.Empty(Directory.GetFiles(reports));
            PluginAnswer done = Continue(reports);
            Assert.True(done.Result == "success", done.Title + " " + done.Text + string.Join(" ", log));
            Assert.Contains("\"Published\",\"1\"", File.ReadAllText(Assert.Single(Directory.GetFiles(reports))));
            Assert.Contains("Info Sample.Starter: Wrote a file with 1 rows", log);
        }

        // The tool refuses an answer in another form than its own, and only Windows PowerShell 5.1 shows some of those
        // mistakes. So each first page is asked for here, with nothing at all and with one app.
        [Theory]
        [InlineData("Plugins", "Packager.Metrics", "show")]
        [InlineData("Plugins", "Packager.Metrics", "trends")]
        [InlineData("Plugins", "Packager.Metrics", "report")]
        [InlineData("Plugins", "Packager.Metrics", "dashboard")]
        [InlineData("Plugins", "Packager.Metrics", "save")]
        [InlineData("Plugins", "Packager.Metrics", "schedule")]
        [InlineData("Plugins", "Packager.StatusReport", "all")]
        [InlineData("SamplePlugins", "Sample.Numbers", "intune")]
        [InlineData("SamplePlugins", "Sample.Numbers", "holes")]
        public void The_tool_takes_the_first_answer_of_each_script(string folder, string name, string action)
        {
            PackagesFolder packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            Assert.NotEqual("error", Ask(packages, folder, name, action).Answer.Result);
            PublishSample(packages);
            Assert.NotEqual("error", Ask(packages, folder, name, action).Answer.Result);
        }

        [Theory]
        [InlineData("report")]
        [InlineData("dashboard")]
        public void Writes_each_web_page_of_Metrics_through_the_tool(string action)
        {
            PackagesFolder packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            PublishSample(packages);
            string pages = Path.Combine(Root, "Pages");
            Directory.CreateDirectory(pages);
            (PluginRun run, PluginAnswer first) = Ask(packages, "Plugins", "Packager.Metrics", action);
            Dictionary<string, string> answers = first.Fields.ToDictionary(field => field.Key, field => field.Value);
            answers["folder"] = pages;
            PluginAnswer done = run.Continue(answers, delegate { }, CancellationToken.None);
            Assert.True(done.Result == "success", done.Title + " " + done.Text + string.Join(" ", log));
            Assert.Contains("</html>", File.ReadAllText(Assert.Single(Directory.GetFiles(pages))));
        }

        private (PluginRun Run, PluginAnswer Answer) Ask(PackagesFolder packages, string folder, string name, string id)
        {
            Plugin plugin = Plugin.Read(Path.Combine(ToolFolder, folder, name));
            PluginAction action = plugin.Manifest.FindAction(id);
            var run = new PluginRun(packages, new UserSettings(Path.Combine(Root, "Own")), plugin, action,
                PluginRun.ListChosen(packages, action, new SavedPackage[0]), new PluginTests.TestGuard(), AddToLog);
            return (run, run.Continue(new Dictionary<string, string>(), delegate { }, CancellationToken.None));
        }

        private void PublishSample(PackagesFolder packages)
        {
            var wrapper = new WrapperFiles(Path.Combine(ToolFolder, "Package"));
            new PackageBuilder(packages, wrapper).BuildPlain(PlainSource.Read(Write("Set-Sample.ps1", "'x'")),
                new PackageOptions
                {
                    Use = PackageUse.Plain, Name = "Sample.Script", AppName = "Sample", AppVersion = "1.0"
                });
            new PackagePublisher(packages, new PackageChecker(wrapper)).Publish("Applications", "Sample.Script",
                "2020-01-01");
        }

        private void AddToLog(string level, string line)
        {
            lock (log) { log.Add(level + " " + line); }
        }

        [Fact]
        public void Asks_for_the_installer_first()
        {
            Plugin plugin = Plugin.Read(Path.Combine(ToolFolder, "Plugins", "Packager.PrepareInstaller"));
            PluginAnswer page = new PluginProcess(plugin, AddToLog).Ask(new JObject
            {
                ["protocol"] = 1, ["action"] = plugin.Manifest.Actions[0].Id, ["step"] = 1,
                ["settings"] = new JObject(), ["answers"] = new JObject(), ["state"] = ""
            }, delegate { }, CancellationToken.None);
            Assert.Equal(PluginAnswerKind.Page, page.Kind);
        }

        [Theory]
        [InlineData("Packager.PrepareInstaller")]
        [InlineData("Packager.CveLookup")]
        [InlineData("Packager.AppDiscovery")]
        [InlineData("Packager.VersionCheck")]
        [InlineData("Packager.LogCollector")]
        [InlineData("Packager.Notifications")]
        [InlineData("Packager.JiraTickets")]
        [InlineData("Packager.InstallChanges")]
        [InlineData("Packager.HexHerald")]
        [InlineData("Packager.ImportPackages")]
        public void Ends_with_2_when_it_can_not_read_the_question(string name)
        {
            Plugin plugin = Plugin.Read(Path.Combine(ToolFolder, "Plugins", name));
            using (Process process = Process.Start(new ProcessStartInfo(
                Path.Combine(plugin.Folder, plugin.Manifest.Run))
            {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardError = true
            }))
            {
                process.StandardInput.Write("no question");
                process.StandardInput.Close();
                Assert.StartsWith("Error: The question could not be read.", process.StandardError.ReadToEnd());
                process.WaitForExit();
                Assert.Equal(2, process.ExitCode);
            }
        }

        [Fact]
        public void Brings_the_documents_and_the_shared_module_with_each_plugin()
        {
            string[] folders = new[] { "Plugins", "SamplePlugins" }.SelectMany(name =>
                Directory.GetDirectories(Path.Combine(ToolFolder, name))).ToArray();
            Assert.Equal(14, folders.Length);
            foreach (string folder in folders)
            {
                Plugin plugin = Plugin.Read(folder);
                Assert.NotEmpty(ChangeNotes.Read(plugin));
                Assert.True(File.Exists(Path.Combine(folder, "README.md")), folder);
                bool isScript = Directory.GetFiles(folder, "*.ps1").Length > 0;
                Assert.Equal(isScript, File.Exists(Path.Combine(folder, "Packager.Plugin.psm1")));
            }
        }
    }
}
