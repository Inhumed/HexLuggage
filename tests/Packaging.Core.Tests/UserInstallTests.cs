using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using Microsoft.Win32;
using Newtonsoft.Json.Linq;
using Packaging.Delivery;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;
using Packaging.Wizard;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>An installer that runs as the signed-in user, while the package runs as SYSTEM.</summary>
    public class UserInstallTests : TemporaryFolder
    {
        private static readonly WrapperFiles Wrapper =
            new WrapperFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Package"));

        private Source Create(InstallerKind kind, string allUsers = "", bool needsAdministrator = false)
        {
            string file = Path.Combine(Root, kind == InstallerKind.Msi ? "sample.msi" : "setup.exe");
            File.WriteAllText(file, "sample");
            var info = new InstallerInfo
            {
                Kind = kind, Path = file, FileName = Path.GetFileName(file), Name = Finding.From("Sample App", "test"),
                Version = Finding.From("2.0", "test"), Publisher = Finding.From("Sample", "test"),
                AllUsers = allUsers, NeedsAdministrator = needsAdministrator,
                ProductCode = kind == InstallerKind.Msi ? "{11111111-2222-3333-4444-555555555555}" : "",
                Signature = new Signature { State = SignatureState.NotSigned }, Sha256 = FileStore.GetHash(file)
            };
            return new Source { Outer = info, Main = info, Facts = info, Version = info.Version };
        }

        private static PackageOptions AsUser(Action<PackageOptions> change = null)
        {
            var options = new PackageOptions { InstallAsUser = true };
            change?.Invoke(options);
            return options;
        }

        private static JToken Step(PackagePlan plan, string kind)
        {
            return plan.Settings["steps"].Single(step => (string)step["kind"] == kind);
        }

        [Theory]
        [InlineData("")]
        [InlineData("2")]
        public void An_MSI_runs_as_the_user_and_is_told_to_install_for_one(string allUsers)
        {
            PackagePlan plan = PackagePlan.Create(Create(InstallerKind.Msi, allUsers), AsUser());
            Assert.Equal("User", (string)Step(plan, "Msi")["runAs"]);
            Assert.Equal("1", (string)Step(plan, "Msi")["properties"]["MSIINSTALLPERUSER"]);
            Assert.Equal("", Wrapper.Check(plan.Settings).Problem);

            JToken usual = Step(PackagePlan.Create(Create(InstallerKind.Msi), new PackageOptions()), "Msi");
            Assert.Null(usual["runAs"]);
            Assert.Null(usual["properties"]);
        }

        [Fact]
        public void Inno_Setup_is_told_to_install_for_one_user()
        {
            JToken step = Step(PackagePlan.Create(Create(InstallerKind.InnoSetup), AsUser()), "Exe");
            Assert.Equal("User", (string)step["runAs"]);
            Assert.EndsWith("/NORESTART /CURRENTUSER", (string)step["arguments"]["Install"]);
            step = Step(PackagePlan.Create(Create(InstallerKind.InnoSetup), new PackageOptions()), "Exe");
            Assert.EndsWith("/NORESTART", (string)step["arguments"]["Install"]);
        }

        [Theory]
        [InlineData(InstallerKind.InnoSetup, "VSCodeSetup-x64-1.151.1.exe", true)]
        [InlineData(InstallerKind.InnoSetup, "VSCodeUserSetup-x64-1.151.1.exe", false)]
        [InlineData(InstallerKind.Nsis, "setup.exe", false)]
        public void Warns_about_an_Inno_Setup_file_that_may_need_an_administrator(InstallerKind kind, string file,
            bool warns)
        {
            var main = new InstallerInfo { Kind = kind, FileName = file };
            Assert.Equal(warns, PackagePlan.GetUserWarning(main).Length > 0);
        }

        [Fact]
        public void Older_versions_are_removed_as_the_user_too()
        {
            PackagePlan plan = PackagePlan.Create(Create(InstallerKind.Nsis),
                AsUser(options => options.RemoveOlder = PackageOptions.OwnName));
            Assert.Equal("User", (string)Step(plan, "RemoveOldVersions")["runAs"]);
            Assert.Equal("", Wrapper.Check(plan.Settings).Problem);
        }

        [Fact]
        public void Refuses_what_the_user_may_not_do()
        {
            string Refuse(Source source, Action<PackageOptions> change = null) => Assert.Throws<PackageException>(() =>
                PackagePlan.Create(source, AsUser(change))).Message;
            Assert.Contains("ALLUSERS=1", Refuse(Create(InstallerKind.Msi, "1")));
            Assert.Contains("ALLUSERS=1", Refuse(Create(InstallerKind.Msi), options =>
                options.Properties["ALLUSERS"] = "1"));
            Assert.Contains("administrator rights", Refuse(Create(InstallerKind.Nsis, needsAdministrator: true)));
            Assert.Contains("%ProgramFiles%", Refuse(Create(InstallerKind.Unknown), options =>
                options.CopyTo = PackageOptions.SuggestedFolder));
            Assert.Contains("shortcut", Refuse(Create(InstallerKind.Nsis), options =>
                options.ShortcutTarget = PackageOptions.FindProgram));
            // The packager can know better than the file, such as with a transform.
            PackagePlan.Create(Create(InstallerKind.Msi, "1"), AsUser(options => options.Properties["ALLUSERS"] = ""));
            // None of this matters for a package that installs as SYSTEM.
            PackagePlan.Create(Create(InstallerKind.Msi, "1"), new PackageOptions());
            PackagePlan.Create(Create(InstallerKind.Nsis, needsAdministrator: true), new PackageOptions());
        }

        [Fact]
        public void Detects_the_app_in_the_folder_and_the_registry_of_the_user()
        {
            void Set(PackageOptions options)
            {
                options.DetectFile = @"%LOCALAPPDATA%\Sample\sample.exe";
                options.AlsoDetect = new[] { @"HKCU\Software\Sample | Version >= 2.0" };
            }
            PackagePlan plan = PackagePlan.Create(Create(InstallerKind.Nsis), AsUser(Set));
            Assert.Equal(@"HKCU\Software\Sample", (string)plan.Settings["detection"][1]["registryKey"]);
            Assert.Equal("", Wrapper.Check(plan.Settings).Problem);
            var asSystem = new PackageOptions();
            Set(asSystem);
            Assert.Throws<PackageException>(() => PackagePlan.Create(Create(InstallerKind.Nsis), asSystem));
        }

        [Fact]
        public void The_readme_says_who_runs_what()
        {
            string readme = PackageDocs.GetReadme(PackagePlan.Create(Create(InstallerKind.Nsis), AsUser()));
            Assert.Contains("SYSTEM. It starts the installer as the signed-in user", readme);
            Assert.Contains("| 70022 |", readme);
            Assert.Contains("| 70028 |", readme);
            readme = PackageDocs.GetReadme(PackagePlan.Create(Create(InstallerKind.Nsis), new PackageOptions()));
            Assert.Contains("| SYSTEM |", readme);
            Assert.DoesNotContain("| 70028 |", readme);
        }

        [Fact]
        public void A_saved_package_keeps_the_choice_and_not_what_the_tool_added()
        {
            PackagesFolder packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            Source source = Create(InstallerKind.Msi);
            new PackageBuilder(packages, Wrapper).Build(source, PackagePlan.Create(source, AsUser()), false);
            SavedPackage saved = SavedPackage.List(packages).Single();
            Assert.True(saved.InstallsAsUser);
            Assert.True(saved.ReadOptions().InstallAsUser);
            Assert.Empty(saved.ReadOptions().Properties);
            Assert.True(PackageUpdate.Create(saved, source).Options.InstallAsUser);
        }

        [Fact]
        public void The_wizard_takes_the_known_arguments_back_after_a_change_of_mind()
        {
            Source source = Create(InstallerKind.InnoSetup);
            var entries = new PackageEntries
            {
                AppName = "Sample App", AppVersion = "2.0", Name = "Sample.App", UninstallName = "^Sample",
                InstallArguments = SilentMethod.For(source.Main, true).Install.Value, InstallAsUser = true
            };
            Assert.Null(entries.ToOptions(source).InstallArguments);
            Assert.True(entries.ToOptions(source).InstallAsUser);
            entries.Copies = true;
            Assert.False(entries.ToOptions(source).InstallAsUser);
        }

        [Theory]
        [InlineData("Visual Studio Code", true)]
        [InlineData("Microsoft Visual Studio Code (User)", true)]
        [InlineData("Visual Studio Codex", false)]
        [InlineData("Sample App", false)]
        public void Keeps_an_app_closed_when_it_is_known_to_open_by_itself(string name, bool isKnown)
        {
            Source source = Create(InstallerKind.InnoSetup);
            source.Main.Name = Finding.From(name, "test");
            string arguments = SilentMethod.For(source.Main, true).Install.Value;
            Assert.Equal(isKnown, arguments.EndsWith(" /CURRENTUSER /MERGETASKS=!runcode"));
            Assert.Equal(!isKnown, arguments.EndsWith(" /CURRENTUSER"));
        }

        [Theory]
        [InlineData("", "", false)]
        [InlineData("", "TEXT=a\r\nALLUSERS=1", true)]
        [InlineData("1", "", true)]
        [InlineData("1", "ALLUSERS=2", false)]
        public void The_wizard_checks_the_MSI_with_the_entered_properties(string inFile, string entered, bool isWrong)
        {
            InstallerInfo main = Create(InstallerKind.Msi, inFile).Main;
            Assert.Equal(isWrong, EntryChecks.GetUserProblem(main, entered).Length > 0);
        }

        [Theory]
        [InlineData("<requestedExecutionLevel level=\"requireAdministrator\" uiAccess=\"false\"/>", true)]
        [InlineData("<requestedExecutionLevel level='requireAdministrator'/>", true)]
        [InlineData("<requestedExecutionLevel level=\"asInvoker\"/>", false)]
        [InlineData("level=\"asInvoker\" and a helper with level=\"requireAdministrator\"", false)]
        [InlineData("requireAdministrator", false)]
        public void Reads_whether_Windows_asks_for_administrator_rights(string manifest, bool needs)
        {
            string file = Path.Combine(Root, "program.exe");
            File.WriteAllBytes(file, Samples.Program(manifest));
            Assert.Equal(needs, InstallerReader.Read(file).NeedsAdministrator);
        }

        // ----- Intune -----

        private static IntuneDetection Detect(string rule, bool onlyUser) => IntuneDetection.Create(JObject.Parse(rule),
            true, Wrapper.ReadModule("Packaging.Detection"), Wrapper.ReadModule("Packaging.Process"), onlyUser);

        [Theory]
        [InlineData("{ 'productCode': '{11111111-2222-3333-4444-555555555555}' }", true, " -OnlyUser")]
        [InlineData("{ 'file': '%AppData%\\\\a.exe' }", false, "")]
        [InlineData("{ 'registryKey': 'HKCU\\\\a' }", false, "")]
        public void Intune_gets_a_script_that_looks_up_the_user(string rule, bool onlyUser, string ending)
        {
            IntuneDetection found = Detect(rule, onlyUser);
            Assert.Equal("script", (string)Assert.Single(found.Rules)["type"]);
            Assert.Contains("function Get-SignedInUser {", found.Script);
            Assert.Contains("-UserSid $user.Sid" + ending + "\r\n", found.Script);
            Assert.DoesNotContain("function Invoke-TimedProcessAsUser", found.Script);
        }

        [Fact]
        public void Intune_gets_a_plain_rule_for_the_same_app_of_the_whole_PC()
        {
            const string rule = "{ 'productCode': '{11111111-2222-3333-4444-555555555555}' }";
            Assert.Equal("msi", (string)Assert.Single(Detect(rule, false).Rules)["type"]);
            Assert.DoesNotContain("Get-SignedInUser", Detect("{ 'namePattern': '^a' }", false).Script);
            // A package of an older wrapper would look in the wrong place without a word.
            Assert.Throws<PackageException>(() => IntuneDetection.Create(JObject.Parse(rule), true,
                "function Get-AppState { }", Wrapper.ReadModule("Packaging.Process"), true));
            Assert.Throws<PackageException>(() => IntuneDetection.Create(JObject.Parse(rule), true,
                Wrapper.ReadModule("Packaging.Detection"), "", true));
        }

        [Theory]
        [InlineData(true, true, 0)]
        [InlineData(false, true, 1)]
        [InlineData(true, false, 1)]
        public void The_script_finds_the_app_in_the_list_of_that_user(bool isThere, bool isSignedIn, int expected)
        {
            string code = Guid.NewGuid().ToString("B").ToUpperInvariant();
            string sid = WindowsIdentity.GetCurrent().User.Value;
            string key = sid + @"\Software\Microsoft\Windows\CurrentVersion\Uninstall\" + code;
            // The account that runs the tests stands in for the one at the screen.
            string script = Detect("{ 'productCode': '" + code + "' }", true).Script.Replace("$user = Get-SignedInUser",
                isSignedIn ? "$user = [PSCustomObject]@{ Sid = '" + sid + "' }" : "$user = $null");
            string file = Path.Combine(Root, IntuneDetection.ScriptName);
            FileStore.WriteText(file, script);
            try
            {
                if (isThere) { Registry.Users.CreateSubKey(key).SetValue("DisplayVersion", "2.0"); }
                var start = new ProcessStartInfo("powershell.exe",
                    "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + file + "\"")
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
                    // Without any output Intune takes the app as not there.
                    Assert.Equal(expected == 0, output.Contains("2.0"));
                }
            }
            finally { Registry.Users.DeleteSubKeyTree(key, false); }
        }
    }
}
