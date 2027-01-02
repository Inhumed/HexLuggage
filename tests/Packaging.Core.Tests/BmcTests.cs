using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Delivery;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;
using Packaging.Wizard;
using Xunit;

namespace Packaging.Tests
{
    public class BmcTests : TemporaryFolder
    {
        private const string Type = "Applications";
        private const string Name = "Sample.App";
        private const string Secret = "credentials.xml";
        private const string Hash = "0123456789abcdef0123456789abcdef";

        private static readonly WrapperFiles Wrapper =
            new WrapperFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Package"));

        private readonly PackagesFolder packages;
        private readonly PackagePublisher publisher;

        public BmcTests()
        {
            packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            publisher = new PackagePublisher(packages, new PackageChecker(Wrapper));
        }

        private string Home => packages.GetBuilt(Type, Name);
        private string Output => Path.Combine(Home, "Current", Name + "_bmc");
        private string Exchange => Path.Combine(packages.Path, "Checksums");

        private void PublishApp(string version, string name = Name, bool skipInstalled = false,
            PackageOptions options = null)
        {
            string file = Path.Combine(Root, "setup.exe");
            File.WriteAllText(file, "installer " + version);
            var info = new InstallerInfo
            {
                Kind = options?.AllowRepair == true ? InstallerKind.Msi : InstallerKind.Nsis,
                Path = file, FileName = "setup.exe", Name = Finding.From("Sample App", "test"), Version = Finding.From(version, "test"),
                Publisher = Finding.From("Sample Inc.", "test"), Signature = Signature.Read(file)
            };
            var source = new Source { Outer = info, Main = info, Facts = info, Version = info.Version };
            if (options?.RemoveAfterRun.Count > 0)
            {
                source.Folder = Path.Combine(Root, "Download");
                Directory.CreateDirectory(source.Folder);
                info.Path = Path.Combine(source.Folder, "setup.exe");
                File.Copy(file, info.Path, true);
                File.WriteAllText(Path.Combine(source.Folder, Secret), "fake secret");
                source.Files = new[] { "setup.exe", Secret };
            }
            options = options ?? new PackageOptions { Name = name, SkipInstalled = skipInstalled };
            new PackageBuilder(packages, Wrapper).Build(source, PackagePlan.Create(source, options), replace: true);
            publisher.Publish(Type, name, "");
        }

        private BmcResult Make() => new BmcBuilder(packages).Build(Type, Name);

        private DateTime LiveSince => PackageRecord.Open(Home).LiveSince;

        /// <summary>Does what the script does, with this answer.</summary>
        private void Answer(DateTime publishedAt, Action<JObject> change = null)
        {
            var entry = new JObject
            {
                ["status"] = "Found", ["checksum"] = Hash, ["zipName"] = Name + ".zip", ["fileCount"] = 16,
                ["sizeKb"] = 1500, ["compressedKb"] = 1400, ["hashVerified"] = true, ["message"] = "Because.",
                ["publishedUtc"] = publishedAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.0000000Z")
            };
            change?.Invoke(entry);
            Directory.CreateDirectory(Exchange);
            File.WriteAllText(Path.Combine(Exchange, BmcChecksums.AnswerName),
                new JObject { ["packages"] = new JObject { [Name + ".cst"] = entry } }.ToString());
        }

        private static string FindValue(XDocument rule, string label, int step)
        {
            return rule.Descendants("PARAMETER").Where(entry => entry.Element("StepParamLabel").Value == label)
                .ElementAt(step - 1).Element("StepParamValue").Value;
        }

        private static string FindAttribute(XDocument rule, string name)
        {
            return rule.Descendants("ATTRIBUTE").Last(entry => (string)entry.Attribute("name") == name).Value;
        }

        [Fact]
        public void Asks_for_the_checksum_first_and_then_makes_a_rule_for_each_action()
        {
            PublishApp("1.0");
            BmcResult first = Make();
            Assert.False(first.IsMade);
            Assert.Equal(ChecksumState.Missing, first.Checksum.State);
            Assert.Contains("No script", Assert.Single(first.Warnings));
            Assert.False(Directory.Exists(Output));

            Answer(LiveSince);
            BmcResult result = Make();
            Assert.Equal(Output, result.Folder);
            Assert.Equal(new[] { "[Install] Sample.App", "[Uninstall] Sample.App", "[Detect] Sample.App" },
                result.Rules.Select(rule => rule.Name));
            XDocument install = XDocument.Load(Path.Combine(Output, "BMC-OpRule-Install-Sample.App.xml"));
            Assert.Equal("powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "
                + "\"C:\\Install\\Applications\\Sample.App\\Invoke-Package.ps1\" -Action Install -Execute",
                FindValue(install, "_DB_STEPPARAM_PROGRAMPATH_", 1));
            Assert.Equal("0, 1641, 1707, 3010", FindValue(install, "_DB_STEPPARAM_VALIDERETURNCODE_", 2));
            Assert.Equal(Hash, FindValue(install, "_DB_STEPPARAM_PKGCHECKSUM_", 1));
            Assert.Equal(Hash, FindAttribute(install, "_DB_ATTR_PKG_CHECKSUM_"));
            Assert.Equal("Sample.App.zip", FindAttribute(install, "_DB_ATTR_ARCHNAME_"));
            Assert.Equal("1400", FindAttribute(install, "_DB_ATTR_PKG_SIZE_COMPRESSED_"));
            XDocument detect = XDocument.Load(Path.Combine(Output, "BMC-OpRule-Detect-Sample.App.xml"));
            Assert.Equal("0", FindValue(detect, "_DB_STEPPARAM_VALIDERETURNCODE_", 2));
            string[] files = Directory.GetFiles(Output);
            Assert.Equal(3, files.Length);
            Assert.All(files, file => Assert.DoesNotContain("{{", File.ReadAllText(file)));
            // The comments are ours, and BMC never saw a rule with one.
            Assert.All(files, file => Assert.DoesNotContain("<!--", File.ReadAllText(file)));
        }

        [Fact]
        public void Never_uses_the_checksum_of_another_version()
        {
            PublishApp("1.0");
            DateTime first = LiveSince;
            Answer(first);
            Assert.True(Make().IsMade);
            System.Threading.Thread.Sleep(1100);
            PublishApp("2.0");
            Assert.Equal(ChecksumState.Stale, Make().Checksum.State);
            Assert.False(Directory.Exists(Output));

            // BMC packs the package again after a rollback, so the first checksum doesn't count any more.
            System.Threading.Thread.Sleep(1100);
            publisher.Rollback(Type, Name, "1.0", "");
            Assert.False(Directory.Exists(Output));
            Assert.Equal(ChecksumState.Stale, Make().Checksum.State);
            Assert.True(LiveSince > first);
            Answer(LiveSince);
            Assert.True(Make().IsMade);
        }

        [Theory]
        [InlineData("status", "Mismatch")]
        [InlineData("status", "Waiting")]
        [InlineData("checksum", "")]
        [InlineData("hashVerified", false)]
        public void Refuses_a_checksum_that_the_script_is_not_sure_of(string key, object value)
        {
            PublishApp("1.0");
            Answer(LiveSince, entry => entry[key] = JToken.FromObject(value));
            BmcResult result = Make();
            Assert.Equal(ChecksumState.Refused, result.Checksum.State);
            Assert.Contains("Because.", result.Checksum.Text);
            Assert.False(result.IsMade);
        }

        [Fact]
        public void Keeps_what_others_asked_for()
        {
            PublishApp("1.0");
            Directory.CreateDirectory(Exchange);
            string file = Path.Combine(Exchange, BmcChecksums.RequestName);
            const string other = "{ \"name\": \"Other.App.cst\", \"publishedUtc\": \"2026-12-29T20:16:20Z\" }";
            File.WriteAllText(file, "{ \"schemaVersion\": \"1.0.0\", \"extra\": 1, \"packages\": [ " + other + " ] }");
            Make();
            Make();
            string text = File.ReadAllText(file);
            Assert.Contains("\"2026-12-29T20:16:20Z\"", text);
            JObject request = JObject.Parse(text);
            Assert.Equal(1, (int)request["extra"]);
            Assert.Equal("Refresh", (string)request["status"]);
            Assert.Equal(new[] { "Other.App.cst", "Sample.App.cst" },
                request["packages"].Select(entry => (string)entry["name"]));
        }

        [Theory]
        [InlineData(1, "")]
        [InlineData(2, "")]
        [InlineData(30, "doesn't seem to run")]
        public void Warns_when_the_script_does_not_run(int minutesAgo, string expected)
        {
            Directory.CreateDirectory(Exchange);
            var status = new JObject
            {
                ["lastCheckUtc"] = DateTime.UtcNow.AddMinutes(-minutesAgo).ToString("o"), ["intervalSeconds"] = 60
            };
            File.WriteAllText(Path.Combine(Exchange, BmcChecksums.StatusName), status.ToString());
            string problem = new BmcChecksums(BmcSettings.Read(packages)).GetScriptProblem();
            Assert.True(expected.Length == 0 ? problem.Length == 0 : problem.Contains(expected), problem);
        }

        [Fact]
        public void Waits_for_an_answer_that_is_still_in_use()
        {
            Directory.CreateDirectory(Exchange);
            string file = Path.Combine(Exchange, BmcChecksums.StatusName);
            File.WriteAllText(file, "{ \"lastCheckUtc\": \"2026-01-01T00:00:00Z\", \"intervalSeconds\": 60 }");
            HoldForAMoment(file);
            Assert.Contains("doesn't seem to run", new BmcChecksums(BmcSettings.Read(packages)).GetScriptProblem());
        }

        [Fact]
        public void Makes_a_rule_for_repair_when_the_package_allows_it()
        {
            PublishApp("1.0", options: new PackageOptions
            {
                Name = Name, AllowRepair = true, RefuseWhenOpen = "sample",
                Start = new StartConditions { RetryHours = 2, RetryDays = 1 }
            });
            Assert.Equal("Run it while the execution fails, every 2 hours, with an end date 1 day after the start",
                Make().Schedule);
            Assert.Equal(new[] { "Install", "Uninstall", "Repair", "Detect" },
                Make().Rules.Select(rule => rule.Name.Substring(1, rule.Name.IndexOf(']') - 1)));
            SavedPackage saved = DeliveryFiles.FindLive(packages, Type, Name);
            Assert.True(saved.ReadOptions().AllowRepair);
            Assert.Equal("sample", saved.ReadOptions().RefuseWhenOpen);
        }

        [Fact]
        public void Names_the_links_that_a_person_has_to_make()
        {
            PublishApp("1.0");
            PublishApp("3.0", "Sample.Runtime");
            PublishApp("4.0", "Sample.Library", skipInstalled: true);
            DeliveryChoices choices = DeliveryChoices.Read(packages, Type, Name);
            choices.Set("dependencies", "Sample.Runtime;Sample.Library");
            choices.Set("extraArguments", "-InstallPath \"D:\\Apps & more\"");
            choices.Set("returnCodes", "17=softReboot;18=retry");
            choices.Save(packages, Type, Name);
            Answer(LiveSince);
            BmcResult result = Make();
            Assert.Equal("[Install] Sample.App needs [Install] Sample.Runtime", result.Links[0]);
            Assert.Equal(2, result.Links.Count);
            Assert.Contains("Sample.Runtime installs again", Assert.Single(result.Warnings));
            XDocument install = XDocument.Load(Path.Combine(Output, "BMC-OpRule-Install-Sample.App.xml"));
            Assert.EndsWith("-Execute -InstallPath \"D:\\Apps & more\"",
                FindValue(install, "_DB_STEPPARAM_PROGRAMPATH_", 1));
            Assert.Equal("0, 17, 1641, 1707, 3010", FindValue(install, "_DB_STEPPARAM_VALIDERETURNCODE_", 2));
        }

        [Theory]
        [InlineData(false, false, null, "D:\\Deploy")]
        [InlineData(false, false, "yes", "D:\\Closed")]
        [InlineData(true, false, null, "D:\\Closed")]
        [InlineData(true, false, "no", "D:\\Deploy")]
        [InlineData(true, true, null, "D:\\Deploy")]
        public void Puts_a_package_with_a_secret_in_the_folder_that_users_can_not_open(bool hasSecret, bool asUser,
            string answer, string expected)
        {
            PublishApp("1.0", options: new PackageOptions
            {
                Name = Name, InstallAsUser = asUser, RemoveAfterRun = hasSecret ? new[] { Secret } : new string[0]
            });
            BmcSettings.Read(packages).Save(@"D:\Deploy", @"D:\Closed", "");
            Choose("closedFolder", answer ?? "");
            BmcResult result = Make();
            string target = expected + @"\Applications\Sample.App";
            Assert.Equal(target, result.Target);
            Assert.All(result.Rules, rule => Assert.Contains("\"" + target + "\\Invoke-Package.ps1\"", rule.Command));
            Assert.Contains(target, PackageCommands.GetText(packages, DeliveryFiles.FindLive(packages, Type, Name),
                DeploymentSystems.Every));
        }

        [Fact]
        public void Refuses_the_closed_folder_when_something_runs_as_the_signed_in_user()
        {
            PublishApp("1.0", options: new PackageOptions { Name = Name, InstallAsUser = true });
            Choose("closedFolder", "yes");
            var error = Assert.Throws<PackageException>(() => Make());
            Assert.Contains("runs as the signed-in user, who can't open that folder", error.Message);
            AssignmentTests.OnScreen(() =>
            {
                var tabs = new TabControl();
                var form = new DeliveryForm(tabs, true, "Bmc");
                var choices = DeliveryChoices.Read(packages, Type, Name);
                var answers = new DeliveryAnswers(DeliveryFiles.FindLive(packages, Type, Name), choices,
                    DeliveryDefaults.Read(packages));
                form.Show(PackageUse.Wrapper, answers);
                TabItem tab = tabs.Items.Cast<TabItem>().Single(item => (string)item.Header == "Program");
                var box = (CheckBox)AssignmentTests.Look((FrameworkElement)tab.Content, "BmcClosedFolderCheck");
                Assert.True(form.IsTicked("closedFolder"));
                Assert.False(form.Read(answers));
                int changes = 0;
                form.Ticked += () => changes++;
                box.IsChecked = false;
                Assert.Equal(1, changes);
                box.IsChecked = true;
                Assert.Equal(2, changes);
                box.IsChecked = false;
                Assert.False(form.IsTicked("closedFolder"));
                Assert.True(form.Read(answers));
                Assert.Null(choices.Find("closedFolder"));
            });
        }

        [Fact]
        public void Says_that_the_closed_folder_leaves_out_the_check_for_a_presentation()
        {
            var start = new StartConditions { WaitMinutes = 30, Busy = new[] { StartConditions.Presentation } };
            PublishApp("1.0", options: new PackageOptions { Name = Name, Start = start });
            Assert.DoesNotContain(Make().Warnings, warning => warning.Contains("presentation"));
            Choose("closedFolder", "yes");
            Assert.Contains(Make().Warnings, warning => warning.StartsWith("The check for a presentation"));
        }

        private void Choose(string key, string value)
        {
            DeliveryChoices choices = DeliveryChoices.Read(packages, Type, Name);
            choices.Set(key, value);
            choices.Save(packages, Type, Name);
        }

        [Fact]
        public void Runs_the_commands_of_a_package_without_the_wrapper_in_its_folder()
        {
            string path = Write("Deploy.ps1", "content");
            var options = new PackageOptions { Use = PackageUse.Plain, Name = Name, AppVersion = "1.0" };
            new PackageBuilder(packages, Wrapper).BuildPlain(PlainSource.Read(path), options);
            publisher.Publish(Type, Name, "");
            BmcSettings.Read(packages).Save(@"D:\Deploy", @"D:\Closed", "");
            Assert.Throws<PackageException>(() => Make());

            DeliveryChoices choices = DeliveryChoices.Read(packages, Type, Name);
            choices.Set("installCommand", "powershell.exe -File Deploy.ps1");
            choices.Save(packages, Type, Name);
            BmcRule rule = Assert.Single(Make().Rules);
            Assert.Equal("cmd.exe /d /s /c \"cd /d \"D:\\Deploy\\Applications\\Sample.App\" && powershell.exe -File "
                + "Deploy.ps1\"", rule.Command);
        }

        [Theory]
        [InlineData("Install", "D:\\Closed", "")]
        [InlineData("C:\\", "D:\\Closed", "")]
        [InlineData("C:\\In\"stall", "D:\\Closed", "")]
        [InlineData("%SystemDrive%\\Install", "D:\\Closed", "")]
        [InlineData("C:\\Install", "Closed", "")]
        [InlineData("C:\\Install", "C:\\install\\", "")]
        [InlineData("C:\\Install", "C:\\Install\\Closed", "")]
        [InlineData("C:\\Closed\\Install", "C:\\Closed", "")]
        [InlineData("C:\\Install", "D:\\Closed", "Checksums")]
        public void Refuses_a_folder_that_can_not_work(string installFolder, string closedFolder,
            string checksumFolder)
        {
            BmcSettings settings = BmcSettings.Read(packages);
            Assert.Throws<PackageException>(() => settings.Save(installFolder, closedFolder, checksumFolder));
        }

        [Fact]
        public void Keeps_the_settings_for_everybody()
        {
            BmcSettings.Read(packages).Save("C:\\Deploy\\", "C:\\DeployClosed\\",
                "\\\\server\\share\\Checksums");
            BmcSettings read = BmcSettings.Read(PackagesFolder.Open(packages.Path));
            Assert.Equal("C:\\Deploy", read.InstallFolder);
            Assert.Equal("C:\\DeployClosed", read.ClosedFolder);
            Assert.Equal("\\\\server\\share\\Checksums", read.ChecksumPath);
        }
    }
}
