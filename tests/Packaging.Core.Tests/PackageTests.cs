using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;
using Xunit;

namespace Packaging.Tests
{
    public class PackageTests : TemporaryFolder
    {
        private static readonly WrapperFiles Wrapper =
            new WrapperFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Package"));

        private static InstallerInfo Info(InstallerKind kind, string name = "Sample App 1.2.3 (x64)")
        {
            return new InstallerInfo
            {
                Kind = kind,
                FileName = "setup.exe",
                Name = Finding.From(name, "test"),
                Version = Finding.From("1.2.3", "test"),
                Publisher = Finding.From("Sample, Inc.", "test"),
                BundleId = kind == InstallerKind.WixBundle ? "{AAAAAAAA-2222-3333-4444-555555555555}" : ""
            };
        }

        private static PackagePlan Plan(InstallerInfo info, PackageOptions options = null)
        {
            var source = new Source { Outer = info, Main = info, Facts = info, Version = info.Version };
            return PackagePlan.Create(source, options ?? new PackageOptions());
        }

        private Source WriteMsiSource(string name = "sample.msi")
        {
            string file = Path.Combine(Root, name);
            Samples.WriteMsi(file, Samples.MsiProperties());
            return new SourceInspector(new Unpacker(null)).Inspect(file);
        }

        private BuildResult Build(Source source, PackageOptions options)
        {
            PackagesFolder folder = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            PackagePlan plan = PackagePlan.Create(source, options);
            return new PackageBuilder(folder, Wrapper).Build(source, plan, options.Replace);
        }

        [Theory]
        [InlineData("Google LLC", "Google Chrome", "Google.Chrome")]
        [InlineData("Sample, Inc.", "Sample App 1.2.3 (x64)", "Sample.App")]
        [InlineData("Notepad++ Team", "Notepad++ v8.7.1", "NotepadPlusPlus.NotepadPlusPlus")]
        [InlineData("Some One me@example.com", "Notepad++", "NotepadPlusPlus.NotepadPlusPlus")]
        [InlineData("Some One me@example.com", "", "")]
        [InlineData("", "App", "")]
        public void Suggests_a_name(string publisher, string product, string expected)
        {
            Assert.Equal(expected, PackageName.Suggest(publisher, product));
        }

        [Theory]
        [InlineData(InstallerKind.WixBundle, "/quiet /norestart")]
        [InlineData(InstallerKind.InnoSetup, "/SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART")]
        [InlineData(InstallerKind.Nsis, "/S")]
        public void Fills_in_what_is_known_and_the_wrapper_accepts_it(InstallerKind kind, string arguments)
        {
            PackagePlan plan = Plan(Info(kind));
            Assert.Equal(arguments, (string)plan.Settings["steps"][0]["arguments"]["Install"]);
            Assert.Equal(new[] { "Install", "Uninstall" }, plan.Settings["actions"].Values<string>());
            Assert.Equal("", Wrapper.Check(plan.Settings).Problem);
        }

        [Fact]
        public void Uses_what_the_rule_knows_about_a_folder_that_it_prepared()
        {
            string folder = Path.Combine(Root, "Prepared");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "start.exe"), "a");
            File.WriteAllText(Path.Combine(folder, "other.exe"), "b");
            new PreparedInstaller
            {
                Main = "start.exe", Name = "Sample App", Publisher = "Sample, Inc.", Version = "22.13.2",
                InstallArguments = "--quiet", UninstallArguments = "--quiet --gone"
            }.Write(folder);
            var inspector = new SourceInspector(new Unpacker(null));
            using (Source source = inspector.Inspect(folder))
            {
                PackagePlan plan = PackagePlan.Create(source, new PackageOptions());
                JToken step = plan.Settings["steps"][0];
                Assert.Equal("Sample.App", plan.Name);
                Assert.Equal("22.13.2", plan.AppVersion);
                Assert.Equal("start.exe", (string)step["file"]);
                Assert.Equal("--quiet", (string)step["arguments"]["Install"]);
                Assert.Equal("--quiet --gone", (string)step["uninstall"]["arguments"]);
            }
            using (Source source = inspector.Inspect(folder))
            {
                var own = new PackageOptions { InstallArguments = "/a", UninstallArguments = "/b" };
                JToken step = PackagePlan.Create(source, own).Settings["steps"][0];
                Assert.Equal("/a", (string)step["arguments"]["Install"]);
                Assert.Equal("/b", (string)step["uninstall"]["arguments"]);
            }
            // The rule was not about another program that somebody chose.
            using (Source source = inspector.Inspect(folder, "other.exe"))
            {
                Assert.Equal("", source.Main.PreparedInstall.Value + source.Version.Value);
            }
            using (Source source = inspector.Inspect(folder))
            {
                PackagePlan plan = PackagePlan.Create(source, new PackageOptions());
                Assert.Equal("", Wrapper.Check(plan.Settings).Problem);
            }
        }

        [Fact]
        public void Detects_and_removes_an_app_in_Store_format_by_what_its_rule_says()
        {
            string folder = Path.Combine(Root, "Prepared");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "start.exe"), "a");
            new PreparedInstaller
            {
                Main = "start.exe", Name = "Sample App", Publisher = "Sample, Inc.", Version = "26.3.1.5",
                InstallArguments = "-p", UninstallArguments = "-x", StoreApp = "SampleApp",
                AlsoRemove = new[] { "Sample Part (x64)" }
            }.Write(folder);
            var inspector = new SourceInspector(new Unpacker(null));
            JObject Plan(PackageOptions options)
            {
                using (Source source = inspector.Inspect(folder))
                {
                    PackagePlan plan = PackagePlan.Create(source, options);
                    Assert.Equal("", Wrapper.Check(plan.Settings).Problem);
                    return plan.Settings;
                }
            }

            JObject settings = Plan(new PackageOptions { Start = new StartConditions { WhenAppOpen = true } });
            Assert.Equal("{\"provisionedApp\":\"SampleApp\",\"minimumVersion\":\"26.3.1.5\"}",
                settings["detection"].ToString(Newtonsoft.Json.Formatting.None));
            Assert.Equal("{\"file\":\"start.exe\",\"arguments\":\"-x\"}",
                settings["steps"][0]["uninstall"].ToString(Newtonsoft.Json.Formatting.None));
            Assert.Equal("RemoveApp After Uninstall ^Sample Part \\(x64\\)$", settings["steps"][1]["kind"] + " "
                + settings["steps"][1]["when"] + " " + settings["steps"][1]["actions"].Single() + " "
                + settings["steps"][1]["namePattern"]);
            Assert.Null(settings["refuseWhenAppOpen"]);

            // What the packager enters counts more.
            settings = Plan(new PackageOptions
            {
                DetectFile = @"%ProgramFiles%\Sample\a.exe", Start = new StartConditions { WhenAppOpen = true }
            });
            Assert.NotNull(settings["refuseWhenAppOpen"]);
            Assert.Equal(@"%ProgramFiles%\Sample\a.exe", (string)settings["detection"]["file"]);
            settings = Plan(new PackageOptions { UninstallName = "^Sample App$" });
            Assert.Equal("^Sample App$^Sample App$", (string)settings["detection"]["namePattern"]
                + settings["steps"][0]["uninstall"]["namePattern"]);
        }

        [Theory]
        [InlineData("{", "can't be read")]
        [InlineData("{ \"schemaVersion\": 2, \"main\": \"start.exe\" }", "schemaVersion must be 1")]
        [InlineData("{ \"schemaVersion\": 1, \"main\": \"..\\\\start.exe\" }", "not in the folder")]
        [InlineData("{ \"schemaVersion\": 1, \"main\": \"start.exe\", \"run\": \"a\" }", "unknown entry run")]
        public void Stops_when_what_a_rule_left_is_damaged(string text, string expected)
        {
            File.WriteAllText(Path.Combine(Root, "start.exe"), "a");
            File.WriteAllText(Path.Combine(Root, PreparedInstaller.FileName), text);
            var error = Assert.Throws<InstallerException>(() => new SourceInspector(new Unpacker(null)).Inspect(Root));
            Assert.Contains(expected, error.Message);
        }

        [Fact]
        public void Removes_a_bundle_with_its_own_file_and_detects_it_by_its_code()
        {
            JObject settings = Plan(Info(InstallerKind.WixBundle)).Settings;
            Assert.Equal("setup.exe", (string)settings["steps"][0]["uninstall"]["file"]);
            Assert.Equal("/uninstall /quiet /norestart", (string)settings["steps"][0]["uninstall"]["arguments"]);
            Assert.Equal("{AAAAAAAA-2222-3333-4444-555555555555}", (string)settings["detection"]["productCode"]);
        }

        [Fact]
        public void Says_which_older_versions_do_not_count()
        {
            PackagePlan plan = Plan(Info(InstallerKind.WixBundle), new PackageOptions { MinimumVersion = "8.9.9.1" });
            Assert.StartsWith("8.9.9.1, ", plan.Findings["oldest version"].Value);
            Assert.Equal("you", plan.Findings["oldest version"].Source);
            plan = Plan(Info(InstallerKind.WixBundle), new PackageOptions());
            Assert.DoesNotContain("oldest version", plan.Findings.Keys);
        }

        [Fact]
        public void Uses_the_entered_arguments_to_remove_a_bundle()
        {
            PackagePlan plan = Plan(Info(InstallerKind.WixBundle), new PackageOptions { UninstallArguments = "/x /q" });
            JToken uninstall = plan.Settings["steps"][0]["uninstall"];
            Assert.Equal("setup.exe", (string)uninstall["file"]);
            Assert.Equal("/x /q", (string)uninstall["arguments"]);
            Assert.Equal("the same file with /x /q", plan.Findings["uninstall"].Value);
            Assert.Equal("you", plan.Findings["uninstall"].Source);
        }

        [Fact]
        public void Never_ignores_uninstall_arguments_without_a_word()
        {
            var options = new PackageOptions { UninstallArguments = "/x" };
            InstallerInfo msi = Info(InstallerKind.Msi);
            var error = Assert.Throws<PackageException>(() => Plan(msi, options));
            Assert.Contains("--uninstall-arguments needs --uninstall-name", error.Message);
            options.UninstallName = "^Sample App$";
            Assert.Equal("/x", (string)Plan(msi, options).Settings["steps"][0]["uninstall"]["arguments"]);

            InstallerInfo noName = Info(InstallerKind.Nsis, "");
            options = new PackageOptions { Name = "Sample.App", DetectFile = @"C:\Sample\a.exe" };
            Assert.Null(Plan(noName, options).Settings["steps"][0]["uninstall"]);
            options.UninstallArguments = "/x";
            error = Assert.Throws<PackageException>(() => Plan(noName, options));
            Assert.Contains("--uninstall-arguments needs --app-name or --uninstall-name", error.Message);
        }

        [Theory]
        [InlineData("Mode", "must be in capital letters: MODE.")]
        [InlineData("AllUsers", "must be in capital letters: ALLUSERS.")]
        [InlineData("1A", "can't be an MSI property")]
        [InlineData("A B", "can't be an MSI property")]
        public void Says_how_to_write_the_name_of_an_MSI_property(string name, string expected)
        {
            var options = new PackageOptions();
            options.Properties["GOOD_1.A"] = "1";
            InstallerInfo msi = Info(InstallerKind.Msi);
            Assert.NotNull(Plan(msi, options).Settings["steps"][0]["properties"]);
            options.Properties[name] = "1";
            var error = Assert.Throws<PackageException>(() => Plan(msi, options));
            Assert.Contains(expected, error.Message);
        }

        [Fact]
        public void Finds_the_app_by_name_without_its_version()
        {
            JObject settings = Plan(Info(InstallerKind.Nsis, "Sample+ App 1.2.3")).Settings;
            Assert.Equal(NamePattern.Create("Sample+ App", NameMatch.AnyVersion),
                (string)settings["detection"]["namePattern"]);
        }

        [Theory]
        [InlineData(InstallerKind.Unknown)]
        [InlineData(InstallerKind.InstallShield)]
        public void Never_guesses_silent_arguments(InstallerKind kind)
        {
            Assert.Throws<PackageException>(() => Plan(Info(kind)));
            PackagePlan plan = Plan(Info(kind), new PackageOptions { InstallArguments = "/quiet" });
            Assert.Equal("/quiet", (string)plan.Settings["steps"][0]["arguments"]["Install"]);
        }

        [Fact]
        public void Adds_a_desktop_shortcut_that_the_wrapper_accepts()
        {
            var options = new PackageOptions
            {
                ShortcutTarget = @"%ProgramFiles%\Sample\a.exe", ShortcutOnRequest = true
            };
            JObject settings = Plan(Info(InstallerKind.Nsis), options).Settings;
            Assert.Equal("Sample App", (string)settings["steps"][1]["name"]);
            Assert.Equal("EachUser", (string)settings["steps"][1]["desktop"]);
            Assert.True((bool)settings["steps"][1]["onRequest"]);
            SettingsVerdict verdict = Wrapper.Check(settings);
            Assert.Equal("", verdict.Problem);
            string[] needed =
            {
                "Packaging.Installer", "Packaging.Ready", "Packaging.Shortcut", "Packaging.UserShortcut"
            };
            Assert.Equal(needed, verdict.Modules);
        }

        [Fact]
        public void Skips_an_installed_app_only_when_asked_and_with_a_version()
        {
            Assert.Null(Plan(Info(InstallerKind.Nsis)).Settings["skipInstallFrom"]);
            var options = new PackageOptions { SkipInstalled = true, AppVersion = "2.10" };
            JObject settings = Plan(Info(InstallerKind.Nsis), options).Settings;
            Assert.Equal("2.10", (string)settings["skipInstallFrom"]);
            Assert.Equal("", Wrapper.Check(settings).Problem);
            options.AppVersion = "2.10 beta";
            Assert.Throws<PackageException>(() => Plan(Info(InstallerKind.Nsis), options));
        }

        [Fact]
        public void Waits_for_open_programs_and_repairs_only_when_asked()
        {
            JObject settings = Plan(Info(InstallerKind.Msi)).Settings;
            Assert.Null(settings["refuseWhenOpen"]);
            Assert.DoesNotContain("Repair", settings["actions"].Values<string>());
            var options = new PackageOptions { AllowRepair = true, RefuseWhenOpen = "chrome.exe; Chrome;sample app" };
            PackagePlan plan = Plan(Info(InstallerKind.Msi), options);
            Assert.Equal(new[] { "chrome", "sample app" }, plan.Settings["refuseWhenOpen"].Values<string>());
            Assert.Contains("Repair", plan.Settings["actions"].Values<string>());
            Assert.Contains("Repair", plan.Settings["steps"][0]["actions"].Values<string>());
            string readme = PackageDocs.GetReadme(plan);
            Assert.Contains("-Action Repair -Execute`", readme);
            Assert.Contains("| 70027 |", readme);

            Assert.Throws<PackageException>(() => Plan(Info(InstallerKind.Nsis), options));
            options.RefuseWhenOpen = @"C:\Apps\chrome.exe";
            Assert.Throws<PackageException>(() => Plan(Info(InstallerKind.Msi), options));
        }

        [Fact]
        public void Detects_by_name_when_the_packager_entered_one()
        {
            InstallerInfo msi = Info(InstallerKind.Msi);
            msi.ProductCode = "{00000000-0000-0000-0000-000000000001}";
            Assert.NotNull(Plan(msi).Settings["detection"]["productCode"]);
            JObject settings = Plan(msi, new PackageOptions { UninstallName = "^Sample App$" }).Settings;
            Assert.Equal("^Sample App$", (string)settings["detection"]["namePattern"]);
            Assert.Null(settings["detection"]["productCode"]);
        }

        [Fact]
        public void Lets_the_package_find_the_program()
        {
            var options = new PackageOptions
            {
                ShortcutTarget = PackageOptions.FindProgram, ShortcutName = "Our editor", ShortcutForEveryone = true,
                KeepInstallerShortcut = true
            };
            JObject settings = Plan(Info(InstallerKind.Nsis), options).Settings;
            JToken step = settings["steps"][1];
            Assert.Null(step["target"]);
            Assert.Null(step["removeInstallerShortcut"]);
            Assert.Equal("Sample App", (string)step["appName"]);
            Assert.Equal("Everyone", (string)step["desktop"]);
            Assert.Equal("", Wrapper.Check(settings).Problem);
        }

        [Theory]
        [InlineData("Our editor", true)]
        [InlineData("Editor: new", false)]
        [InlineData("con", false)]
        [InlineData("Editor.lnk", false)]
        public void Checks_the_name_of_a_shortcut(string name, bool isGood)
        {
            var options = new PackageOptions { ShortcutTarget = @"%ProgramFiles%\Sample\a.exe", ShortcutName = name };
            if (!isGood)
            {
                Assert.Throws<PackageException>(() => Plan(Info(InstallerKind.Nsis), options));
                return;
            }
            JToken step = Plan(Info(InstallerKind.Nsis), options).Settings["steps"][1];
            Assert.Equal(name, (string)step["name"]);
            Assert.Equal(new[] { "Install", "Uninstall" }, step["actions"].Values<string>());
        }

        [Theory]
        [InlineData(NameMatch.Exact, "Notepad++ (64-bit x64)", "notepad++ (64-bit x64)", true)]
        [InlineData(NameMatch.Exact, "Sample App", "Sample App 1.2", false)]
        [InlineData(NameMatch.AnyVersion, "Notepad++ (64-bit x64)", "Notepad++ (32-bit x86)", true)]
        [InlineData(NameMatch.AnyVersion, "Sample App 1.2.3", "Sample App", true)]
        [InlineData(NameMatch.AnyVersion, "Sample App", "Sample App - v2.0-beta x64", true)]
        [InlineData(NameMatch.AnyVersion, "Sample App", "Sample App Viewer 1.2", false)]
        [InlineData(NameMatch.AnyVersion, "Sample App", "Other Sample App", false)]
        [InlineData(NameMatch.StartsWith, "Sample App", "Sample App Viewer 1.2", true)]
        [InlineData(NameMatch.StartsWith, "Sample App", "Sample Apple", false)]
        public void Writes_a_pattern_for_a_name(NameMatch match, string name, string listed, bool isFound)
        {
            Assert.Equal(isFound, NamePattern.Finds(NamePattern.Create(name, match), listed));
        }

        [Theory]
        [InlineData("Visual Studio Code", "Microsoft Corporation", "Microsoft Visual Studio Code (User)", true)]
        [InlineData("Visual Studio Code", "Microsoft Corporation", "Microsoft Visual Studio Code", true)]
        [InlineData("Visual Studio Code", "Microsoft Corporation", "Visual Studio Code 1.9", true)]
        [InlineData("Sample App", "Other, Inc.", "Other Sample App 2.0", true)]
        // Another app of the same maker, or the same name of another maker.
        [InlineData("Visual Studio", "Microsoft Corporation", "Microsoft Visual Studio Code", false)]
        [InlineData("Visual Studio Code", "Microsoft Corporation", "Sample Visual Studio Code", false)]
        [InlineData("Visual Studio Code", "", "Microsoft Visual Studio Code", false)]
        // Names as the apps' own installers write them in Windows.
        [InlineData("Git", "The Git Development Community", "Git", true)]
        [InlineData("Git", "The Git Development Community", "Git version 2.53.0", true)]
        [InlineData("Git", "The Git Development Community", "Git LFS version 3.7.1", false)]
        [InlineData("Git", "The Git Development Community", "Git Extensions 6.0.2", false)]
        [InlineData("Python 3.14.2 (64-bit)", "Python Software Foundation", "Python 3.14.2 (64-bit)", true)]
        [InlineData("Python 3.14.2 (64-bit)", "Python Software Foundation", "Python 3.14.2 pip Bootstrap (64-bit)", false)]
        [InlineData("PuTTY", "Simon Tatham", "PuTTY release 0.83 (64-bit)", true)]
        [InlineData("WinMerge", "Thingamahoochie Software", "WinMerge 2.16.44.0 x64", true)]
        [InlineData("Firefox", "Mozilla", "Mozilla Firefox (x64 en-US)", true)]
        [InlineData("Microsoft Edge", "Microsoft Corporation", "Microsoft Edge WebView2 Runtime", false)]
        [InlineData("Sample App", "", "Sample App 1.2 arm64", true)]
        // Two spaces in the installer, one in Windows, or the same two.
        [InlineData("Sample  App 1.2", "", "Sample App", true)]
        [InlineData("Sample  App 1.2", "", "Sample  App 1.2", true)]
        [InlineData("Sample  App 1.2", "", "SampleApp", false)]
        public void Finds_an_app_with_the_name_of_its_maker_in_front(string name, string publisher, string listed,
            bool isFound)
        {
            string pattern = NamePattern.Suggest(name, publisher);
            Assert.Equal("", NamePattern.GetProblem(pattern));
            Assert.Equal(isFound, NamePattern.Finds(pattern, listed));
        }

        [Theory]
        [InlineData("Sample App", "Sample Inc.")]
        [InlineData("Sample App", "")]
        [InlineData("Sample App", "person@example.com")]
        public void Keeps_the_short_pattern_when_the_maker_says_nothing_new(string name, string publisher)
        {
            Assert.Equal(NamePattern.Create("Sample App", NameMatch.AnyVersion), NamePattern.Suggest(name, publisher));
            Assert.Equal("", NamePattern.Suggest("", publisher));
        }

        [Fact]
        public void Reads_the_apps_on_this_PC()
        {
            Assert.Equal("", NamePattern.Create(" ", NameMatch.Exact));
            Assert.NotEmpty(InstalledApps.GetNames());
        }

        [Theory]
        [InlineData("", "", true)]
        [InlineData(@"%ProgramFiles%\Sample\a.exe", "", false)]
        [InlineData("", @"%ProgramFiles%\Sample\a.exe", false)]
        [InlineData("", PackageOptions.FindProgram, true)]
        public void Only_allows_another_folder_when_nothing_points_to_the_usual_one(string detect, string shortcut,
            bool isAllowed)
        {
            var options = new PackageOptions { DetectFile = detect, ShortcutTarget = shortcut };
            JToken step = Plan(Info(InstallerKind.Nsis), options).Settings["steps"][0];
            Assert.Equal(isAllowed, step["installFolderArgument"] != null);
        }

        [Fact]
        public void Lets_the_wrapper_refuse_wrong_settings()
        {
            JObject settings = Plan(Info(InstallerKind.Nsis), new PackageOptions { TimeoutMinutes = 0 }).Settings;
            Assert.Contains("timeoutMinutes", Wrapper.Check(settings).Problem);
        }

        [Fact]
        public void Builds_a_complete_package_from_an_MSI()
        {
            using (Source source = WriteMsiSource())
            {
                BuildResult result = Build(source, new PackageOptions());
                string package = Path.Combine(Root, @"Packages\Generated\Applications\Sample.App\Build\Sample.App");
                Assert.Equal(package, result.PackageFolder);
                Assert.Equal(new[]
                {
                    "CHANGELOG.md", @"Files\sample.msi", "Invoke-Package.ps1", @"Modules\Packaging.Detection.psm1",
                    @"Modules\Packaging.Firewall.psm1", @"Modules\Packaging.Installer.psm1",
                    @"Modules\Packaging.Leftover.psm1", @"Modules\Packaging.Logging.psm1",
                    @"Modules\Packaging.Process.psm1", @"Modules\Packaging.Ready.psm1",
                    @"Modules\Packaging.Result.psm1", @"Modules\Packaging.Rights.psm1",
                    @"Modules\Packaging.Settings.psm1", "Package.json", "README.md"
                }, FileStore.ListFiles(package));
                Assert.Contains("# Sample.App", FileStore.ReadText(Path.Combine(package, "README.md")));

                string definition = FileStore.ReadText(Path.Combine(Root,
                    @"Packages\Generated\Applications\Sample.App\Definition.json"));
                Assert.DoesNotContain(Root.Replace(@"\", @"\\"), definition);
            }
        }

        [Fact]
        public void Only_replaces_a_build_when_asked()
        {
            using (Source source = WriteMsiSource())
            {
                Build(source, new PackageOptions());
                Assert.Throws<PackageException>(() => Build(source, new PackageOptions()));
                Build(source, new PackageOptions { Replace = true });
            }
        }

        [Theory]
        [InlineData(InstallerKind.Msi)]
        [InlineData(InstallerKind.Nsis)]
        public void Opens_a_package_with_every_choice(InstallerKind kind)
        {
            bool isMsi = kind == InstallerKind.Msi;
            string file = Path.Combine(Root, isMsi ? "sample.msi" : "setup.exe");
            File.WriteAllText(file, "installer");
            InstallerInfo info = Info(kind);
            info.Path = file;
            info.FileName = Path.GetFileName(file);
            info.Signature = Signature.Read(file);
            var source = new Source { Outer = info, Main = info, Facts = info, Version = info.Version };
            var options = new PackageOptions
            {
                Name = "Other.Name", AppName = "Other", AppVersion = "2.0", InstallArguments = isMsi ? null : "/quiet",
                UninstallName = "^Other$", UninstallArguments = "/x", MinimumVersion = "1.5", TimeoutMinutes = 7,
                ShortcutTarget = PackageOptions.FindProgram, ShortcutName = "Mine", ShortcutOnRequest = true,
                SkipInstalled = true, AllowRepair = isMsi, RefuseWhenOpen = "sample; other",
                FirewallRules = new[] { "allow IN udp 80, 443 ", @"Block out %ProgramFiles%\Sample\sample.exe" },
                Scripts = new[]
                {
                    "after install, uninstall " + Write(@"scripts\Set-Sample.ps1"),
                    "Before install " + Write(@"scripts\Stop-Sample.ps1")
                },
                RemoveOlder = PackageOptions.OwnName,
                AlsoDetect = new[] { @"%ProgramFiles%\Sample\part.dll >= 1.2", @"HKLM\SOFTWARE\Sample | Edition = Pro" },
                Start = new StartConditions { WhenAppOpen = true, WaitMinutes = 9, StopForRestart = true }
            };
            if (isMsi) { options.Properties["LANG"] = "a=b"; }
            Build(source, options);

            SavedPackage saved = Assert.Single(SavedPackage.List(PackagesFolder.Open(Path.Combine(Root, "Packages"))));
            Assert.Equal("", saved.Problem);
            Assert.Equal("Other 2.0", saved.AppName + " " + saved.AppVersion);
            Assert.Equal(!isMsi, saved.RunsExe);
            Assert.Equal(info.FileName, Path.GetFileName(saved.SourcePath));
            Assert.Empty(saved.FindChangedFiles());
            Assert.Equal(PackageOptions.OwnName, saved.ReadOptions().RemoveOlder);
            // The same choices give the same package.
            Assert.Equal(PackagePlan.Create(source, options).Settings.ToString(),
                PackagePlan.Create(source, saved.ReadOptions()).Settings.ToString());

            File.AppendAllText(saved.SourcePath, "x");
            Assert.Equal(info.FileName, Assert.Single(saved.FindChangedFiles()));
            File.Delete(saved.SourcePath);
            Assert.NotEqual("", SavedPackage.List(PackagesFolder.Open(Path.Combine(Root, "Packages")))[0].Problem);
        }

        [Fact]
        public void Finds_changed_missing_and_extra_files()
        {
            using (Source source = WriteMsiSource())
            {
                string package = Build(source, new PackageOptions()).PackageFolder;
                var checker = new PackageChecker(Wrapper);
                Assert.Empty(checker.Check(package).Problems);

                File.AppendAllText(Path.Combine(package, "README.md"), "x");
                File.Delete(Path.Combine(package, "CHANGELOG.md"));
                File.WriteAllText(Path.Combine(package, "extra.txt"), "x");
                Assert.Equal(new[]
                {
                    "Missing: CHANGELOG.md", "Changed after it was built: README.md",
                    "Not on the package's own list: extra.txt"
                }, checker.Check(package).Problems);
            }
        }

        [Fact]
        public void Refuses_a_path_that_is_too_long_and_leaves_nothing_behind()
        {
            string folder = Path.Combine(Root, "installer");
            Directory.CreateDirectory(folder);
            Samples.WriteMsi(Path.Combine(folder, "sample.msi"), Samples.MsiProperties());
            Write(@"installer\" + new string('a', 100) + @"\" + new string('b', 100) + ".txt");
            using (Source source = new SourceInspector(new Unpacker(null)).Inspect(folder))
            {
                var error = Assert.Throws<PackageException>(() => Build(source, new PackageOptions()));
                Assert.Contains("over the limit of 180", error.Message);
            }
            Assert.Empty(FileStore.ListFiles(Path.Combine(Root, @"Packages\Generated")));
        }

        [Fact]
        public void Warns_close_to_the_limit()
        {
            var result = new CheckResult();
            PackageChecker.CheckLengths(new[] { new string('a', 150), new string('b', 151) }, result);
            Assert.Single(result.Warnings);
            Assert.Empty(result.Problems);
        }

        [Fact]
        public void Only_makes_a_Packages_folder_in_a_new_or_empty_place()
        {
            string packages = Path.Combine(Root, "Packages");
            PackagesFolder.Create(packages);
            Assert.Equal(packages, PackagesFolder.Open(packages).Path);
            Write("other.txt");
            Assert.Throws<PackageException>(() => PackagesFolder.Create(Root));
            Assert.Throws<PackageException>(() => PackagesFolder.Open(Root));
        }

        [Fact]
        public void Refuses_a_Packages_folder_from_a_newer_tool()
        {
            string packages = Path.Combine(Root, "Packages");
            PackagesFolder.Create(packages);
            Write(@"Packages\Packages.json", "{ \"schemaVersion\": 1, \"minimumToolVersion\": \"99.0.0\" }");
            Assert.Contains("99.0.0", Assert.Throws<PackageException>(() => PackagesFolder.Open(packages)).Message);
        }

        [Fact]
        public void Remembers_the_Packages_folder()
        {
            var settings = new UserSettings(Root);
            Assert.Equal("", settings.GetPackagesFolder());
            settings.SetPackagesFolder(@"D:\Packages");
            settings.SetTheme("Dark");
            Assert.Equal(@"D:\Packages", new UserSettings(Root).GetPackagesFolder());
        }

        [Fact]
        public void Lets_the_packager_choose_a_7_Zip_or_none()
        {
            var settings = new UserSettings(Root);
            settings.SetSevenZip(use: true, program: @"D:\7z.exe");
            Assert.Equal(@"D:\7z.exe", settings.FindSevenZip());
            settings.SetSevenZip(use: false, program: @"D:\7z.exe");
            Assert.Null(settings.FindSevenZip());
        }

        [Fact]
        public void Replaces_a_damaged_settings_file_when_something_is_chosen()
        {
            Write("Settings.json", "{ damaged");
            var settings = new UserSettings(Root);
            Assert.Throws<PackageException>(() => settings.GetPackagesFolder());
            settings.SetPackagesFolder(@"D:\Packages");
            Assert.Equal(@"D:\Packages", settings.GetPackagesFolder());
        }
    }
}
