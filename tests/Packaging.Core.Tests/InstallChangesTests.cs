using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.InstallChanges;
using Packaging.Packages;
using Packaging.Plugins;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>The plugin that lists what an installer changes, with a stand-in for Windows Sandbox.</summary>
    public class InstallChangesTests : TemporaryFolder
    {
        private const string Entry = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Sample";
        private const string Service = @"HKLM\SYSTEM\CurrentControlSet\Services\SampleSvc";
        private const string Rules =
            @"HKLM\SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules";

        private readonly List<string> log = new List<string>();
        private readonly FakePc pc = new FakePc();
        private readonly FakeSandbox sandbox;
        private readonly JObject package;

        public InstallChangesTests()
        {
            sandbox = new FakeSandbox { Pc = pc, Folder = Path.Combine(Root, "Result") };
            Write(@"Built\Package.json", "{\"settings\":{\"actions\":[\"Install\",\"Uninstall\"],"
                + "\"steps\":[{\"timeoutMinutes\":60},{\"timeoutMinutes\":1}]}}");
            package = new JObject
            {
                ["type"] = "Applications", ["name"] = "Maker.Sample", ["version"] = "1.2",
                ["folder"] = Path.Combine(Root, "Built")
            };
        }

        /// <summary>A PC whose files and values change with each step.</summary>
        private sealed class FakePc : ISandboxPc
        {
            private Look now = new Look();

            public List<string> Runs { get; } = new List<string>();
            public int InstallCode { get; set; }
            public int UninstallCode { get; set; }
            public Action<FakePc> Alone { get; set; } = pc => { };
            public Action<FakePc> Install { get; set; } = pc => { };
            public Action<FakePc> Uninstall { get; set; } = pc => { };
            public Dictionary<string, NewProgram> Programs { get; } = new Dictionary<string, NewProgram>();

            public void Folder(string path) => now.Files[path] = InstallChanges.Look.Folder;
            public void File(string path, string text = "1 bytes") => now.Files[path] = text;
            public void Key(string path) => now.Registry[path] = InstallChanges.Look.Key;
            public void Value(string key, string name, string text) =>
                now.Registry[InstallChanges.Look.MakeName(key, name)] = text;

            public void Remove(string start)
            {
                foreach (Dictionary<string, string> all in new[] { now.Files, now.Registry })
                {
                    foreach (string path in all.Keys.Where(path => path.StartsWith(start)).ToList())
                    {
                        all.Remove(path);
                    }
                }
            }

            public Look Look()
            {
                var copy = new Look();
                foreach (KeyValuePair<string, string> entry in now.Files) { copy.Files[entry.Key] = entry.Value; }
                foreach (KeyValuePair<string, string> entry in now.Registry) { copy.Registry[entry.Key] = entry.Value; }
                return copy;
            }

            public int Run(string action, bool isReal)
            {
                Runs.Add(action + (isReal ? " for real" : ""));
                if (action == "Install") { Install(this); }
                if (action == "Uninstall") { Uninstall(this); }
                return action == "Install" ? InstallCode : action == "Uninstall" ? UninstallCode : 1;
            }

            public void WaitUntilQuiet() => Runs.Add("wait");

            public void LeaveAlone() => Alone(this);

            public NewProgram Describe(string path) => Programs.TryGetValue(path, out NewProgram known) ? known : null;
        }

        private sealed class FakeSandbox : ISandbox
        {
            public FakePc Pc { get; set; }
            public string Folder { get; set; }
            public string Problem { get; set; } = "";
            public bool? HadNetwork { get; private set; }
            public TimeSpan Limit { get; private set; }

            public string GetProblem() => Problem;

            public string Run(JObject work, string packageFolder, bool hasNetwork, TimeSpan limit)
            {
                HadNetwork = hasNetwork;
                Limit = limit;
                SandboxWork.Do(Pc, (bool)work["uninstalls"]).Write(Folder);
                return Folder;
            }
        }

        private JObject Ask(JObject state = null, JObject answers = null)
        {
            var question = new JObject
            {
                ["action"] = "look", ["answers"] = answers ?? new JObject(), ["state"] = state,
                ["packages"] = new JArray(package), ["ownFolder"] = Path.Combine(Root, "Own")
            };
            JObject answer = Program.Answer(JObject.Parse(question.ToString()), sandbox, Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "Plugins", "Packager.InstallChanges"), log.Add, text => { });
            PluginAnswer.Read(answer.ToString(Formatting.None), "the plugin");
            return answer;
        }

        private JObject Run(string uninstalls = "yes", string network = "no")
        {
            return Ask(new JObject(), new JObject { ["uninstalls"] = uninstalls, ["network"] = network });
        }

        private static string[] ListCells(JObject page, string kind)
        {
            return page["table"]["rows"].Where(row => (string)row["cells"]["kind"] == kind).Select(row =>
                string.Join(" | ", ((JObject)row["cells"]).Properties().Skip(1).Select(cell => (string)cell.Value)))
                .ToArray();
        }

        private static string GetRow(JObject page, string name)
        {
            return string.Join("\n", page["rows"].Where(row => (string)row["name"] == name)
                .Select(row => row["value"]));
        }

        private static void InstallSample(FakePc pc)
        {
            pc.Folder(@"C:\Program Files\Maker");
            pc.Folder(@"C:\Program Files\Maker\Sample");
            pc.File(@"C:\Program Files\Maker\Sample\sample.exe");
            pc.File(@"C:\Program Files\Maker\Sample\help.txt");
            pc.File(@"C:\Users\Public\Desktop\Sample.lnk");
            pc.File(@"C:\Windows\System32\Tasks\SampleUpdateTask");
            pc.Programs[@"C:\Program Files\Maker\Sample\sample.exe"] = new NewProgram
            {
                Path = @"C:\Program Files\Maker\Sample\sample.exe", Version = "1.2.0", Product = "Sample"
            };
            pc.Key(Entry);
            pc.Value(Entry, "DisplayName", "Sample 1.2");
            pc.Value(Entry, "DisplayVersion", "1.2");
            pc.Value(Entry, "Publisher", "Maker Inc");
            pc.Value(Entry, "DisplayIcon", "\"C:\\Program Files\\Maker\\Sample\\sample.exe\",0");
            pc.Key(Service);
            pc.Value(Service, "Type", "16");
            pc.Value(Service, "Start", "2");
            pc.Value(Service, "ImagePath", @"C:\Program Files\Maker\Sample\service.exe");
            pc.Key(Service + @"\Parameters");
            pc.Value(Rules, "{1}", @"v2.30|Action=Allow|Active=TRUE|Dir=In|App=C:\x\sample.exe|Name=Sample in|");
            pc.Value(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Sample", "sample.exe /tray");
            pc.Key(@"HKLM\SOFTWARE\Maker");
            pc.Key(@"HKLM\SOFTWARE\Maker\Sample");
            pc.Value(@"HKLM\SOFTWARE\Maker\Sample", "Mode", "1");
        }

        [Fact]
        public void Asks_before_it_starts_anything_and_is_offline_at_first()
        {
            JObject page = Ask();
            Assert.Equal("_Start Windows Sandbox", (string)page["button"]);
            Assert.Equal(new[] { "uninstalls yes", "network no" },
                page["fields"].Select(field => field["key"] + " " + field["value"]));
            Assert.Null(sandbox.HadNetwork);
            Run();
            Assert.False(sandbox.HadNetwork);
            Run(network: "yes");
            Assert.True(sandbox.HadNetwork);
            // As long as both steps may take, for the install and the uninstall.
            Assert.Equal(40 + 2 * 61, sandbox.Limit.TotalMinutes);
        }

        [Fact]
        public void Says_why_it_can_not_start()
        {
            sandbox.Problem = "Windows Sandbox is open";
            Assert.Equal("Windows Sandbox is open", (string)Ask()["text"]);
            package["folder"] = "";
            Assert.Contains("isn't built", (string)Ask()["heading"]);
            Assert.Null(sandbox.HadNetwork);
        }

        [Fact]
        public void Installs_between_two_looks_and_as_BMC_does()
        {
            Run();
            Assert.Equal("wait, Detect, Install for real, wait, Uninstall for real, wait", string.Join(", ", pc.Runs));
            pc.Runs.Clear();
            Run(uninstalls: "no");
            Assert.DoesNotContain("Uninstall for real", pc.Runs);
        }

        [Fact]
        public void A_package_without_an_uninstall_gets_none()
        {
            Write(@"Built\Package.json", "{\"settings\":{\"actions\":[\"Install\"]}}");
            Assert.Equal("network", (string)Ask()["fields"].Single()["key"]);
            Run();
            Assert.DoesNotContain("Uninstall for real", pc.Runs);
        }

        [Fact]
        public void Shows_things_and_not_each_file()
        {
            pc.Install = InstallSample;
            JObject page = Run("no");
            Assert.Equal(new[] { "New | Sample 1.2 | 1.2, Maker Inc" }, ListCells(page, "App in Windows' list"));
            Assert.Equal(new[] { @"New | SampleSvc | C:\Program Files\Maker\Sample\service.exe, starts with Windows" },
                ListCells(page, "Service"));
            Assert.Equal(new[] { "New | SampleUpdateTask | " }, ListCells(page, "Scheduled task"));
            Assert.Equal(new[] { @"New | Sample | C:\Users\Public\Desktop" }, ListCells(page, "Shortcut"));
            Assert.Equal(new[] { @"New | Sample in | Allow, In, C:\x\sample.exe" }, ListCells(page, "Firewall rule"));
            Assert.Equal(new[] { "New | Sample | sample.exe /tray" }, ListCells(page, "Starts with Windows"));
            Assert.Equal(new[] { @"New | C:\Program Files\Maker | 2 new files" }, ListCells(page, "Files"));
            Assert.Equal(new[] { @"New | HKLM\SOFTWARE\Maker | 1 new values" }, ListCells(page, "Registry"));
        }

        [Fact]
        public void Knows_a_driver_and_a_changed_value()
        {
            pc.Value(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment", "Path", @"C:\Windows");
            pc.File(@"C:\Windows\System32\drivers\etc\hosts", "1 bytes");
            pc.File(@"C:\old.txt");
            pc.Install = now =>
            {
                now.Key(Service);
                now.Value(Service, "Type", "1");
                now.Value(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment", "Path",
                    @"C:\Windows;C:\x");
                now.File(@"C:\Windows\System32\drivers\etc\hosts", "2 bytes");
                now.Remove(@"C:\old.txt");
            };
            JObject page = Run("no");
            Assert.Single(ListCells(page, "Driver"));
            Assert.Equal(new[] { @"Changed | Path | C:\Windows;C:\x" }, ListCells(page, "Environment variable"));
            Assert.Equal(new[] { @"Gone | C:\old.txt | 1 bytes",
                @"Changed | C:\Windows\System32\drivers\etc\hosts | 2 bytes" }, ListCells(page, "Files"));
        }

        [Fact]
        public void Leaves_out_what_Windows_does_by_itself()
        {
            pc.Alone = now => now.File(@"C:\Windows\own.log", "1 bytes");
            pc.Install = now =>
            {
                now.File(@"C:\Windows\own.log", "2 bytes");
                now.Folder(@"C:\Windows\app");
                now.File(@"C:\Windows\app_old.ini");
            };
            JObject page = Run("no");
            Assert.Equal(new[] { @"New | C:\Windows\app | 0 new files", @"New | C:\Windows\app_old.ini | 1 bytes" },
                ListCells(page, "Files").OrderBy(line => line, StringComparer.Ordinal));
            Assert.StartsWith("1 things", GetRow(page, "Left out"));
        }

        [Fact]
        public void Names_the_main_program_for_the_detection()
        {
            pc.Install = InstallSample;
            Assert.Contains(@"Main program: C:\Program Files\Maker\Sample\sample.exe, version 1.2.0",
                GetRow(Run("no"), "Detection"));
        }

        [Theory]
        [InlineData("1.2", "sample.exe", true)]
        [InlineData("9.9", "sample.exe", false)]
        [InlineData("1.2", "unins000.exe", false)]
        [InlineData("1.2", "setup.exe", false)]
        public void Does_not_guess_a_main_program(string version, string file, bool isClear)
        {
            string path = @"C:\Program Files\Maker\Sample\" + file;
            pc.Install = now =>
            {
                InstallSample(now);
                now.Programs.Clear();
                now.File(path);
                now.Programs[path] = new NewProgram { Path = path, Version = version };
                now.Value(Entry, "DisplayIcon", @"C:\Windows\Installer\icon.ico");
                now.Value(Entry, "InstallLocation", @"C:\Program Files\Maker\Sample\");
            };
            string row = GetRow(Run("no"), "Detection");
            Assert.Contains(isClear ? "Main program: " + path : "isn't clear", row);
        }

        [Fact]
        public void Says_when_Windows_lists_no_app()
        {
            Assert.Contains("lists no new app", GetRow(Run(), "Detection"));
        }

        [Fact]
        public void Points_to_the_updater()
        {
            pc.Install = InstallSample;
            JObject page = Run("no");
            Assert.StartsWith("Scheduled task SampleUpdateTask.", GetRow(page, "The app's own updates"));
            Assert.Equal("1", (string)page["numbers"].Single(number => (string)number["title"] == "Updaters")["value"]);
        }

        [Fact]
        public void Suggests_to_remove_only_what_has_the_name_of_the_app()
        {
            pc.Install = now =>
            {
                InstallSample(now);
                now.Folder(@"C:\ProgramData\Maker");
                now.Folder(@"C:\ProgramData\Maker\Licenses");
                now.Folder(@"C:\ProgramData\Sample");
                now.Folder(@"C:\Users\Someone\Sample");
                now.Folder(@"C:\Program Files\Common Files\Sample");
            };
            pc.Uninstall = now =>
            {
                now.Remove(Entry);
                now.Remove(Rules);
                now.Remove(@"C:\ProgramData\Sample");
                now.Remove(@"C:\Program Files\Maker\Sample\sample.exe");
            };
            JObject page = Run();
            string script = Path.Combine(Root, "Own", "Maker.Sample 1.2", "Remove-Leftovers.ps1");
            Assert.Contains(script, GetRow(page, "After the uninstall"));
            string text = File.ReadAllText(script);
            Assert.Contains("    (Join-Path ${env:ProgramFiles} 'Maker\\Sample')\r\n)", text);
            Assert.Contains(@"    'HKLM:\SOFTWARE\Maker\Sample'", text);
            Assert.Contains("    'SampleSvc'", text);
            Assert.Contains(@"    '\SampleUpdateTask'", text);
            foreach (string other in new[] { "Licenses", "Someone", "Common Files", "ProgramData}", "'{" })
            {
                Assert.DoesNotContain(other, text);
            }
            Assert.Equal(new[] { "Left" }, page["table"]["rows"].Where(row => (string)row["cells"]["kind"] == "Service")
                .Select(row => (string)row["cells"]["left"]));
            Assert.Equal(new[] { "" }, page["table"]["rows"].Where(row => (string)row["cells"]["kind"]
                == "App in Windows' list").Select(row => (string)row["cells"]["left"]));
        }

        [Fact]
        public void Does_not_suggest_a_folder_that_was_there_before()
        {
            pc.Folder(@"C:\ProgramData\Sample");
            pc.Install = now =>
            {
                now.Folder(@"C:\ProgramData\Sample\New");
                now.Key(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\sample.exe");
            };
            JObject page = Run();
            Assert.Contains("no suggestion", GetRow(page, "After the uninstall"));
            Assert.False(File.Exists(Path.Combine(Root, "Own", "Maker.Sample 1.2", "Remove-Leftovers.ps1")));
        }

        [Fact]
        public void The_name_of_the_maker_is_not_enough()
        {
            package["name"] = "Sample.Sample";
            pc.Install = now => now.Folder(@"C:\ProgramData\Sample");
            Assert.Contains("no suggestion", GetRow(Run(), "After the uninstall"));
        }

        [Fact]
        public void A_name_can_not_bring_a_command_into_the_script()
        {
            pc.Install = now => now.Folder(@"C:\ProgramData\Sample'); calc; ('");
            Run();
            string script = Path.Combine(Root, "Own", "Maker.Sample 1.2", "Remove-Leftovers.ps1");
            Assert.Contains("(Join-Path ${env:ProgramData} 'Sample''); calc; (''')", File.ReadAllText(script));
            // PowerShell takes this quote for one of its own.
            pc.Uninstall = now => now.Folder("C:\\ProgramData\\Sample\u2019; calc; \u2019");
            Assert.Contains("no suggestion", GetRow(Run(), "After the uninstall"));
            Assert.False(File.Exists(script));
        }

        [Fact]
        public void Says_when_nothing_is_left()
        {
            pc.Install = InstallSample;
            pc.Uninstall = now => { now.Remove(@"C:\"); now.Remove("HKLM"); };
            JObject page = Run();
            Assert.Equal("Nothing is left.", GetRow(page, "After the uninstall"));
            Assert.Equal("0", (string)page["numbers"][0]["value"]);
        }

        [Fact]
        public void Lists_what_the_uninstall_itself_leaves()
        {
            pc.Uninstall = now => now.File(@"C:\Windows\uninstall.log");
            Assert.Equal(new[] { @"New | C:\Windows\uninstall.log | 1 bytes | Left" }, ListCells(Run(), "Files"));
        }

        [Fact]
        public void A_failed_install_shows_no_changes()
        {
            pc.InstallCode = 1603;
            JObject answer = Run();
            Assert.Equal("error", (string)answer["result"]);
            Assert.Contains("1603", (string)answer["text"]);
            Assert.Equal(sandbox.Folder, (string)answer["folder"]);
            Assert.DoesNotContain("Uninstall for real", pc.Runs);
        }

        [Fact]
        public void A_failed_uninstall_suggests_no_cleaning()
        {
            pc.Install = InstallSample;
            pc.UninstallCode = 1605;
            JObject page = Run();
            Assert.Contains("1605", GetRow(page, "The uninstall failed"));
            Assert.Equal("", GetRow(page, "After the uninstall"));
        }

        [Fact]
        public void The_full_list_has_every_file()
        {
            pc.Install = InstallSample;
            string[] lines = File.ReadAllLines(GetRow(Run("no"), "All files and values"));
            Assert.Contains(@"New | not tried | C:\Program Files\Maker\Sample\help.txt |  | 1 bytes", lines);
        }

        [Fact]
        public void Text_from_the_sandbox_can_not_move_the_page_around()
        {
            pc.Install = now => now.File("C:\\a\r\nb\u202Etxt.exe");
            Assert.Equal(new[] { @"New | C:\a  b txt.exe | 1 bytes" }, ListCells(Run("no"), "Files"));
        }

        [Theory]
        [InlineData("{")]
        [InlineData("{\"Changes\":[null]}")]
        [InlineData("{\"Changes\":null}")]
        public void A_damaged_result_is_an_error(string text)
        {
            Write(@"Damaged\Changes.json", text);
            Assert.Throws<PackageException>(() => ChangeReport.Read(Path.Combine(Root, "Damaged")));
        }

        [Fact]
        public void Too_many_changes_are_counted()
        {
            pc.Install = now =>
            {
                for (int number = 0; number < 4100; number++) { now.File(@"C:\" + number); }
            };
            JObject page = Run("no");
            Assert.Equal(4000, page["table"]["rows"].Count());
            Assert.Contains("misses 100 lines", GetRow(page, "Not complete"));
        }

        [Theory]
        [InlineData(@"Windows\Prefetch\A.pf", true)]
        [InlineData(@"Windows\PrefetchOther", false)]
        [InlineData(@"Users\Someone\AppData\Local\Temp\a", true)]
        [InlineData(@"Users\Someone\AppData\Local\Sample", false)]
        [InlineData(@"Users\Someone\ntuser.dat.LOG1", true)]
        [InlineData(@"Program Files\Sample", false)]
        [InlineData(@"Windows\System32\Tasks\Sample", false)]
        public void Does_not_look_where_Windows_always_writes(string path, bool isLeftOut)
        {
            Assert.Equal(isLeftOut, LeftOut.IsFile(path));
        }

        [Fact]
        public void Reads_files_and_folders()
        {
            Write(@"Look\a\b.txt", "12345");
            Write(@"Look\skip\c.txt");
            var look = new Look();
            string top = Path.Combine(Root, "Look");
            look.ReadFolder(top, path => path.EndsWith("skip"));
            Assert.Equal(new[] { @"a", @"a\b.txt" }, look.Files.Keys.Select(path => path.Substring(top.Length + 1))
                .OrderBy(path => path));
            Assert.StartsWith("5 bytes, 20", look.Files[Path.Combine(top, "a", "b.txt")]);
            Assert.Equal(Look.Folder, look.Files[Path.Combine(top, "a")]);
        }

        [Fact]
        public void Reads_keys_and_values()
        {
            string name = @"Software\PackagerTest" + Guid.NewGuid().ToString("N");
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(name + @"\Inner"))
                {
                    key.SetValue("", "one");
                    key.SetValue("Long", new string('a', 400) + "1");
                    key.SetValue("Expand", "%TEMP%", RegistryValueKind.ExpandString);
                }
                var look = new Look();
                look.ReadKey(Registry.CurrentUser, name, "HKU");
                Assert.Equal(Look.Key, look.Registry[@"HKU\Inner"]);
                Assert.Equal("one", look.Registry[Look.MakeName(@"HKU\Inner", "(Default)")]);
                Assert.Equal("%TEMP%", look.Registry[Look.MakeName(@"HKU\Inner", "Expand")]);
                string text = look.Registry[Look.MakeName(@"HKU\Inner", "Long")];
                Assert.True(text.Length < 400);
                Assert.NotEqual(text, Look.Describe(new string('a', 400) + "2"));
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(name, throwOnMissingSubKey: false); }
        }

        [Fact]
        public void Never_installs_outside_of_Windows_Sandbox()
        {
            Assert.Throws<PackageException>(() => new SandboxPc("Applications", "Maker.Sample"));
            Assert.Throws<PackageException>(() => SandboxPc.RunAsSystem(@"X:\none.ps1", "Install", true, @"X:\none"));
        }

        [Fact]
        public void The_task_also_starts_on_battery()
        {
            string text = SandboxPc.MakeTask(@"X:\A & B\run.exe", "\"a b\"").ToString();
            Assert.Contains("<DisallowStartIfOnBatteries>false<", text);
            Assert.Contains(@"<Command>X:\A &amp; B\run.exe<", text);
        }
    }
}
