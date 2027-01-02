using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Packaging.Files;
using Packaging.Packages;
using Packaging.Wizard;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>Windows Sandbox itself doesn't run here. These test what goes in and what comes out.</summary>
    public class SandboxTests : TemporaryFolder
    {
        [Fact]
        public void Lets_the_sandbox_write_only_the_results()
        {
            string own = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Sandbox", "Packager.wsb");
            XElement settings = SandboxRun.FillSettings(XElement.Load(own), @"C:\Work\Job", @"C:\A & B\Input",
                @"C:\Work\Result");
            // The text has to survive being a file.
            settings = XElement.Parse(settings.ToString());
            Assert.Equal("Configuration", settings.Name);
            Assert.Equal("Disable", (string)settings.Element("Networking"));
            Assert.Equal("Disable", (string)settings.Element("ClipboardRedirection"));
            XElement[] folders = settings.Element("MappedFolders").Elements("MappedFolder").ToArray();
            Assert.Equal(new[] { @"C:\Work\Job", @"C:\A & B\Input", @"C:\Work\Result" },
                folders.Select(folder => (string)folder.Element("HostFolder")));
            Assert.Equal(new[] { "true", "true", "false" },
                folders.Select(folder => (string)folder.Element("ReadOnly")));
            Assert.Contains(@"C:\Packager\Job\Invoke-SandboxJob.ps1",
                (string)settings.Element("LogonCommand").Element("Command"));
        }

        [Fact]
        public void Gives_only_a_download_a_network_and_a_place_for_its_files()
        {
            string own = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Sandbox", "Packager.wsb");
            XElement settings = SandboxRun.FillSettings(XElement.Load(own), @"C:\Work\Job", @"C:\Work\Installer",
                @"C:\Work\Result", @"C:\Prepared\1");
            Assert.Equal("Enable", (string)settings.Element("Networking"));
            XElement[] folders = settings.Element("MappedFolders").Elements("MappedFolder").ToArray();
            Assert.Equal(new[] { @"C:\Work\Result", @"C:\Prepared\1" }, folders
                .Where(folder => (string)folder.Element("ReadOnly") == "false")
                .Select(folder => (string)folder.Element("HostFolder")));
            Assert.Equal(@"C:\Packager\Files", (string)folders.Last().Element("SandboxFolder"));
        }

        [Fact]
        public void Can_give_an_installer_a_network_and_nothing_else()
        {
            string own = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Sandbox", "Packager.wsb");
            XElement settings = SandboxRun.FillSettings(XElement.Load(own), @"C:\Work\Job", @"C:\Work\Package",
                @"C:\Work\Result", hasNetwork: true);
            Assert.Equal("Enable", (string)settings.Element("Networking"));
            Assert.Equal(new[] { "true", "true", "false" }, settings.Element("MappedFolders")
                .Elements("MappedFolder").Select(folder => (string)folder.Element("ReadOnly")));
        }

        [Fact]
        public void Finds_a_link_that_a_program_left_in_its_files()
        {
            string files = Path.Combine(Root, "Files");
            string outside = Path.Combine(Root, "Outside");
            Directory.CreateDirectory(Path.Combine(files, "inner"));
            Directory.CreateDirectory(outside);
            File.WriteAllText(Path.Combine(files, "inner", "a.txt"), "a");
            Assert.Equal("", SandboxRun.FindLink(files));
            string link = Path.Combine(files, "inner", "link");
            var start = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + outside + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true
            };
            using (Process process = Process.Start(start)) { process.WaitForExit(); }
            Assert.True(Directory.Exists(link), "Windows made no link");
            Assert.Equal(link, SandboxRun.FindLink(files));
            Directory.Delete(link);
        }

        private SandboxResult Read(string json)
        {
            string file = Path.Combine(Root, "Result.json");
            FileStore.WriteText(file, json);
            return SandboxRun.ReadResult(file);
        }

        [Fact]
        public void Tells_how_the_test_went()
        {
            // What Invoke-SandboxJob.ps1 writes.
            const string install = "{\"title\":\"Install\",\"exitCode\":3010,\"passed\":true,"
                + "\"expected\":\"0 or 1641 or 1707 or 3010\",\"seconds\":12}";
            const string detect = "{\"title\":\"Detected after the install\",\"exitCode\":1,\"passed\":false,"
                + "\"expected\":\"0\",\"seconds\":2}";
            const string apps = "],\"apps\":[{\"name\":\"Sample App\",\"version\":\"1.2\",\"publisher\":\"\"}]}";
            SandboxResult passed = Read("{\"error\":\"\",\"steps\":[" + install + apps);
            WizardResult good = PackageWindow.GetTestResult("A.B", passed);
            Assert.Equal(ResultState.Success, good.State);
            Assert.Contains("Sample App, 1.2", good.Text);
            SandboxResult failed = Read("{\"error\":\"\",\"steps\":[" + install + "," + detect + apps);
            WizardResult bad = PackageWindow.GetTestResult("A.B", failed);
            Assert.Equal(ResultState.Error, bad.State);
            Assert.Contains("Failed: Detected after the install, exit code 1 instead of 0", bad.Text);
            Assert.Equal(Root, failed.Folder);
            Assert.Contains("no disk", PackageWindow.GetTestResult("A.B", Read("{\"error\":\"no disk\"}")).Text);
            // Nothing ran, so nothing passed.
            Assert.Equal(ResultState.Error, PackageWindow.GetTestResult("A.B", Read("{}")).State);
        }

        [Fact]
        public void Tells_what_the_installer_answered()
        {
            const string first = "{\"error\":\"\",\"tries\":[{\"argument\":\"/?\",\"text\":\"Welcome\","
                + "\"exitCode\":null,\"isHelp\":false}";
            WizardResult nothing = PackageWindow.DescribeHelp("a.exe", Read(first + "]}"));
            Assert.Equal(ResultState.Warning, nothing.State);
            Assert.Contains("Welcome", nothing.Text);
            WizardResult help = PackageWindow.DescribeHelp("a.exe", Read(first
                + ",{\"argument\":\"/help\",\"text\":\"/S is silent\",\"exitCode\":0,\"isHelp\":true}]}"));
            Assert.Equal("/S is silent", help.Text);
            Assert.Contains("/help", help.Heading);
        }

        [Fact]
        public void Waits_for_a_result_that_is_still_in_use()
        {
            string file = Write("Result.json", "{\"error\":\"no disk\"}");
            HoldForAMoment(file);
            Assert.Equal("no disk", SandboxRun.ReadResult(file).Error);
        }

        [Theory]
        [InlineData("")]
        [InlineData("not json")]
        [InlineData("[1]")]
        public void Does_not_trust_what_comes_out(string text)
        {
            Assert.Throws<PackageException>(() => Read(text));
        }
    }
}
