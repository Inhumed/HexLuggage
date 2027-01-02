using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.ImportPackages;
using Packaging.Installers;
using Packaging.Packages;
using Packaging.Plugins;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>
    /// The plugin that reads packages of the older tool, with made-up ones from samples/older-packages.
    /// </summary>
    public class ImportPackagesTests : TemporaryFolder
    {
        private const string MsiSample = "1-msi.json";
        private const string ExeSample = "2-exe.json";
        private const string SecretSample = "3-folder.json";
        private const string PlainSample = "4-without-psadt.json";
        private const string EarlierSample = "5-Application.json";

        private readonly PackagesFolder packages;
        private readonly string own;
        private readonly List<string> log = new List<string>();

        public ImportPackagesTests()
        {
            packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            own = Path.Combine(Root, "Own");
        }

        private static string GetSample(string name)
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "OlderPackages", name);
        }

        private static JObject ReadSample(string name) => PluginJson.Parse(File.ReadAllText(GetSample(name)), name);

        private static Conversion Convert(JObject file, Action<Target> change = null, params string[] known)
        {
            OldPackage old = OldPackage.Parse(file.ToString());
            Target target = Target.Suggest(old);
            change?.Invoke(target);
            return Conversion.Make(old, target, known.Contains);
        }

        private static Conversion Convert(string sample, params string[] known) => Convert(ReadSample(sample), null,
        known);

        /// <summary>Changes one value of a sample, and converts it.</summary>
        private static Conversion Change(string sample, string path, JToken value, params string[] known)
        {
            JObject file = ReadSample(sample);
            file.SelectToken(path, true).Replace(value);
            return Convert(file, null, known);
        }

        private static Line Find(Conversion conversion, string path)
        {
            return Assert.Single(conversion.Lines, line => line.Path == path);
        }

        private JObject Ask(JObject state, params string[] answers)
        {
            return Program.Answer(new JObject
            {
                ["packagesFolder"] = packages.Path, ["ownFolder"] = own, ["state"] = state,
                ["answers"] = new JObject(answers.Select(answer => new JProperty(answer.Split('=')[0],
                    answer.Substring(answer.IndexOf('=') + 1))))
            }, log.Add);
        }

        private static string[] GetAnswers(JObject page, params string[] changed)
        {
            return page["fields"].Select(field => field["key"] + "=" + field["value"]).Where(entry =>
                !changed.Any(other => other.Split('=')[0] == entry.Split('=')[0])).Concat(changed).ToArray();
        }

        // ----- The file -----

        [Fact]
        public void Reads_an_export_and_a_package_itself()
        {
            Assert.True(OldPackage.Read(GetSample(MsiSample)).IsExport);
            OldPackage own = OldPackage.Read(GetSample(EarlierSample));
            Assert.False(own.IsExport);
            Assert.Empty(own.Warnings);
            Assert.Equal("Sample Tool", own.Text("identity.applicationName"));
        }

        [Theory]
        [InlineData("\"2.0.0\"")]
        [InlineData("\"1.0.1\"")]
        [InlineData("1")]
        [InlineData("null")]
        public void Refuses_an_export_of_an_unknown_form(string version)
        {
            JObject file = ReadSample(MsiSample);
            file["schemaVersion"] = JToken.Parse(version);
            Assert.Contains("only 1.0.0 is known", Assert.Throws<PackageException>(() =>
                OldPackage.Parse(file.ToString())).Message);
        }

        [Theory]
        [InlineData(MsiSample, "definition.schemaVersion")]
        [InlineData(EarlierSample, "schemaVersion")]
        public void Warns_about_a_package_of_an_unknown_form(string sample, string path)
        {
            JObject file = ReadSample(sample);
            file.SelectToken(path).Replace("0.2.0");
            Assert.Contains("0.2.0", Assert.Single(OldPackage.Parse(file.ToString()).Warnings));
        }

        [Fact]
        public void Warns_when_the_file_calls_itself_something_else()
        {
            JObject file = ReadSample(MsiSample);
            file.SelectToken("definition.recordType").Replace("Draft");
            Assert.Contains("Draft", Assert.Single(OldPackage.Parse(file.ToString()).Warnings));
        }

        [Theory]
        [InlineData("{}", "no package of the older tool")]
        [InlineData("[]", "can't be read")]
        [InlineData("{ \"schemaVersion\": \"1.0.0\", \"definition\": \"text\" }", "no package of the older tool")]
        [InlineData("{ \"identity\": {}, \"identity\": {} }", "can't be read")]
        [InlineData("{ \"packaging\": {} }", "no package of the older tool")]
        [InlineData("{ \"identity\": {} }", "no package of the older tool")]
        [InlineData("{ \"findings\": {}, \"identity\": {}, \"packaging\": {} }", "Import choices")]
        public void Refuses_other_files(string text, string message)
        {
            Assert.Contains(message, Assert.Throws<PackageException>(() => OldPackage.Parse(text)).Message);
        }

        // ----- Nothing is dropped without a word -----

        [Theory]
        [InlineData(MsiSample)]
        [InlineData(ExeSample)]
        [InlineData(SecretSample)]
        [InlineData(PlainSample)]
        [InlineData(EarlierSample)]
        public void Every_value_that_changes_shows_in_the_list(string sample)
        {
            string Describe(JObject file)
            {
                OldPackage old = OldPackage.Parse(file.ToString());
                Target target = Target.Suggest(OldPackage.Parse(ReadSample(sample).ToString()));
                return string.Join("\n", Conversion.Make(old, target, name => false).Lines.Select(line =>
                    line.ToRow().ToString()).Concat(old.Warnings));
            }
            string before = Describe(ReadSample(sample));
            string[] paths = ReadSample(sample).Descendants().OfType<JValue>().Select(value => value.Path)
                .Where(path => path != "schemaVersion" || sample == EarlierSample).ToArray();
            Assert.True(paths.Length > 60);
            var silent = new List<string>();
            foreach (string path in paths)
            {
                JObject file = ReadSample(sample);
                var value = (JValue)file.SelectToken(path);
                value.Replace(value.Type == JTokenType.Boolean ? !(bool)value
                    : value.Type == JTokenType.Integer ? (long)value + 1 : (JToken)("zq " + (string)value + "zq"));
                if (Describe(file) == before) { silent.Add(path); }
            }
            Assert.Empty(silent);
        }

        [Fact]
        public void Lists_what_it_does_not_know()
        {
            JObject file = ReadSample(ExeSample);
            file["definition"]["packaging"]["newThing"] = new JObject { ["inside"] = "a value" };
            file["definition"]["runtime"]["deploymentScripts"] = "one text instead of a list";
            file["extra"] = 5;
            // The same text as a value that is known.
            file["definition"]["other"] = "Sample Notes";
            Conversion conversion = Convert(file);
            foreach (string path in new[] { "packaging.newThing.inside", "runtime.deploymentScripts", "extra",
                "other" })
            {
                Line line = Find(conversion, path);
                Assert.Equal(Fate.Left, line.Fate);
                Assert.Equal("Unknown value", line.Title);
            }
            Assert.DoesNotContain(Convert(MsiSample).Lines, line => line.Title == "Unknown value");
        }

        // ----- The installer -----

        [Fact]
        public void Takes_an_MSI_apart_into_properties_and_transforms()
        {
            Conversion conversion = Convert(MsiSample);
            PackageOptions options = conversion.Choices.Options;
            Assert.True(conversion.Choices.RunsMsi);
            Assert.Equal("Sample.Viewer", options.Name);
            Assert.Equal(new[] { "ALLUSERS=1", "INSTALLLEVEL=3" }, options.Properties.Select(property =>
                property.Key + "=" + property.Value));
            Assert.Equal(new[] { "Sample Settings.mst" }, options.Transforms);
            Assert.Null(options.InstallArguments);
            Assert.Equal("", options.UninstallName);
            Assert.Contains(conversion.Lines, line => line.Value == "/qn" && line.Fate == Fate.NotNeeded);
            Assert.Equal(45, options.TimeoutMinutes);
            Assert.Equal(PackageOptions.FindProgram, options.ShortcutTarget);
            Assert.Equal("4.2.0", options.AppVersion);
            Assert.Equal("SampleViewer.msi", conversion.Choices.InstallerFile);
        }

        [Fact]
        public void Tells_about_an_MSI_argument_that_is_no_property()
        {
            Conversion conversion = Change(MsiSample, "definition.packaging.installCommandLineArguments",
                "/fa NAME=\"two \"\"words\"\"\"");
            Assert.Equal("two \"words\"", conversion.Choices.Options.Properties["NAME"]);
            Assert.Contains(conversion.Lines, line => line.Value == "/fa" && line.Fate == Fate.Left);
        }

        [Fact]
        public void Keeps_the_arguments_of_an_EXE_as_one_text()
        {
            Conversion conversion = Convert(ExeSample);
            PackageOptions options = conversion.Choices.Options;
            Assert.Equal("Sample.Notes", options.Name);
            Assert.Equal("/S /NoTray", options.InstallArguments);
            Assert.Equal("Sample Notes", options.UninstallName);
            Assert.Equal("/S", options.UninstallArguments);
            Assert.False(options.AllowRepair);
            Assert.Equal(Fate.Left, Find(conversion, "packaging.exeRepairEnabled").Fate);
            Assert.Equal(Fate.Left, Find(conversion, "packaging.uninstallerFixedPath").Fate);
        }

        [Fact]
        public void Uses_the_list_of_arguments_that_replaced_the_others()
        {
            Conversion conversion = Change(ExeSample, "definition.packaging.installArgumentListOverride", "/all");
            Assert.Equal("/all", conversion.Choices.Options.InstallArguments);
            Assert.Equal(Fate.Left, Find(conversion, "packaging.installCommandLineArguments").Fate);
            Assert.Equal(Fate.Look, Find(conversion, "packaging.installArgumentListOverride").Fate);
        }

        [Fact]
        public void Leaves_the_silent_arguments_open_when_there_were_none()
        {
            Conversion conversion = Change(ExeSample, "definition.packaging.installCommandLineArguments", "");
            Assert.Null(conversion.Choices.Options.InstallArguments);
        }

        [Fact]
        public void Reads_the_earlier_names()
        {
            Conversion conversion = Convert(EarlierSample);
            PackageOptions options = conversion.Choices.Options;
            Assert.Equal("/silent", options.InstallArguments);
            Assert.Equal(@"%ProgramFiles%\Sample Tool\tool.exe", options.DetectFile);
            Assert.Equal("1.0", options.MinimumVersion);
            Assert.Equal("x64", conversion.Choices.Answers["architectures"]);
            Assert.Equal("Tools", options.Type);
            Assert.Equal(Fate.Left, Find(conversion, "runtime.preScript").Fate);
            Assert.Equal(Fate.Left, Find(conversion, "runtime.deleteFolderAfterDeployment").Fate);

            JObject both = ReadSample(EarlierSample);
            both["packaging"]["installCommandLineArguments"] = "/new";
            Assert.Equal("/new", Convert(both).Choices.Options.InstallArguments);
            Assert.Equal(Fate.Left, Find(Convert(both), "packaging.commandLineArguments").Fate);
            both["packaging"]["commandLineArguments"] = "/new";
            Assert.DoesNotContain(Convert(both).Lines, line => line.Path == "packaging.commandLineArguments");
        }

        [Theory]
        [InlineData("Sample Notes", "Sample Notes", "Sample Notes 4", "Notes")]
        [InlineData("Sample (x64) 1.2", @"Sample \(x64\) 1\.2", "Sample (x64) 1.2", "Sample x64 132")]
        [InlineData("Sample*", "^Sample", "Sample Notes", "My Sample")]
        [InlineData("*Notes", "Notes$", "Sample Notes", "Notes 2")]
        [InlineData("Sam*Notes", "^Sam.*Notes$", "Sample Notes", "Sample Notes 2")]
        [InlineData("^Sample Notes$", "^Sample Notes$", "Sample Notes", "Sample Notes 2")]
        public void Turns_a_name_into_a_pattern(string name, string pattern, string found, string other)
        {
            Assert.Equal(pattern, Conversion.ToPattern(name));
            Assert.True(NamePattern.Finds(pattern, found));
            Assert.False(NamePattern.Finds(pattern, other));
        }

        [Fact]
        public void Does_not_take_a_name_that_fits_every_app()
        {
            Conversion conversion = Change(ExeSample, "definition.packaging.uninstallDisplayNameFilter", "*");
            Assert.Equal("", conversion.Choices.Options.UninstallName);
            Assert.Equal("", conversion.Choices.Options.UninstallArguments);
            Assert.Equal(Fate.Left, Find(conversion, "packaging.uninstallDisplayNameFilter").Fate);
            Assert.Equal(Fate.Left, Find(conversion, "packaging.uninstallCommandLineArguments").Fate);
        }

        // ----- Secrets -----

        [Fact]
        public void Neither_copies_nor_shows_a_secret()
        {
            Conversion conversion = Convert(SecretSample);
            Assert.Null(conversion.Choices.Options.InstallArguments);
            Line line = Find(conversion, "packaging.installCommandLineArguments");
            Assert.Equal(Fate.Left, line.Fate);
            Assert.Equal("/quiet API_KEY=(hidden)", line.Value);
            Assert.DoesNotContain("made-up-value", string.Join(" ", conversion.Lines.Select(entry =>
                entry.ToRow().ToString())));
            Assert.Contains("files to remove after each run", Find(conversion,
                "packaging.deleteFolderAfterDeployment").Note);
            Assert.Equal(Fate.Left, Find(conversion, "extraFiles[0]").Fate);
            Assert.Equal(Fate.Left, Find(conversion, "packaging.includeModules").Fate);

            Conversion msi = Change(MsiSample, "definition.packaging.installCommandLineArguments",
                "A=1 PIDKEY=AAAAA-BBBBB-CCCCC-DDDDD-EEEEE");
            Assert.Empty(msi.Choices.Options.Properties);
            Conversion notes = Change(MsiSample, "definition.notes", "password: made-up");
            Assert.Equal("", notes.Choices.Details.Note);
        }

        [Theory]
        [InlineData("PIDKEY=12345", true)]
        [InlineData("-SerialNumber 12345", true)]
        [InlineData("use AAAAA-BBBBB-CCCCC-DDDDD-EEEEE here", true)]
        [InlineData("token=abc", true)]
        [InlineData("Ask for a new password first", false)]
        [InlineData("The product number is on the box", false)]
        [InlineData("/S /NoTray ALLUSERS=1", false)]
        public void Knows_what_looks_like_a_secret(string text, bool isSecret)
        {
            Assert.Equal(isSecret, Line.HasSecret(text));
        }

        [Fact]
        public void Installs_as_the_user_without_a_shortcut()
        {
            Conversion conversion = Convert(SecretSample);
            PackageOptions options = conversion.Choices.Options;
            Assert.True(options.InstallAsUser);
            Assert.Equal("", options.ShortcutTarget);
            Assert.Equal(Fate.Left, Find(conversion, "packaging.createDesktopShortcut").Fate);
            Assert.Equal(new[] { @"HKCU\Software\Sample\Connector | Version >= 2.5" }, options.AlsoDetect);
            Assert.Equal("2.5", options.AppVersion);
            Assert.Equal("connector.exe", conversion.Choices.InstallerFile);
            // The package runs as SYSTEM, which has another HKCU.
            Assert.Empty(Change(SecretSample, "definition.packaging.installAsContext", "System").Choices.Options
                .AlsoDetect);
        }

        // ----- Detection -----

        [Fact]
        public void Takes_over_rules_that_mean_the_same()
        {
            PackageOptions options = Convert(MsiSample).Choices.Options;
            Assert.Equal(@"%ProgramFiles%\Sample Viewer\viewer.exe", options.DetectFile);
            Assert.Equal("4.2.0", options.MinimumVersion);
            Assert.Equal(new[] { @"HKLM\SOFTWARE\WOW6432Node\Sample\Viewer | Edition" }, options.AlsoDetect);
            Assert.Equal(@"%ProgramFiles%\Sample Notes\notes.exe", Convert(ExeSample).Choices.Options.DetectFile);
        }

        [Theory]
        [InlineData("operator", "equal")]
        [InlineData("operationType", "sizeInMB")]
        [InlineData("operationType", "doesNotExist")]
        [InlineData("comparisonValue", "newest")]
        [InlineData("path", "Sample")]
        public void Leaves_a_rule_that_means_something_else(string name, string value)
        {
            string path = "intune.detectionFileRules[0]";
            Conversion conversion = Change(MsiSample, "definition." + path + "." + name, value);
            Assert.Equal(Fate.Left, Find(conversion, path).Fate);
            Assert.Equal("", conversion.Choices.Options.DetectFile);
            Assert.Equal("", conversion.Choices.Options.MinimumVersion);
        }

        [Fact]
        public void Chooses_the_file_with_a_version_first()
        {
            JObject file = ReadSample(MsiSample);
            var rules = (JArray)file.SelectToken("definition.intune.detectionFileRules");
            var other = (JObject)rules[0].DeepClone();
            other["operationType"] = "exists";
            other["fileOrFolderName"] = "help.exe";
            rules.Insert(0, other);
            PackageOptions options = Convert(file).Choices.Options;
            Assert.EndsWith("viewer.exe", options.DetectFile);
            Assert.Contains(options.AlsoDetect, line => line.Contains("help.exe"));
        }

        [Theory]
        [InlineData(@"%ProgramFiles%\A\a.exe", @"%ProgramFiles(x86)%\A\a.exe")]
        [InlineData(@"%ProgramFiles(x86)%\A\a.exe", @"%ProgramFiles(x86)%\A\a.exe")]
        [InlineData(@"%windir%\System32\a.dll", @"%windir%\SysWOW64\a.dll")]
        public void Finds_the_place_of_a_32_bit_program(string path, string found)
        {
            Assert.Equal(found, Conversion.To32Bit(path));
        }

        [Theory]
        [InlineData(@"HKLM\SOFTWARE\A", @"HKLM\SOFTWARE\WOW6432Node\A")]
        [InlineData(@"HKLM\SOFTWARE\WOW6432Node\A", @"HKLM\SOFTWARE\WOW6432Node\A")]
        [InlineData(@"HKLM\SYSTEM\A", @"HKLM\SYSTEM\A")]
        public void Finds_the_key_of_a_32_bit_program(string key, string found)
        {
            Assert.Equal(found, Conversion.To32BitKey(key));
        }

        [Fact]
        public void Takes_the_rule_for_a_text_in_the_registry()
        {
            Conversion conversion = Convert(ReadSample(PlainSample), target => target.IsPlain = false);
            Assert.Equal(new[] { @"HKLM\SOFTWARE\Sample\Settings | Mode = On" }, conversion.Choices.Options.AlsoDetect);
        }

        // ----- Firewall and scripts -----

        [Fact]
        public void Never_opens_more_than_the_older_rule_without_a_word()
        {
            Conversion conversion = Convert(MsiSample);
            Assert.Equal(new[] { @"Allow in TCP 8080 %ProgramFiles%\Sample Viewer\viewer.exe" },
                conversion.Choices.Options.FirewallRules);
            Line taken = Find(conversion, "runtime.firewallRules[0]");
            Assert.Equal(Fate.Look, taken.Fate);
            Assert.Contains("every network", taken.Note);
            Line left = Find(conversion, "runtime.firewallRules[1]");
            Assert.Equal(Fate.Left, left.Fate);
            Assert.Contains("192.0.2.0/24", left.Note);
            Assert.Empty(Change(MsiSample, "definition.runtime.firewallRules[0].protocol", "GRE").Choices.Options
                .FirewallRules);
            Assert.Contains("every protocol", Find(Change(MsiSample, "definition.runtime.firewallRules[0].localPort",
                "Any"), "runtime.firewallRules[0]").Note);
        }

        [Fact]
        public void Shows_a_script_and_leaves_it_to_the_person_to_add_it()
        {
            string script = Write("Stop-Viewer.ps1", "Show-ADTInstallationWelcome\n$key = 'x'\npassword = made-up");
            Conversion conversion = Change(MsiSample, "definition.runtime.deploymentScripts[0].script", script);
            Assert.Equal(new[] { "Before install Stop-Viewer.ps1", "After repair Reset-Viewer.ps1" },
                conversion.Choices.Options.Scripts);
            Assert.True(conversion.Choices.Options.AllowRepair);
            Line line = Find(conversion, "runtime.deploymentScripts[0]");
            Assert.Equal(Fate.Look, line.Fate);
            Assert.Contains("commands of PSADT", line.Note);
            Assert.Contains("Show-ADTInstallationWelcome", line.Detail);
            Assert.DoesNotContain("made-up", line.Detail);
            Line missing = Find(conversion, "runtime.deploymentScripts[1]");
            Assert.Contains("is not there", missing.Detail);
            Assert.DoesNotContain("PSADT", missing.Note);
            foreach (string name in new[] { "arguments", "successCodes", "runOnFailure" })
            {
                Assert.Equal(Fate.Left, Find(conversion, "runtime.deploymentScripts[1]." + name).Fate);
            }
        }

        [Fact]
        public void Takes_no_script_that_can_not_run_here()
        {
            Assert.Equal(new[] { "After repair Reset-Viewer.ps1" }, Change(MsiSample,
                "definition.runtime.deploymentScripts[0].script",
                @"\\server.example.com\share\before.cmd").Choices.Options
                .Scripts);
            Conversion exe = Convert(ReadSample(MsiSample), target => target.RunsMsi = false);
            Assert.Equal(new[] { "Before install Stop-Viewer.ps1" }, exe.Choices.Options.Scripts);
            Assert.False(exe.Choices.Options.AllowRepair);
            Conversion action = Convert(ReadSample(PlainSample), target => target.IsPlain = false);
            Assert.Empty(action.Choices.Options.Scripts);
            Assert.Contains("ran it itself to install", Find(action, "runtime.deploymentScripts[0]").Note);
        }

        // ----- Intune -----

        [Fact]
        public void Takes_over_the_values_for_Intune()
        {
            IDictionary<string, string> answers = Convert(MsiSample).Choices.Answers;
            Assert.Equal(new[]
            {
                "allowUninstall: no", "architectures: x64", "categories: Productivity", "description: Opens sample "
                    + "files.",
                "developer: Sample", "diskMB: 800", "featured: yes", "informationUrl: https://example.com/viewer",
                "minimumWindows: 11-23H2", "owner: Sample team", "publisher: Sample Software, Inc.",
                "replacesOlder: update",
                "returnCodes: 3010=softReboot;17=success", "scopeTags: Sample tag"
            }, answers.Select(answer => answer.Key + ": " + answer.Value));
        }

        [Theory]
        [InlineData("Windows11_23H2", "11-23H2")]
        [InlineData("W10 22H2", "10-22H2")]
        [InlineData("1809", "10-1809")]
        [InlineData("23H2", "11-23H2")]
        [InlineData("21H2", "")]
        [InlineData("Windows 12", "")]
        public void Finds_the_Windows_release(string text, string release)
        {
            Assert.Equal(release, Conversion.FindRelease(text));
        }

        [Fact]
        public void Leaves_a_value_that_does_not_fit()
        {
            Conversion conversion = Convert(ExeSample);
            Assert.Equal(Fate.Left, Find(conversion, "intune.minimumWindowsRelease").Fate);
            // Our wrapper doesn't run on 32-bit Windows.
            Assert.Equal(Fate.Left, Find(conversion, "intune.architectureFlags").Fate);
            Assert.DoesNotContain("architectures", conversion.Choices.Answers.Keys);
            conversion = Change(MsiSample, "definition.intune.installationTimeRequiredMins", "2000");
            Assert.Equal(Fate.Left, Find(conversion, "intune.installationTimeRequiredMins").Fate);
            conversion = Change(MsiSample, "definition.intune.informationUrl", "no address");
            Assert.Contains("doesn't fit here", Find(conversion, "intune.informationUrl").Note);
            conversion = Change(MsiSample, "definition.intune.returnCodes[1].code", 3010);
            Assert.Equal("3010=softReboot", conversion.Choices.Answers["returnCodes"]);
        }

        [Fact]
        public void Links_only_packages_that_are_there()
        {
            Conversion without = Convert(ExeSample);
            Assert.DoesNotContain("dependencies", without.Choices.Answers.Keys);
            Assert.Equal(Fate.Left, Find(without, "intune.dependencies[0]").Fate);
            Assert.Equal(Fate.Left, Find(without, "intune.supersedence.uninstallPreviousVersion").Fate);

            JObject file = ReadSample(ExeSample);
            file.SelectToken("definition.intune.supersedence.targetFolderName").Replace("Sample.Old");
            file.SelectToken("definition.intune.dependencies[0].autoInstall").Replace(false);
            Conversion with = Convert(file, null, "Sample.Runtime", "Sample.Old");
            Assert.Equal("Sample.Runtime=check", with.Choices.Answers["dependencies"]);
            Assert.Equal("Sample.Old=uninstall", with.Choices.Answers["replaces"]);
            Assert.DoesNotContain(with.Lines, line => line.Path == "intune.supersedence.uninstallPreviousVersion");
        }

        [Fact]
        public void Shows_who_had_the_app_and_assigns_nobody()
        {
            Conversion conversion = Convert(MsiSample);
            Line first = Find(conversion, "intune.assignments[0]");
            Assert.Equal(Fate.Left, first.Fate);
            Assert.Equal("All devices, required", first.Value);
            Assert.Contains("filterId: Sample filter", first.Detail);
            Assert.Equal("Sample testers, left out of available", Find(conversion, "intune.assignments[1]").Value);
            Assert.DoesNotContain(conversion.Choices.Answers.Keys, key => key.StartsWith("assign"));
        }

        [Theory]
        [InlineData(false, "update", "Its own earlier version")]
        [InlineData(true, "uninstall", "Its own earlier version, uninstalled first")]
        public void Takes_over_that_it_replaces_its_own_earlier_version(bool isRemoved, string answer, string shown)
        {
            Conversion conversion = Change(MsiSample, "definition.intune.supersedence.uninstallPreviousVersion",
                isRemoved);
            Line line = Find(conversion, "intune.supersedence.mode");
            Assert.Equal(Fate.Look, line.Fate);
            Assert.Equal(shown, line.Value);
            Assert.Equal(answer, conversion.Choices.Answers["replacesOlder"]);
            Assert.DoesNotContain("replaces", conversion.Choices.Answers.Keys);
            Assert.DoesNotContain(conversion.Lines, other =>
                other.Path == "intune.supersedence.uninstallPreviousVersion");
        }

        [Fact]
        public void Leaves_an_unknown_word_for_what_it_replaces()
        {
            Conversion conversion = Change(MsiSample, "definition.intune.supersedence.mode", "Other");
            Assert.Equal(Fate.Left, Find(conversion, "intune.supersedence.mode").Fate);
            Assert.DoesNotContain("replacesOlder", conversion.Choices.Answers.Keys);
        }

        [Fact]
        public void Says_when_looking_as_a_32_bit_program_changes_nothing_here()
        {
            JObject file = ReadSample(MsiSample);
            JToken rule = file.SelectToken("definition.intune.detectionFileRules[0]");
            rule["path"] = @"C:\Sample";
            rule["check32BitOn64System"] = true;
            Assert.Contains("32-bit", Find(Convert(file), "intune.detectionFileRules[0]").Note);
        }

        // ----- A package without the wrapper -----

        [Fact]
        public void Takes_only_the_names_and_notes_without_the_wrapper()
        {
            Conversion conversion = Convert(PlainSample);
            Assert.Equal(PackageUse.Plain, conversion.Choices.Options.Use);
            Assert.Equal("Configurations", conversion.Choices.Options.Type);
            Assert.Empty(conversion.Choices.Answers);
            Assert.Empty(conversion.Choices.Options.AlsoDetect);
            foreach (string path in new[] { "runtime.deploymentScripts[0]", "intune.installScript",
                "intune.detectionRegistryRules[0]", "intune.description" })
            {
                Assert.Equal(Fate.Left, Find(conversion, path).Fate);
            }
        }

        [Fact]
        public void Takes_no_arguments_when_the_person_wants_no_wrapper()
        {
            Conversion conversion = Convert(ReadSample(ExeSample), target => target.IsPlain = true);
            Assert.Null(conversion.Choices.Options.InstallArguments);
            Assert.Equal(Fate.Left, Find(conversion, "packaging.installCommandLineArguments").Fate);
            Assert.Empty(conversion.Choices.Answers);
        }

        // ----- The choices file -----

        [Theory]
        [InlineData(MsiSample)]
        [InlineData(ExeSample)]
        [InlineData(SecretSample)]
        [InlineData(EarlierSample)]
        public void The_tool_reads_the_same_choices_again(string sample)
        {
            string file = Path.Combine(Root, "choices.json");
            NewPackageChoices choices = Convert(sample).Choices;
            PackageOptions made = choices.Options;
            made.Start = new StartConditions
            {
                WhenAppOpen = true, WaitMinutes = 60, Busy = new[] { "Presentation" }, RetryHours = 2
            };
            choices.Save(file);
            SavedPackage saved = SavedPackage.Import(file);
            PackageOptions read = PackageUpdate.KeepChoices(saved);
            foreach (string name in new[] { "Name", "Type", "Use", "InstallArguments", "UninstallName",
                "UninstallArguments", "DetectFile", "MinimumVersion", "AlsoDetect", "InstallAsUser", "AllowRepair",
                "FirewallRules", "Scripts", "Transforms", "ShortcutTarget", "TimeoutMinutes", "Properties", "Template",
                "ShortcutForEveryone", "KeepInstallerShortcut" })
            {
                System.Reflection.PropertyInfo property = typeof(PackageOptions).GetProperty(name);
                Assert.Equal(Newtonsoft.Json.JsonConvert.SerializeObject(property.GetValue(made)),
                    Newtonsoft.Json.JsonConvert.SerializeObject(property.GetValue(read)));
            }
            Assert.Equal(Newtonsoft.Json.JsonConvert.SerializeObject(made.Start),
                Newtonsoft.Json.JsonConvert.SerializeObject(read.Start));
            Assert.Equal(JObject.FromObject(choices.Answers).ToString(), read.TemplateAnswers.ToString());
            Assert.Equal(made.AppVersion, saved.AppVersion);
            Assert.Equal(choices.InstallerFile, saved.InstallerFile);
            Assert.Equal(choices.Details.Address, saved.Details.Address);
        }

        [Fact]
        public void The_choices_end_in_a_package_and_in_its_values_for_Intune()
        {
            string file = Path.Combine(Root, "choices.json");
            NewPackageChoices choices = Convert(ExeSample).Choices;
            choices.Save(file);
            string installer = Write("SampleNotes-Setup.exe", "MZ made up");
            var info = new InstallerInfo
            {
                Kind = InstallerKind.Nsis, Path = installer, FileName = Path.GetFileName(installer),
                Name = Finding.From("Sample Notes", "test"), Version = Finding.From("3.0", "test"),
                Publisher = Finding.From("Sample", "test"), Architecture = Finding.From("x64", "test"),
                Signature = new Signature { State = SignatureState.NotSigned }, Sha256 = FileStore.GetHash(installer)
            };
            var source = new Source { Outer = info, Main = info, Facts = info, Version = info.Version };
            SavedPackage saved = SavedPackage.Import(file);
            PackageUpdate update = PackageUpdate.Create(saved, source);
            Assert.Empty(update.MissingScripts);
            var wrapper = new WrapperFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Package"));
            new PackageBuilder(packages, wrapper).Build(source, PackagePlan.Create(source, update.Options), false);
            SavedPackage built = Assert.Single(SavedPackage.List(packages));
            Assert.Equal("Sample.Notes", built.Name);
            Assert.Equal("3.0", built.AppVersion);
            Assert.Equal("/S /NoTray", built.ReadOptions().InstallArguments);
            new PackagePublisher(packages, new PackageChecker(wrapper)).Publish("Applications", "Sample.Notes",
                "2027-01-01");
            Delivery.DeliveryChoices answers = Delivery.DeliveryChoices.Read(packages, "Applications", "Sample.Notes");
            Assert.Equal("Keeps notes.", answers.Find("description"));
        }

        [Fact]
        public void Names_the_pages_of_the_wizard_and_not_their_numbers()
        {
            JObject file = ReadSample(EarlierSample);
            file["packaging"]["useManualVersion"] = true;
            string[] texts = new[] { MsiSample, ExeSample, SecretSample, EarlierSample }
                .Select(sample => Convert(sample)).Concat(new[] { Convert(file) })
                .SelectMany(conversion => conversion.Lines).Select(line => line.Note).ToArray();
            Assert.DoesNotContain(texts, text => Regex.IsMatch(text, "step [0-9]", RegexOptions.IgnoreCase));
            string[] pages = texts.SelectMany(text => Regex.Matches(text, "page \"([^\"]*)\"").Cast<Match>())
                .Select(match => match.Groups[1].Value).Distinct().ToArray();
            Assert.Equal(3, pages.Length);
            string window = File.ReadAllText(Path.Combine(SourceFolder.Path, "Packaging.Wizard", "PackageWindow.cs"));
            Assert.All(pages, page => Assert.Contains("\", \"" + page + "\", ", window));
        }

        // ----- The pages -----

        [Fact]
        public void Shows_everything_first_and_then_opens_a_new_package()
        {
            JObject first = Ask(null);
            Assert.Equal("file", Assert.Single(first["fields"])["key"]);
            string sample = GetSample(MsiSample);
            string hash = FileStore.GetHash(sample);
            JObject review = Ask(null, "file=\"" + sample + "\"");
            PluginAnswer page = PluginAnswer.Read(review.ToString(Newtonsoft.Json.Formatting.None), "Import");
            Assert.Equal(new[] { "name=Sample.Viewer", "type=Applications", "kind=MSI", "wrapper=With our wrapper" },
                GetAnswers(review));
            Assert.Equal(page.Table.Rows.Count, page.Numbers.Sum(number => int.Parse(number.Value)));
            Assert.All(page.Numbers, number => Assert.Equal(int.Parse(number.Value),
                page.Table.Rows.Count(row => row.Tags.Contains(number.Tag))));
            Assert.False(Directory.Exists(own));

            JObject done = Ask((JObject)review["state"], GetAnswers(review));
            Assert.Equal("warning", (string)done["result"]);
            SavedPackage made = SavedPackage.Import((string)done["newPackage"]);
            Assert.Equal("Sample.Viewer", made.Name);
            // The Standard template waits for an open app.
            Assert.True(made.Start.WhenAppOpen);
            Assert.Equal("https://example.com/viewer/download", made.Details.Address);
            Assert.StartsWith("Ask the sample team", made.Details.Note);
            Assert.Contains("- Assignment: All devices, required.", made.Details.Note);
            Assert.Contains("Stop-Viewer.ps1", made.Details.Note);
            Assert.DoesNotContain("server.example.com", made.Details.Note);
            Assert.Equal(hash, FileStore.GetHash(sample));
            Assert.Empty(SavedPackage.List(packages));
        }

        [Fact]
        public void Shows_the_list_again_when_the_person_changed_what_it_is()
        {
            JObject review = Ask(null, "file=" + GetSample(MsiSample));
            JObject again = Ask((JObject)review["state"], GetAnswers(review, "kind=EXE or other"));
            Assert.Equal("page", (string)again["type"]);
            Assert.Contains(again["rows"], row => (string)row["name"] == "Changed");
            Assert.Contains("kind=EXE or other", GetAnswers(again));
            Assert.Equal("done", (string)Ask((JObject)again["state"], GetAnswers(again))["type"]);
        }

        private static string GetNameProblem(JObject answer) => (string)answer["problems"]?["name"] ?? "";

        [Fact]
        public void Refuses_a_name_that_is_taken_or_wrong()
        {
            JObject review = Ask(null, "file=" + GetSample(ExeSample));
            var state = (JObject)review["state"];
            Assert.NotEqual("", GetNameProblem(Ask(state, GetAnswers(review, "name=SampleNotes"))));
            Directory.CreateDirectory(packages.GetBuilt("Tools", "Sample.Notes"));
            Assert.Contains("in Tools", GetNameProblem(Ask(state, GetAnswers(review))));
            Directory.CreateDirectory(packages.GetGenerated("Fixes", "Sample.Other"));
            Assert.Contains("in Fixes", GetNameProblem(Ask(state, GetAnswers(review, "name=Sample.Other"))));
            Assert.False(Directory.Exists(own));
        }

        [Fact]
        public void Stops_when_the_file_changed_after_the_look()
        {
            string file = Write("export.json", File.ReadAllText(GetSample(ExeSample)));
            JObject review = Ask(null, "file=" + file);
            File.AppendAllText(file, " ");
            JObject done = Ask((JObject)review["state"], GetAnswers(review));
            Assert.Equal("error", (string)done["result"]);
            Assert.Contains("changed since", (string)done["text"]);
        }

        [Fact]
        public void Asks_for_another_file_when_this_one_can_not_be_used()
        {
            Assert.Contains("no file", (string)Ask(null, "file=" + Path.Combine(Root, "missing"))["problems"]["file"]);
            Assert.Contains("can't be read", (string)Ask(null, "file=" + Write("a.json"))["problems"]["file"]);
        }
    }
}
