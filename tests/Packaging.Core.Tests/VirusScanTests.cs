using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Packaging.Packages;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>The scan before a build and before publishing, with a stand-in for Microsoft Defender.</summary>
    public class VirusScanTests : TemporaryFolder
    {
        private const string Program = @"C:\Defender\MpCmdRun.exe";

        private readonly PackagesFolder packages;
        private readonly List<string> scanned = new List<string>();
        private int code;
        private string text = "Scan finished.\r\nfound no threats.\r\n";
        private Action<string> whileScanning = folder => { };

        public VirusScanTests()
        {
            packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
        }

        private VirusScanner CreateScanner(bool isOnThisPC = true, string program = Program)
        {
            return new VirusScanner(program, (started, arguments) =>
            {
                Assert.Equal(Program, started);
                Match match = Regex.Match(arguments, "^-Scan -ScanType 3 -File \"([^\"]+)\" -DisableRemediation$");
                Assert.True(match.Success, arguments);
                scanned.Add(match.Groups[1].Value);
                whileScanning(match.Groups[1].Value);
                return new KeyValuePair<int, string>(code, text.Replace("{folder}", match.Groups[1].Value));
            }, folder => isOnThisPC);
        }

        private BuildResult Build(VirusScanner scanner, string version = "1.0")
        {
            var options = new PackageOptions
            {
                Use = PackageUse.Plain, Name = "Sample.App", AppName = "Sample App", AppVersion = version, Replace = true
            };
            return new PackageBuilder(packages, null, scanner).BuildPlain(PlainSource.Read(Write("run.cmd", version)),
                options);
        }

        private PublishResult Publish()
        {
            return new PackagePublisher(packages, new PackageChecker(null), CreateScanner())
                .Publish("Applications", "Sample.App", "");
        }

        private SavedPackage Saved => SavedPackage.List(packages).Single();

        private void FindThreat()
        {
            code = 2;
            text = "Scanning {folder} found 1 threats.\r\n\r\nThreat                  : Virus:DOS/EICAR_Test_File\r\n"
                + "Resources               : 1 total\r\n    file                : {folder}\\run.cmd\r\n";
        }

        [Theory]
        [InlineData("{ \"at\": \"no date\", \"foundNothing\": true, \"version\": \"4.18\" }")]
        [InlineData("{ \"foundNothing\": true, \"version\": \"4.18\" }")]
        [InlineData("{ \"at\": \"2027-01-01T10:00:00\", \"foundNothing\": \"maybe\", \"version\": \"4.18\" }")]
        [InlineData("{ \"at\": \"2027-01-01T10:00:00\", \"foundNothing\": true }")]
        [InlineData("\"text\"")]
        public void Counts_a_damaged_entry_as_not_scanned(string entry)
        {
            Assert.Null(VirusScan.Read(JToken.Parse(entry)));
        }

        [Fact]
        public void Keeps_in_the_package_that_nothing_was_found()
        {
            BuildResult result = Build(CreateScanner());
            Assert.Empty(result.Check.Warnings);
            Assert.EndsWith(Path.Combine("Build.new", "Sample.App"), Assert.Single(scanned));
            Assert.True(Saved.Scan.IsClean);
            Assert.Equal("4.18", Saved.Scan.Version);
            Assert.InRange(Saved.Scan.At, DateTime.Now.AddMinutes(-5), DateTime.Now.AddMinutes(1));
            Assert.StartsWith("Nothing found on ", VirusScan.Describe(Saved.Scan));
            Assert.EndsWith(" by Microsoft Defender 4.18", VirusScan.Describe(Saved.Scan));
        }

        [Fact]
        public void A_threat_stops_the_build_and_the_earlier_one_stays()
        {
            Build(CreateScanner());
            FindThreat();
            string message = Assert.Throws<PackageException>(() => Build(CreateScanner(), "2.0")).Message;
            Assert.Contains("found a threat: Virus:DOS/EICAR_Test_File, run.cmd. Don't use", message);
            Assert.Equal("1.0", Saved.AppVersion);
            Assert.Equal(new[] { "Build" }, Directory.GetDirectories(packages.GetGenerated("Applications", "Sample.App"))
                .Select(Path.GetFileName));
        }

        [Theory]
        [InlineData(0, "Bedrohung               : Trojan:Win32/Sample.A!ml", "found a threat: Trojan:Win32/Sample.A!ml.")]
        [InlineData(2, "Bedrohung               : Trojan:MacOS_X/Sample", "found a threat: Trojan:MacOS_X/Sample.")]
        // A threat counts more than an error in the same scan.
        [InlineData(2, "Threat : Virus:DOS/Sample\r\nhr = 0x80070002", "found a threat: Virus:DOS/Sample.")]
        // Words that we can't read, and no error number.
        [InlineData(2, "1 Bedrohung gefunden.\r\n\r\n", "may have found a threat: 1 Bedrohung gefunden. Don't")]
        public void A_threat_counts_whatever_the_code_and_the_language(int answer, string output, string expected)
        {
            code = answer;
            text = output;
            Assert.Contains(expected, Assert.Throws<PackageException>(() => CreateScanner().Scan(Root)).Message);
        }

        // The first text is from Windows. Another language has other words, and the same number.
        [Theory]
        [InlineData(2, "Scan starting...\r\n[Failed][0x80070002] The system cannot find the file specified.\r\n")]
        [InlineData(2, "[Fehler][0x80070002] Datei nicht gefunden.")]
        [InlineData(0, "[Failed][0x80070002] The system cannot find the file specified.")]
        [InlineData(2, "")]
        [InlineData(5, "Scan finished.")]
        public void Never_takes_a_failed_scan_for_a_clean_one_or_for_a_threat(int answer, string output)
        {
            code = answer;
            text = output;
            VirusScan scan = CreateScanner().Scan(Root);
            Assert.False(scan.IsClean);
            Assert.StartsWith("It stopped with code " + answer + ".", scan.Problem);
        }

        [Fact]
        public void Says_that_it_scans_before_it_begins()
        {
            var said = new List<string>();
            VirusScanner scanner = CreateScanner();
            scanner.Report = said.Add;
            whileScanning = folder => Assert.Contains("Microsoft Defender is looking", Assert.Single(said));
            Assert.True(scanner.Scan(Root).IsClean);
            Assert.Single(scanned);
        }

        [Fact]
        public void Warns_when_the_scan_went_wrong()
        {
            code = 2;
            text = "CmdTool: Failed with hr = 0x80508023. Check C:\\Temp\\MpCmdRun.log for more information\r\n\r\n";
            string warning = Assert.Single(Build(CreateScanner()).Check.Warnings);
            Assert.Contains("didn't scan these files: It stopped with code 2. CmdTool: Failed", warning);
            Assert.False(Saved.Scan.IsClean);
            Assert.StartsWith("Not done on ", VirusScan.Describe(Saved.Scan));
            string definition = Path.Combine(packages.GetGenerated("Applications", "Sample.App"), "Definition.json");
            Assert.DoesNotContain("Temp", File.ReadAllText(definition));
        }

        [Fact]
        public void Warns_when_Defender_is_not_there_or_does_not_start()
        {
            Assert.Contains("It isn't on this PC", CreateScanner(program: "").Scan(Root).Problem);
            Assert.Empty(scanned);
            whileScanning = folder => throw new Win32Exception(5);
            Assert.Contains("could not start", CreateScanner().Scan(Root).Problem);
            whileScanning = folder => throw new TimeoutException("The limit is 60 minutes.");
            Assert.Contains("took too long", CreateScanner().Scan(Root).Problem);
        }

        [Fact]
        public void Scans_a_copy_of_files_on_a_share()
        {
            Write(@"Share\Files\run.cmd", "exit 0");
            string share = Path.Combine(Root, "Share");
            whileScanning = folder => Assert.True(File.Exists(Path.Combine(folder, "Files", "run.cmd")));
            Assert.True(CreateScanner(isOnThisPC: false).Scan(share).IsClean);
            Assert.NotEqual(share, Assert.Single(scanned));
            Assert.False(Directory.Exists(scanned[0]));
            Assert.True(File.Exists(Path.Combine(share, "Files", "run.cmd")));
        }

        [Theory]
        [InlineData(-6, true, 0)]
        [InlineData(-8, true, 1)]
        // A clock that was wrong, or a file that was changed by hand.
        [InlineData(30, true, 1)]
        [InlineData(0, false, 1)]
        [InlineData(null, true, 1)]
        public void Publishing_scans_again_when_it_was_a_while_ago(int? days, bool wasClean, int expected)
        {
            Build(CreateScanner());
            string file = Path.Combine(packages.GetGenerated("Applications", "Sample.App"), "Definition.json");
            JObject definition = JObject.Parse(File.ReadAllText(file));
            if (days == null) { definition.Remove("virusScan"); }
            else
            {
                definition["virusScan"]["at"] = DateTime.Now.AddDays(days.Value).ToString("s");
                definition["virusScan"]["foundNothing"] = wasClean;
            }
            File.WriteAllText(file, definition.ToString());
            scanned.Clear();
            Assert.Empty(Publish().Warnings);
            Assert.Equal(expected, scanned.Count);
            Assert.True(Saved.Scan.IsClean);
            if (expected == 1) { Assert.InRange(Saved.Scan.At, DateTime.Now.AddMinutes(-5), DateTime.Now.AddMinutes(1)); }
        }

        [Fact]
        public void A_threat_or_a_failed_scan_shows_when_publishing()
        {
            Build(null);
            Assert.Null(Saved.Scan);
            FindThreat();
            Assert.Contains("found a threat", Assert.Throws<PackageException>(() => Publish()).Message);
            Assert.Null(Saved.Published);
            text = "Failed with hr = 0x80508023";
            Assert.Contains("didn't scan these files", Assert.Single(Publish().Warnings));
            Assert.NotNull(Saved.Published);
        }

        [Fact]
        public void Every_part_of_the_tool_scans()
        {
            string[] files = Directory.GetFiles(SourceFolder.Path, "*.cs", SearchOption.AllDirectories);
            string[] makers = files.SelectMany(File.ReadAllLines).Where(line =>
                Regex.IsMatch(line, @"new (PackageBuilder|PackagePublisher|BulkUpdate)\(")).ToArray();
            Assert.True(makers.Length > 8);
            Assert.All(makers, line => Assert.Matches("(?i)scanner\\)", line));
        }
    }
}
