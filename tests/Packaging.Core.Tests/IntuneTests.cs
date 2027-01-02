using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Packaging.Delivery;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;
using Packaging.Wizard;
using Xunit;

namespace Packaging.Tests
{
    public class IntuneTests : TemporaryFolder
    {
        private const string Type = "Applications";
        private const string Name = "Sample.App";
        private const string ToolName = "Sample.PackingTool";

        private static readonly WrapperFiles Wrapper =
            new WrapperFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Package"));

        private readonly PackagesFolder packages;
        private readonly PackagePublisher publisher;
        // What the stand-in for Microsoft's program puts in its file.
        private string madeSetupFile;
        private string madeMore = "";

        public IntuneTests()
        {
            packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            publisher = new PackagePublisher(packages, new PackageChecker(Wrapper));
        }

        private string Home => packages.GetBuilt(Type, Name);
        private string Output => Path.Combine(Home, "Current", Name + "_intune");

        private void PublishApp(string version, string name = Name, StartConditions start = null)
        {
            string file = Path.Combine(Root, "setup.exe");
            File.WriteAllText(file, "installer " + version);
            var info = new InstallerInfo
            {
                Kind = InstallerKind.Nsis, Path = file, FileName = "setup.exe",
                Name = Finding.From("Sample App", "test"), Version = Finding.From(version, "test"),
                Publisher = Finding.From("Sample Inc.", "test"), Signature = Signature.Read(file)
            };
            var source = new Source { Outer = info, Main = info, Facts = info, Version = info.Version };
            PackagePlan plan = PackagePlan.Create(source, new PackageOptions
            {
                Name = name, TimeoutMinutes = 90, RefuseWhenOpen = "sample", Start = start ?? new StartConditions()
            });
            new PackageBuilder(packages, Wrapper).Build(source, plan, replace: true);
            publisher.Publish(Type, name, "");
        }

        private void PublishPlain(PackageUse use, string name, string file)
        {
            string path = Write(file, "content");
            var options = new PackageOptions { Use = use, Name = name, AppName = "Sample", AppVersion = "1.0" };
            new PackageBuilder(packages, Wrapper).BuildPlain(PlainSource.Read(path), options);
            publisher.Publish(use == PackageUse.Tool ? "Tools" : Type, name, "");
        }

        private void PublishTool(string name = ToolName)
        {
            PublishPlain(PackageUse.Tool, name, PackingTool.ProgramName);
        }

        private IntuneResult Make(string name = Name)
        {
            var builder = new IntuneBuilder(packages, Wrapper) { RunTool = StandIn };
            return builder.Build(Type, name, "");
        }

        private string StandIn(string program, string arguments)
        {
            Assert.True(File.Exists(program));
            Match given = Regex.Match(arguments, "^-c \"(.+)\" -s \"(.+)\" -o \"(.+)\" -q$");
            Assert.True(File.Exists(Path.Combine(given.Groups[1].Value, given.Groups[2].Value)));
            WritePacked(Path.Combine(given.Groups[3].Value, "x.intunewin"), madeSetupFile ?? given.Groups[2].Value);
            return "";
        }

        private void WritePacked(string path, string setupFile)
        {
            using (ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(
                archive.CreateEntry("IntuneWinPackage/Metadata/Detection.xml").Open()))
            {
                writer.Write("<ApplicationInfo xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\"><SetupFile>" + setupFile
                    + "</SetupFile>" + madeMore + "</ApplicationInfo>");
            }
        }

        private JObject ReadSettings() => JObject.Parse(File.ReadAllText(Path.Combine(Output, "Intune.json")));

        private void Choose(string key, string value, string name = Name)
        {
            DeliveryChoices choices = DeliveryChoices.Read(packages, Type, name);
            choices.Set(key, value);
            choices.Save(packages, Type, name);
        }

        [Fact]
        public void Makes_the_files_and_keeps_them_with_their_version()
        {
            PublishTool();
            PublishApp("1.0");
            IntuneResult result = Make();
            Assert.Equal("1.0-b1", result.Version);
            Assert.Empty(result.Warnings);
            Assert.Equal(Output, result.Folder);
            Assert.EndsWith("-File Invoke-Package.ps1 -Action Install -Execute", result.InstallCommand);
            Assert.Equal(new[] { "Detect.ps1", "Intune.json", Name + ".intunewin" },
                Directory.GetFiles(Output).Select(Path.GetFileName).OrderBy(file => file, StringComparer.Ordinal));
            Assert.Empty(PackageChecker.CheckFiles(Path.Combine(Home, "Current", Name)).Problems);

            // A new version starts without them, and going back brings the old ones.
            PublishApp("2.0");
            Assert.False(Directory.Exists(Output));
            publisher.Rollback(Type, Name, "1.0", "");
            Assert.Equal("1.0", (string)ReadSettings()["app"]["displayVersion"]);
            Assert.Empty(Directory.GetDirectories(Path.Combine(Home, "Current"), "*.new"));
        }

        [Fact]
        public void Fills_in_what_the_package_says_and_keeps_what_was_entered()
        {
            PublishTool();
            PublishApp("1.0");
            Choose("owner", " IT ");
            Choose("featured", "YES");
            Choose("minimumWindows", "11-23h2");
            Choose("extraArguments", "-DesktopShortcut");
            Choose("returnCodes", "17=success; 70021=success");
            Make();
            JObject settings = ReadSettings();
            Assert.Equal("Sample App", (string)settings["app"]["displayName"]);
            Assert.Equal("Sample Inc.", (string)settings["app"]["publisher"]);
            Assert.Equal("IT", (string)settings["app"]["owner"]);
            Assert.True((bool)settings["app"]["isFeatured"]);
            Assert.Equal("Windows11_23H2", (string)settings["requirements"]["minimumSupportedWindowsRelease"]);
            Assert.Equal("x64", (string)settings["requirements"]["allowedArchitectures"]);
            Assert.Null((int?)settings["requirements"]["minimumMemoryInMB"]);
            Assert.Equal(95, (int)settings["program"]["maxRunTimeInMinutes"]);
            Assert.EndsWith(" -Execute -DesktopShortcut", (string)settings["program"]["installCommandLine"]);
            Assert.EndsWith(" -Execute", (string)settings["program"]["uninstallCommandLine"]);
            string GetCode(int code) => (string)settings["program"]["returnCodes"]
                .First(entry => (int)entry["returnCode"] == code)["type"];
            Assert.Equal("softReboot", GetCode(3010));
            Assert.Equal("failed", GetCode(70024));
            Assert.Equal("success", GetCode(70021));
            Assert.Equal("success", GetCode(17));

            // The next version uses the same answers.
            PublishApp("2.0");
            Make();
            Assert.Equal("IT", (string)ReadSettings()["app"]["owner"]);
            Assert.Equal("2.0", (string)ReadSettings()["app"]["displayVersion"]);
        }

        [Fact]
        public void Gives_Intune_the_time_to_wait_and_the_same_free_space()
        {
            PublishTool();
            PublishApp("1.0", start: new StartConditions { WaitMinutes = 60, FreeSpaceMB = 800 });
            Make();
            // An install of at most 90 minutes, the wait, and 5 minutes for our own checks.
            Assert.Equal(155, (int)ReadSettings()["program"]["maxRunTimeInMinutes"]);
            Assert.Equal(800, (int)ReadSettings()["requirements"]["minimumFreeDiskSpaceInMB"]);
            string[] retry = ReadSettings()["program"]["returnCodes"].Where(code => (string)code["type"] == "retry")
                .Select(code => (string)code["returnCode"]).ToArray();
            Assert.Equal(new[] { "1618", "70007", "70022", "70027", "70029", "70031" }, retry);

            Choose("installMinutes", "154");
            Assert.Contains("needs 155 minutes", Assert.Throws<PackageException>(() => Make()).Message);
            Choose("installMinutes", "155");
            Make();
        }

        [Fact]
        public void Refuses_a_wait_that_is_too_long_for_Intune()
        {
            PublishTool();
            PublishApp("1.0", start: new StartConditions { WaitMinutes = 1346, RetryHours = 0 });
            Assert.Contains("1440 at most", Assert.Throws<PackageException>(() => Make()).Message);
        }

        [Theory]
        [InlineData("nothing", "x")]
        [InlineData("featured", "maybe")]
        [InlineData("installMinutes", "1441")]
        [InlineData("installMinutes", "-1")]
        [InlineData("minimumWindows", "7")]
        [InlineData("architectures", "x64;mips")]
        [InlineData("returnCodes", "17")]
        [InlineData("returnCodes", "17=good")]
        [InlineData("informationUrl", "example")]
        [InlineData("dependencies", "Sample")]
        [InlineData("dependencies", "Sample.Runtime=uninstall")]
        [InlineData("detectFile", "sample.exe")]
        [InlineData("detectName", ".*")]
        [InlineData("detectVersion", "new")]
        [InlineData("owner", "a\nb")]
        public void Refuses_a_wrong_answer(string key, string value)
        {
            Assert.Throws<PackageException>(() => new DeliveryChoices().Set(key, value));
        }

        [Fact]
        public void Keeps_only_what_differs_from_the_package()
        {
            PublishApp("1.0");
            var choices = new DeliveryChoices();
            var answers = new DeliveryAnswers(DeliveryFiles.FindLive(packages, Type, Name), choices,
                DeliveryDefaults.Read(packages));
            string own = answers["name"];
            answers.Enter("name", own + " ");
            answers.Enter("featured", "no");
            Assert.False(answers.IsEntered("name") || answers.IsEntered("featured"));
            answers.Enter("name", "Another name");
            Assert.Equal("Another name", answers["name"]);
            // Intune needs a name, so an empty one means the package's own.
            answers.Enter("name", "");
            Assert.Equal(own, answers["name"]);
        }

        [Fact]
        public void Names_every_value_that_can_be_chosen()
        {
            foreach (DeliveryField field in DeliveryField.All)
            {
                Assert.Equal(field.Allowed.Count, field.AllowedTitles.Count);
                Assert.All(field.Allowed, value => Assert.Equal("", field.GetProblem(value)));
            }
        }

        [Fact]
        public void Does_not_overwrite_the_answers_of_somebody_else()
        {
            PublishApp("1.0");
            DeliveryChoices mine = DeliveryChoices.Read(packages, Type, Name);
            Choose("owner", "IT");
            mine.Set("owner", "HR");
            Assert.Throws<PackageException>(() => mine.Save(packages, Type, Name));
            Assert.Equal("IT", DeliveryChoices.Read(packages, Type, Name).Find("owner"));
            Choose("owner", null);
            Assert.Null(DeliveryChoices.Read(packages, Type, Name).Find("owner"));
        }

        [Fact]
        public void Links_to_other_published_packages()
        {
            PublishTool();
            PublishApp("1.0");
            Choose("dependencies", "Sample.Runtime=check");
            Assert.Contains("not published", Assert.Throws<PackageException>(() => Make()).Message);
            PublishApp("3.0", "Sample.Runtime");
            Choose("name", "The runtime", "Sample.Runtime");
            Choose("replaces", "Sample.Runtime=uninstall");
            Make();
            JToken needed = Assert.Single(ReadSettings()["dependencies"]);
            Assert.Equal("The runtime", (string)needed["displayName"]);
            Assert.False((bool)needed["automaticallyInstall"]);
            Assert.True((bool)Assert.Single(ReadSettings()["supersedence"])["uninstallPreviousVersion"]);
            Choose("dependencies", Name);
            Assert.Throws<PackageException>(() => Make());
        }

        /// <summary>A chain: the first package names the second, and so on.</summary>
        private static List<string> CheckChain(string key, int others, string unreadable = "")
        {
            var warnings = new List<string>();
            new IntuneLimits((name, asked) =>
            {
                if (name == unreadable) { throw new PackageException("not published"); }
                int number = int.Parse(name.Substring("App.".Length));
                // The last one names the first two again, so a circle ends and nothing counts twice.
                if (asked != key) { return new string[0]; }
                return number < others ? new[] { "App." + (number + 1) } : new[] { "app.1", "App.2" };
            }, warnings).Check("App.0");
            return warnings;
        }

        [Theory]
        [InlineData("dependencies", 100)]
        [InlineData("replaces", 10)]
        public void Stops_at_the_number_of_linked_apps_that_Intune_takes(string key, int most)
        {
            Assert.Empty(CheckChain(key, most - 1));
            Assert.Contains(most + " other apps", Assert.Single(CheckChain(key, most)));
            string message = Assert.Throws<PackageException>(() => CheckChain(key, most + 1)).Message;
            Assert.Contains("Intune takes " + most + " at most", message);
        }

        [Fact]
        public void Says_which_linked_apps_it_could_not_count()
        {
            Assert.Contains("App.3 is linked to are not counted", CheckChain("replaces", 5, "App.3")[0]);
            Assert.Throws<PackageException>(() => CheckChain("replaces", 5, "App.0"));
        }

        [Fact]
        public void Counts_the_older_version_of_the_package_itself()
        {
            var names = new List<string> { "App.0" };
            var warnings = new List<string>();
            var limits = new IntuneLimits((name, key) =>
                name == "App.0" && key == "replaces" ? names : new List<string>(), warnings);
            names.AddRange(Enumerable.Range(1, 9).Select(number => "App." + number));
            limits.Check("App.0");
            Assert.Single(warnings);
            names.Add("App.10");
            Assert.Throws<PackageException>(() => limits.Check("App.0"));
        }

        [Fact]
        public void Makes_no_files_for_more_linked_apps_than_Intune_takes()
        {
            PublishTool();
            PublishApp("1.0");
            PublishApp("3.0", "Sample.Runtime");
            Choose("dependencies", string.Join(";", Enumerable.Range(1, 100).Select(number => "Sample.N" + number)),
                "Sample.Runtime");
            Choose("dependencies", "Sample.Runtime");
            Assert.Contains("needs 101 other apps", Assert.Throws<PackageException>(() => Make()).Message);
            Assert.False(Directory.Exists(Output));
        }

        [Fact]
        public void Stops_when_the_packing_tool_is_missing_doubled_or_changed()
        {
            PublishApp("1.0");
            Assert.Contains("No published package holds", Assert.Throws<PackageException>(() => Make()).Message);
            PublishTool();
            string program = Path.Combine(packages.GetBuilt("Tools", ToolName), "Current", ToolName,
                PackingTool.ProgramName);
            File.AppendAllText(program, "x");
            Assert.Contains("changed", Assert.Throws<PackageException>(() => Make()).Message);
            publisher.Rollback("Tools", ToolName, "1.0", "");
            Make();
            PublishTool("Other.PackingTool");
            Assert.Contains("More than one", Assert.Throws<PackageException>(() => Make()).Message);
        }

        [Fact]
        public void Refuses_a_file_that_would_make_Intune_use_its_own_commands()
        {
            PublishTool();
            PublishApp("1.0");
            madeMore = "<MsiInfo><MsiProductCode>x</MsiProductCode></MsiInfo>";
            Assert.Contains("MSI", Assert.Throws<PackageException>(() => Make()).Message);
            madeMore = "";
            madeSetupFile = "setup.exe";
            Assert.Contains("setup.exe", Assert.Throws<PackageException>(() => Make()).Message);
            Assert.False(Directory.Exists(Output));
        }

        [Fact]
        public void Refuses_a_live_package_that_was_changed()
        {
            PublishTool();
            PublishApp("1.0");
            File.AppendAllText(Path.Combine(Home, "Current", Name, "README.md"), "x");
            Assert.Throws<PackageException>(() => Make());
        }

        [Fact]
        public void Makes_files_for_scripts_without_the_wrapper()
        {
            const string scripts = "Sample.Scripts";
            PublishTool();
            PublishPlain(PackageUse.Plain, scripts, "Start.ps1");
            Choose("installCommand", "powershell.exe -File Start.ps1", scripts);
            Assert.Contains("uninstallCommand", Assert.Throws<PackageException>(() => Make(scripts)).Message);
            Choose("uninstallCommand", "cmd.exe /c exit 0", scripts);
            Assert.Contains("detectFile", Assert.Throws<PackageException>(() => Make(scripts)).Message);
            Choose("detectFile", @"%ProgramFiles%\Sample\sample.exe", scripts);
            Choose("account", "user", scripts);
            IntuneResult result = Make(scripts);
            JObject settings = JObject.Parse(File.ReadAllText(Path.Combine(result.Folder, "Intune.json")));
            Assert.Equal("Start.ps1", (string)settings["file"]["setupFilePath"]);
            Assert.Equal("user", (string)settings["program"]["runAsAccount"]);
            Assert.Equal(5, settings["program"]["returnCodes"].Count());
            Assert.Equal("sample.exe", (string)settings["detectionRules"][0]["fileOrFolderName"]);
            Choose("installCommand", "msiexec.exe /i other.msi", scripts);
            Assert.Throws<PackageException>(() => Make(scripts));
        }

        [Fact]
        public void Never_offers_a_tool_or_a_build_that_is_not_published()
        {
            PublishTool();
            Assert.Throws<PackageException>(() => DeliveryFiles.FindLive(packages, "Tools", ToolName));
            Assert.Throws<PackageException>(() => DeliveryFiles.FindLive(packages, Type, Name));
        }

        [Theory]
        [InlineData("{ 'file': '%ProgramFiles%\\\\A\\\\a.exe' }", "file", "exists")]
        [InlineData("{ 'file': 'C:\\\\A\\\\a.exe', 'minimumVersion': '1.2' }", "file", "version")]
        [InlineData("{ 'registryKey': 'HKLM\\\\SOFTWARE\\\\A' }", "registry", "exists")]
        [InlineData("{ 'productCode': '{1}' }", "msi", null)]
        [InlineData("{ 'namePattern': '^A' }", "script", null)]
        [InlineData("{ 'file': 'C:\\\\A,B\\\\a.exe' }", "script", null)]
        [InlineData("{ 'registryKey': 'HKLM\\\\A', 'valueName': 'b', 'equals': '1' }", "script", null)]
        public void Uses_the_rules_of_Intune_where_they_do_the_same(string rule, string type, string operation)
        {
            IntuneDetection found = IntuneDetection.Create(JObject.Parse(rule), true, "module");
            Assert.Equal(type, (string)found.Rules[0]["type"]);
            Assert.Equal(operation, (string)found.Rules[0]["operationType"]);
            Assert.Equal(type == "script", found.Script.Length > 0);
        }

        [Fact]
        public void Uses_a_script_when_one_rule_of_several_needs_it_and_refuses_what_it_can_not_do()
        {
            JToken both = JToken.Parse("[{ 'file': 'C:\\\\a.exe' }, { 'file': 'C:\\\\A\\\\a.exe' }]");
            Assert.Equal("script", (string)Assert.Single(
                IntuneDetection.Create(JToken.Parse("[{ 'productCode': '{1}' }]"), false, "").Rules)["type"]);
            Assert.Equal(2, IntuneDetection.Create(both, true, "").Rules.Count);
            Assert.Throws<PackageException>(() =>
                IntuneDetection.Create(JObject.Parse("{ 'script': 'a.ps1' }"), true, ""));
        }

        [Theory]
        [InlineData(true, "", 0)]
        [InlineData(true, "99.0", 1)]
        [InlineData(false, "", 1)]
        public void The_script_finds_the_app_like_the_wrapper_does(bool isThere, string minimum, int expected)
        {
            // The comma is what makes it a script. This program has a version, as an app would.
            string file = Path.Combine(Root, "a,b", "sample.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            if (isThere) { File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), file); }
            var rule = new JObject { ["file"] = file };
            if (minimum.Length > 0) { rule["minimumVersion"] = minimum; }
            string script = Path.Combine(Root, IntuneDetection.ScriptName);
            FileStore.WriteText(script,
                IntuneDetection.Create(rule, true, Wrapper.ReadModule("Packaging.Detection")).Script);

            var start = new ProcessStartInfo("powershell.exe",
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + script + "\"")
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.EnvironmentVariables.Remove("PSModulePath");
            using (Process process = Process.Start(start))
            {
                string output = process.StandardOutput.ReadToEnd();
                Assert.Equal("", process.StandardError.ReadToEnd());
                process.WaitForExit();
                Assert.Equal(expected, process.ExitCode);
                Assert.Equal(expected == 0, output.Trim().Length > 0);
            }
        }

        [Fact]
        public void Keeps_a_copy_of_the_logo_and_the_script_for_the_next_version()
        {
            PublishTool();
            PublishApp("1.0");
            string logo = Write("picture.png", "one");
            Choose("logo", logo);
            Choose("requireScript", Write("check.ps1", "'yes'"));
            Choose("requireScriptValue", "yes");
            File.Delete(logo);
            PublishApp("2.0");
            Make();
            Assert.Equal("one", File.ReadAllText(Path.Combine(Output, "Logo.png")));
            Assert.Equal("'yes'", File.ReadAllText(Path.Combine(Output, "Requirement.ps1")));
            Assert.Equal("Logo.png", (string)ReadSettings()["app"]["largeIcon"]["file"]);

            // Another kind of picture takes the place of the first one, and no choice leaves nothing behind.
            Choose("logo", Write("other.jpg", "two"));
            Assert.False(File.Exists(Path.Combine(Home, "Logo.png")));
            Assert.Equal("two", File.ReadAllText(Path.Combine(Home, "Logo.jpg")));
            Choose("logo", Write("third.JPG", "three"));
            Choose("logo", Path.Combine(Home, "Logo.jpg"));
            Assert.Equal("three", File.ReadAllText(Path.Combine(Home, "Logo.jpg")));
            Choose("logo", "");
            Assert.False(File.Exists(Path.Combine(Home, "Logo.jpg")));
            Make();
            Assert.False(File.Exists(Path.Combine(Output, "Logo.jpg")));
        }

        [Theory]
        [InlineData("logo", @"C:\none\picture.png")]
        [InlineData("logo", @"C:\picture.exe")]
        [InlineData("requireScript", "check.ps1")]
        [InlineData("requireRegistry", @"HKEY_CURRENT_USER\SOFTWARE\Sample")]
        [InlineData("assignRequired", "Testers=other")]
        [InlineData("assignRequired", "Testers;All users=exclude")]
        public void Refuses_a_choice_that_can_not_work(string key, string value)
        {
            PublishApp("1.0");
            Assert.Throws<PackageException>(() => Choose(key, value));
            Assert.Null(DeliveryChoices.Read(packages, Type, Name).Find(key));
        }

        [Fact]
        public void Writes_the_extra_rules_with_the_names_of_Intune()
        {
            PublishTool();
            PublishApp("1.0");
            Choose("requireFile", @"%ProgramFiles%\Sample\sample.exe");
            Choose("requireFileVersion", "2.0");
            Choose("requireRegistry", @"HKEY_LOCAL_MACHINE\SOFTWARE\Sample");
            Choose("requireRegistryName", "Ring");
            Choose("requireRegistryValue", "Pilot");
            Choose("requireScript", Write("check.ps1", "5"));
            Choose("requireScriptType", "number");
            Choose("requireScriptOperator", "greaterThan");
            Choose("requireScriptValue", "4");
            Choose("requireScriptAs", "user");
            Make();
            var rules = (JArray)ReadSettings()["requirementRules"];
            Assert.Equal(new[] { "file", "registry", "script" }, rules.Select(rule => (string)rule["type"]));
            Assert.Equal("version greaterThanOrEqual 2.0", Describe(rules[0]));
            Assert.Equal("sample.exe", (string)rules[0]["fileOrFolderName"]);
            Assert.Equal("string equal Pilot", Describe(rules[1]));
            Assert.Equal("integer greaterThan 4", Describe(rules[2]));
            Assert.Equal("user", (string)rules[2]["runAsAccount"]);
        }

        private static string Describe(JToken rule)
        {
            return string.Join(" ", rule["operationType"], rule["operator"], rule["comparisonValue"]);
        }

        [Theory]
        [InlineData("number", "equal", "four")]
        [InlineData("yesno", "greaterThan", "True")]
        [InlineData("text", "equal", "")]
        public void Refuses_a_script_rule_that_never_fits(string type, string operation, string value)
        {
            PublishTool();
            PublishApp("1.0");
            Choose("requireScript", Write("check.ps1", "5"));
            Choose("requireScriptType", type);
            Choose("requireScriptOperator", operation);
            Choose("requireScriptValue", value);
            Assert.Contains("(requireScript", Assert.Throws<PackageException>(() => Make()).Message);
        }

        [Fact]
        public void Refuses_a_detail_without_the_rule_it_belongs_to()
        {
            PublishTool();
            PublishApp("1.0");
            Choose("requireRegistryName", "Ring");
            Assert.Contains("needs \"Only when this registry key is there\" (requireRegistry)", Assert.Throws<PackageException>(() => Make()).Message);
        }

        [Fact]
        public void Uses_what_is_set_for_all_packages()
        {
            PublishTool();
            PublishApp("1.0");
            DeliveryDefaults mine = DeliveryDefaults.Read(packages);
            DeliveryDefaults theirs = DeliveryDefaults.Read(packages);
            mine.Set("categories", "Business;Tools");
            mine.Set("featured", "yes");
            mine.Save(packages);
            // Two packagers who change different ones don't undo each other's work.
            theirs.Set("owner", "IT");
            theirs.Save(packages);
            Choose("categories", "Browsers");
            Choose("featured", "no");
            Make();
            JToken app = ReadSettings()["app"];
            Assert.Equal("IT", (string)app["owner"]);
            Assert.False((bool)app["isFeatured"]);
            Assert.Equal(new[] { "Browsers" }, app["categories"].Values<string>());

            theirs.Set("owner", "");
            theirs.Save(packages);
            Assert.Null(DeliveryDefaults.Read(packages).Find("owner"));
            Assert.Equal("Business;Tools", DeliveryDefaults.Read(packages).Find("categories"));
            Assert.Throws<PackageException>(() => mine.Set("name", "Sample"));
            Assert.Throws<PackageException>(() => mine.Set("featured", "maybe"));
        }

        [Fact]
        public void Shows_the_values_for_all_packages_without_a_package()
        {
            var defaults = new DeliveryDefaults();
            DeliveryAnswers answers = DeliveryAnswers.ForAll(defaults);
            // None of these may look at a package, because there is none.
            foreach (DeliveryField field in DeliveryDefaults.Fields)
            {
                answers.EnterForAll(field.Key, answers.GetDefault(field.Key));
                Assert.Null(defaults.Find(field.Key));
            }
            answers.EnterForAll("featured", "yes");
            Assert.Equal("yes", answers.GetDefault("featured"));
        }

        [Fact]
        public void Keeps_an_answer_that_differs_from_the_one_for_all_packages()
        {
            PublishApp("1.0");
            var choices = new DeliveryChoices();
            var answers = new DeliveryAnswers(DeliveryFiles.FindLive(packages, Type, Name), choices,
                DeliveryDefaults.Read(packages));
            answers.EnterForAll("featured", "no");
            Assert.False(answers.IsForAll("featured"));
            answers.EnterForAll("featured", "yes");
            answers.Enter("featured", "yes");
            Assert.False(answers.IsEntered("featured"));
            answers.Enter("featured", "no");
            Assert.Equal("no", answers["featured"]);
        }

        [Fact]
        public void Writes_the_groups()
        {
            PublishTool();
            PublishApp("1.0");
            Choose("assignRequired", "Testers;Servers=exclude");
            Choose("assignAvailable", "All users");
            Make();
            JToken[] assignments = ReadSettings()["assignments"].ToArray();
            Assert.Equal(new[] { "required Testers False", "required Servers True", "available All users False" },
                assignments.Select(entry => string.Join(" ", entry["intent"], entry["group"], entry["isExcluded"])));
            // Intune has no settings for a group that is left out. The others get what Intune does anyway.
            Assert.Equal(JTokenType.Null, assignments[1]["settings"].Type);
            Assert.Equal("{\"notifications\":\"showAll\",\"deliveryOptimizationPriority\":\"notConfigured\","
                + "\"installTimeSettings\":null,\"restartSettings\":null,\"autoUpdateSupersededApps\":false}",
                assignments[0]["settings"].ToString(Newtonsoft.Json.Formatting.None));
            Assert.Equal(JTokenType.Null, assignments[0]["filter"].Type);
        }

        [Fact]
        public void Writes_the_settings_of_a_group_with_the_names_of_Graph()
        {
            PublishTool();
            PublishApp("1.0");
            Choose("assignRequired", "Testers=only:Laptops, big ones,notify:none,priority:foreground,"
                + "start:2099-01-05 18:00,deadline:2099-01-07 06:30,time:utc,grace:60;Others=except:Kiosks,"
                + "notify:restarts,deadline:2099-01-07 06:30,grace:600,countdown:30,snooze:0");
            Assert.Empty(Make().Warnings);
            string text = File.ReadAllText(Path.Combine(Output, "Intune.json"));
            Assert.Contains("\"startDateTime\": \"2099-01-05T18:00:00Z\"", text);
            Assert.Contains("\"deadlineDateTime\": \"2099-01-07T06:30:00Z\"", text);
            JToken[] all = ReadSettings()["assignments"].ToArray();
            Assert.Equal("Laptops, big ones include", all[0]["filter"]["name"] + " " + all[0]["filter"]["type"]);
            Assert.Equal("Kiosks exclude", all[1]["filter"]["name"] + " " + all[1]["filter"]["type"]);
            Assert.Equal("hideAll foreground False", Describe(all[0], "notifications", "deliveryOptimizationPriority",
                "installTimeSettings.useLocalTime"));
            Assert.Equal("showReboot notConfigured True", Describe(all[1], "notifications",
                "deliveryOptimizationPriority", "installTimeSettings.useLocalTime"));
            string[] restart = { "gracePeriodInMinutes", "countdownDisplayBeforeRestartInMinutes",
                "restartNotificationSnoozeDurationInMinutes" };
            restart = restart.Select(name => "restartSettings." + name).ToArray();
            // Snoozing for longer than the 60 minutes before the restart is not possible.
            Assert.Equal("60 15 60", Describe(all[0], restart));
            Assert.Equal("600 30 ", Describe(all[1], restart));
        }

        private static string Describe(JToken assignment, params string[] settings)
        {
            return string.Join(" ", settings.Select(setting => assignment["settings"].SelectToken(setting)));
        }

        [Fact]
        public void Says_when_the_time_of_a_group_has_passed()
        {
            PublishTool();
            PublishApp("1.0");
            Choose("assignRequired", "Testers=start:2020-01-05 18:00,deadline:2099-01-07 06:30;"
                + "Others=deadline:2020-01-07 06:30");
            Assert.Contains("The time for Others has passed: 2020-01-07 06:30", Assert.Single(Make().Warnings));
        }

        [Theory]
        [InlineData("suppress", "Testers: Time before a restart only works")]
        [InlineData("allow", "Testers: Time before a restart only works")]
        [InlineData("codes", "")]
        [InlineData("force", "")]
        public void Only_gives_time_before_a_restart_that_Intune_does(string restart, string problem)
        {
            PublishTool();
            PublishApp("1.0");
            Choose("assignRequired", "Testers=grace:60");
            Choose("restart", restart);
            if (problem.Length == 0)
            {
                Make();
                return;
            }
            Assert.Contains(problem, Assert.Throws<PackageException>(() => Make()).Message);
        }

        [Fact]
        public void Replaces_the_older_version_only_when_asked()
        {
            PublishTool();
            PublishApp("1.0");
            Choose("replacesOlder", "uninstall");
            Assert.Contains("This is the first version", Assert.Single(Make().Warnings));
            Assert.Empty(ReadSettings()["supersedence"]);

            PublishApp("2.0");
            Assert.Empty(Make().Warnings);
            JToken older = Assert.Single(ReadSettings()["supersedence"]);
            Assert.Equal(Name + "  True True", string.Join(" ", older["package"], older["displayName"],
                older["isOlderVersion"], older["uninstallPreviousVersion"]));
            Choose("replacesOlder", "update");
            Make();
            Assert.False((bool)ReadSettings()["supersedence"][0]["uninstallPreviousVersion"]);
            Choose("replacesOlder", "no");
            Make();
            Assert.Empty(ReadSettings()["supersedence"]);

            Choose("replaces", Name);
            Assert.Contains("(replacesOlder)", Assert.Throws<PackageException>(() => Make()).Message);
        }

        [Fact]
        public void Shows_on_the_page_which_setting_of_a_group_does_not_fit()
        {
            PublishApp("1.0");
            Choose("assignRequired", "Testers=grace:60");
            AssignmentTests.OnScreen(() =>
            {
                var tabs = new TabControl();
                var form = new DeliveryForm(tabs, false, "Intune");
                var choices = DeliveryChoices.Read(packages, Type, Name);
                var answers = new DeliveryAnswers(DeliveryFiles.FindLive(packages, Type, Name), choices,
                    DeliveryDefaults.Read(packages));
                form.Show(PackageUse.Wrapper, answers);
                TabItem tab = tabs.Items.Cast<TabItem>().Single(item => (string)item.Header == "Program");
                var restart = (ComboBox)AssignmentTests.Look((FrameworkElement)tab.Content, "IntuneRestartCombo");
                restart.SelectedIndex = 1;
                Assert.False(form.Read(answers));
                Assert.Equal("Apps and groups", ((TabItem)tabs.SelectedItem).Header);
                Assert.Null(choices.Find("restart"));
                restart.SelectedIndex = 3;
                bool isRead = form.Read(answers);
                string problems = string.Join("|", tabs.Items.Cast<TabItem>().SelectMany(item =>
                    ((Panel)item.Content).Children.OfType<TextBlock>().Select(text => text.Text))
                    .Where(text => text.StartsWith("Error")));
                Assert.Equal("", problems);
                Assert.True(isRead);
                Assert.Equal("force", choices.Find("restart"));
                Assert.Equal("Testers=grace:60,countdown:15,snooze:60", choices.Find("assignRequired"));
            });
        }

        [Fact]
        public void Counts_the_older_version_for_the_limit()
        {
            PublishTool();
            PublishApp("1.0");
            PublishApp("2.0");
            PublishApp("3.0", "Sample.Runtime");
            Choose("replaces", string.Join(";", Enumerable.Range(1, 9).Select(number => "Sample.N" + number)),
                "Sample.Runtime");
            Choose("replaces", "Sample.Runtime");
            Choose("replacesOlder", "update");
            Assert.Contains("replaces 11 other apps", Assert.Throws<PackageException>(() => Make()).Message);
        }

        [Fact]
        public void Updates_an_older_app_by_itself_only_when_there_is_one()
        {
            PublishTool();
            PublishApp("1.0");
            PublishApp("2.0");
            Choose("assignAvailable", "All users=update:yes");
            Assert.Contains("only works when this app replaces one",
                Assert.Throws<PackageException>(() => Make()).Message);
            Choose("replacesOlder", "update");
            Make();
            Assert.Equal("True", Describe(ReadSettings()["assignments"][0], "autoUpdateSupersededApps"));
        }
    }
}
