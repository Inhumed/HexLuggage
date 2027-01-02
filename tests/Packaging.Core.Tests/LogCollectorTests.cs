using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.LogCollector;
using Packaging.Packages;
using Packaging.Plugins;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>The plugin Log collector, with a made-up shared folder.</summary>
    public class LogCollectorTests : TemporaryFolder
    {
        // Noon, so that a test means the same day in every time zone.
        private static readonly DateTime Now = new DateTime(2027, 1, 20, 12, 0, 0, DateTimeKind.Utc);

        private readonly List<string> log = new List<string>();
        private readonly string share;
        private int collections;

        public LogCollectorTests()
        {
            share = Path.Combine(Root, "Share");
            Directory.CreateDirectory(share);
        }

        private static JObject Run(int code, double daysAgo, string version = "1.0", string package = "Sample.App",
            string step = "", string action = "Install")
        {
            return new JObject
            {
                ["package"] = package, ["version"] = version, ["action"] = action, ["exitCode"] = code,
                ["seconds"] = 3.5, ["failedStep"] = step, ["windows"] = "10.0.26100.1", ["wrapper"] = "0.19.0",
                ["time"] = Now.AddDays(-daysAgo).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)
            };
        }

        private string Send(string pc, params JObject[] results)
        {
            string name = Now.AddSeconds(-++collections).ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture);
            string file = Write("Share/" + pc + "/" + name + "/Results.json", new JObject
            {
                ["schemaVersion"] = 1, ["results"] = new JArray(results.Cast<object>().ToArray())
            }.ToString());
            return Path.GetDirectoryName(file);
        }

        private void Repeat(int count, string pc, Func<int, JObject> make)
        {
            Send(pc, Enumerable.Range(0, count).Select(make).ToArray());
        }

        /// <summary>Asks one question, and lets the real tool read the answer.</summary>
        private JObject Ask(string action, JToken state = null, params string[] answers)
        {
            var given = new JObject();
            for (int index = 0; index < answers.Length; index += 2) { given[answers[index]] = answers[index + 1]; }
            JObject answer = Program.Answer(new JObject
            {
                ["action"] = action, ["answers"] = given, ["state"] = state,
                ["packages"] = new JArray(new JObject { ["type"] = "Applications", ["name"] = "Sample.App" },
                    new JObject { ["type"] = "Applications", ["name"] = "Sample.App" },
                    new JObject { ["type"] = "Applications", ["name"] = "Sample.Twice" },
                    new JObject { ["type"] = "Scripts", ["name"] = "Sample.Twice" }),
                ["settings"] = new JObject { ["folder"] = share, ["days"] = "28" }
            }, Now, log.Add, delegate { });
            PluginAnswer.Read(answer.ToString(Formatting.None), "the test");
            return answer;
        }

        private static JToken Row(JObject page, int index = 0) => page["table"]["rows"][index];

        private static string Number(JObject page, string title)
        {
            return (string)page["numbers"].Single(number => (string)number["title"] == title)["value"];
        }

        [Fact]
        public void Counts_runs_PCs_and_what_repeats()
        {
            Send("PC-A", Run(1603, 3, step: "Main"), Run(1603, 1, step: "Main"));
            Send("PC-B", Run(1603, 1, step: "Main"), Run(0, 0.5));
            Send("PC-C", Run(1603, 0.03, step: "Main"), Run(1603, 0.02, step: "Main"), Run(1603, 0.01, step: "Main"));
            Send("PC-D", Run(0, 1), Run(3010, 2), Run(1641, 2));

            JObject page = Ask("show");
            JToken cells = Row(page)["cells"];
            Assert.Single(page["table"]["rows"]);
            Assert.Equal("6", (string)cells["runs"]);
            Assert.Equal("3", (string)cells["pcs"]);
            // PC-A on two days, and PC-C three times.
            Assert.Equal("2", (string)cells["repeating"]);
            // PC-B works again.
            Assert.Equal("2", (string)cells["still"]);
            Assert.Equal("6", Number(page, "Failed runs"));
            Assert.Equal("2", Number(page, "PCs that still fail"));
            Assert.Equal("error", (string)Row(page)["state"]);
            Assert.Contains("PCs: PC-A, PC-B, PC-C.", (string)Row(page)["detail"]);
            Assert.Equal("10 in all, 4 of them worked", (string)page["rows"][1]["value"]);
        }

        [Theory]
        // Failed and all runs in the last 7 days, then in the 7 before
        [InlineData(5, 20, 1, 20, "Worse")]
        [InlineData(1, 20, 5, 20, "Better")]
        [InlineData(2, 20, 2, 20, "About the same")]
        [InlineData(4, 10, 1, 9, "Too few to tell")]
        [InlineData(4, 10, 1, 10, "Worse")]
        [InlineData(5, 30, 0, 0, "Too few to tell")]
        public void Tells_a_trend_only_with_enough_runs(int newBad, int newRuns, int oldBad, int oldRuns,
            string expected)
        {
            Repeat(newRuns, "PC-A", index => Run(index < newBad ? 1603 : 0, 1 + index / 100.0));
            if (oldRuns > 0) { Repeat(oldRuns, "PC-B", index => Run(index < oldBad ? 1603 : 0, 8 + index / 100.0)); }
            // An open app says nothing about whether the package works.
            Repeat(30, "PC-C", index => Run(70027, 1 + index / 100.0));
            JObject page = Ask("show");
            Assert.Equal(expected, (string)Row(page)["cells"]["trend"]);
            Assert.Equal(expected == "Worse" ? "1" : "0", Number(page, "Getting worse"));
        }

        [Theory]
        [InlineData("1.0", 0, true)]
        [InlineData("1.0", 1603, false)]
        [InlineData("2.0", 0, false)]
        [InlineData("", 0, false)]
        public void Marks_what_came_with_a_version(string earlier, int code, bool isNew)
        {
            Send("PC-A", Run(code, 10, earlier), Run(1603, 1, "2.0"));
            JObject page = Ask("show");
            JToken row = page["table"]["rows"].First(entry => (string)entry["cells"]["version"] == "2.0");
            Assert.Equal(isNew, row["tags"].Any(tag => (string)tag == "new"));
            Assert.Equal(isNew, ((string)row["detail"]).Contains("It started with version 2.0."));
        }

        [Fact]
        public void A_failure_without_a_version_still_counts_as_seen_before()
        {
            Send("PC-A", Run(0, 20, "1.0"), Run(1603, 10, ""), Run(1603, 1, "2.0"));
            Assert.Equal("0", Number(Ask("show"), "New with a version"));
        }

        [Fact]
        public void Counts_a_PC_that_has_to_try_again_apart()
        {
            Send("PC-A", Run(0, 20), Run(70027, 9), Run(70027, 2));
            Send("PC-B", Run(70027, 12), Run(0, 1));
            JObject page = Ask("show");
            Assert.Equal("0", Number(page, "Failed runs"));
            Assert.Equal("1", Number(page, "Waiting long"));
            Assert.Null(page["charts"]);
            Assert.Equal("Tries again", (string)Row(page)["cells"]["trend"]);
            Assert.Equal("warning", (string)Row(page)["state"]);
            // Since its last good run, and not PC-B, which is done.
            Assert.Contains("The longest wait is 9 days.", (string)Row(page)["detail"]);
        }

        [Fact]
        public void Explains_codes_and_shows_the_lines()
        {
            JObject failed = Run(1603, 1);
            failed["lines"] = new JArray("2027-01-19 [Error] first", "2027-01-19 [Error] second");
            failed["installerError"] = "1920";
            failed["installerAction"] = "StartServices";
            Send("PC-A", failed, Run(70023, 2), Run(-5, 3));
            JObject page = Ask("show");
            string Detail(string code) => (string)page["table"]["rows"].Single(row =>
                (string)row["cells"]["code"] == code)["detail"];
            Assert.Contains("From Windows Installer: ", Detail("1603"));
            Assert.Contains("Windows Installer: error 1920, action StartServices.", Detail("1603"));
            Assert.EndsWith("first\n2027-01-19 [Error] second", Detail("1603"));
            Assert.Contains("The installer took longer than the time limit.", Detail("70023"));
            Assert.Contains("What to do: Read the logs.", Detail("70023"));
            Assert.Contains("Its maker explains it", Detail("-5"));
        }

        [Fact]
        public void Draws_the_days_and_the_failures_on_most_PCs()
        {
            Send("PC-A", Run(1603, 0), Run(1603, 2), Run(5, 2), Run(0, 2));
            Send("PC-B", Run(1603, 2));
            JObject page = Ask("show");
            JToken[] days = page["charts"][1]["bars"].ToArray();
            Assert.Equal(14, days.Length);
            Assert.Equal(new[] { 3, 0, 1 }, days.Skip(11).Select(day => (int)day["value"]));
            JToken most = page["charts"][0]["bars"][0];
            Assert.Equal("Sample.App 1.0, code 1603", (string)most["title"]);
            Assert.Equal(2, (int)most["value"]);
            JToken shown = Assert.Single(page["table"]["rows"], row => row["tags"].Any(tag =>
                (string)tag == (string)most["tag"]));
            Assert.Equal("1603", (string)shown["cells"]["code"]);
        }

        [Fact]
        public void Says_which_PCs_are_quiet()
        {
            Send("PC-A", Run(0, 1));
            Write("Share/PC-A/LastSeen.txt", "2027-01-20T02:00:00Z");
            Write("Share/PC-B/LastSeen.txt", "2027-01-02T02:00:00Z");
            Write("Share/PC-C/2027-01-03_020000/Results.json", "{\"results\":[]}");
            Write("Share/not a PC/2027-01-03_020000/Results.json", "{\"results\":[]}");
            Assert.Equal("3 PCs so far. 2 of them have been quiet for 7 days or more",
                (string)Ask("show")["rows"][0]["value"]);
        }

        [Fact]
        public void Leaves_out_what_is_old_half_done_or_sent_twice()
        {
            Send("PC-A", Run(1603, 1));
            Send("PC-A", Run(1603, 1), Run(1603, 29));
            Write("Share/PC-A/2027-01-20_010101.part/Results.json", "{ half");
            JObject page = Ask("show");
            Assert.Equal("1", (string)Row(page)["cells"]["runs"]);
            Assert.DoesNotContain("could not be read", (string)page["intro"]);
        }

        [Theory]
        [InlineData("package", "a b")]
        [InlineData("action", "Look")]
        [InlineData("exitCode", "many")]
        [InlineData("time", "yesterday")]
        public void Says_that_the_numbers_are_too_low_when_a_file_is_damaged(string entry, string value)
        {
            JObject wrong = Run(0, 1);
            wrong[entry] = value;
            Send("PC-A", wrong);
            Send("PC-B", Run(1603, 1));
            JObject page = Ask("show");
            Assert.Contains("1 files could not be read, so the numbers are too low.", (string)page["intro"]);
            Assert.Contains(log, line => line.StartsWith("Warning: PC-A\\") && line.Contains("no usable"));
            Assert.Equal("1", Number(page, "Failed runs"));
            JObject counted = Ask("count");
            Assert.Equal("warning", (string)counted["result"]);
            Assert.True((bool)counted["partly"]);
        }

        [Fact]
        public void Gives_other_plugins_numbers_without_a_PC()
        {
            Send("PC-A", Run(1603, 1, step: "Main"), Run(1603, 1.01, step: "Main"), Run(0, 2));
            Send("PC-B", Run(1603, 1, step: "Main"), Run(70027, 1, package: "Sample.Other"),
                Run(5, 1, package: "Sample.Twice"));
            JObject done = Ask("count");
            Assert.Equal("success", (string)done["result"]);
            Assert.DoesNotContain("PC-", done.ToString());
            JToken[] rows = done["data"]["rows"].ToArray();
            JToken failed = rows.Single(row => (int)row["exitCode"] == 1603);
            Assert.Equal("Applications/Sample.App 3 2 1 2027-01-19 True", string.Join(" ", new[]
            {
                "package", "runs", "pcs", "repeating", "day", "isFailure"
            }.Select(name => (string)failed[name])));
            JToken other = rows.Single(row => (string)row["name"] == "Sample.Other");
            Assert.Equal("", (string)other["package"]);
            Assert.False((bool)other["isFailure"]);
            Assert.Equal("", (string)rows.Single(row => (string)row["name"] == "Sample.Twice")["package"]);
        }

        [Fact]
        public void Shows_the_whole_text_before_it_saves_it_without_names()
        {
            JObject failed = Run(1603, 1);
            failed["lines"] = new JArray("[Error] PC-A can't reach \\\\files01\\apps for john@example.com",
                "[Error] also seen by pc-b, TESTNET\\jsample and ABC-12345");
            Send("PC-A", failed);
            Send("PC-B", Run(1603, 2), Run(5, 3, package: "Other.App"));
            JObject first = Ask("assistant");
            Assert.Equal(new[] { "All packages", "Other.App", "Sample.App" },
                first["fields"][0]["choices"].Select(choice => (string)choice));
            string target = Path.Combine(Root, "Out");
            Directory.CreateDirectory(target);
            JObject page = Ask("assistant", first["state"], "package", "Sample.App", "days", "28", "folder", target);

            Assert.Empty(Directory.GetFiles(target));
            string shown = string.Join("\n", page["rows"].Skip(1).Select(row => (string)row["value"]));
            Assert.DoesNotContain("PC-A", shown, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("PC-B", shown, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("files01", shown);
            Assert.DoesNotContain("john@", shown);
            Assert.DoesNotContain("Other.App", shown);
            Assert.Equal("Look at these", (string)page["rows"][0]["name"]);
            Assert.Equal("ABC-12345, TESTNET\\jsample", (string)page["rows"][0]["value"]);

            // What is saved is what was shown, even when a PC sends something in the meantime.
            Send("PC-C", Run(1603, 0.1));
            JObject done = Ask("assistant", page["state"]);
            Assert.Equal("success", (string)done["result"]);
            string summary = File.ReadAllText(Assert.Single(Directory.GetFiles(target, "*.md")));
            string[] runs = File.ReadAllLines(Assert.Single(Directory.GetFiles(target, "*.jsonl")));
            Assert.Equal(shown.Trim(), (summary + "\n" + string.Join("\n", runs)).Trim());
            Assert.Equal(2, runs.Length);
            Assert.Equal(new[] { "PC 1", "PC 2" }, runs.Select(run => (string)JObject.Parse(run)["pc"])
                .OrderBy(pc => pc));
        }

        [Fact]
        public void Gives_the_PCs_other_numbers_in_each_file()
        {
            string[] names = Enumerable.Range(1, 9).Select(index => "PC-" + index).ToArray();
            string Order(int seed)
            {
                var text = new PersonalText(names, new string[0], new Random(seed));
                return string.Join(",", names.Select(text.GetPc));
            }
            Assert.NotEqual(Order(1), Order(2));
        }

        [Theory]
        [InlineData(@"In C:\Users\John Sample\x", @"In C:\Users\(user)\x")]
        [InlineData(@"In C:\Users\Public\x", @"In C:\Users\Public\x")]
        [InlineData(@"From \\?\C:\x", @"From \\?\C:\x")]
        [InlineData("See https://intern.example.com/x", "See https://(server)/x")]
        [InlineData("For S-1-5-21-1-2-3-500", "For (account number)")]
        [InlineData("Card 00:11:22:AA:BB:CC", "Card (network address)")]
        [InlineData("Server 10.1.2.3 is gone", "Server (network address) is gone")]
        [InlineData("Version 10.1.2.3 is there", "Version 10.1.2.3 is there")]
        [InlineData("On sample-pc it failed", "On PC 1 it failed")]
        public void Cleans_a_line_once_more(string line, string expected)
        {
            var text = new PersonalText(new[] { "SAMPLE-PC" }, new string[0], new Random(1));
            Assert.Equal(expected, text.Clean(line));
        }

        [Fact]
        public void Deletes_only_old_results_and_only_after_the_question()
        {
            string old = Path.GetDirectoryName(Write("Share/PC-A/2026-09-01_010101/Results.json", "{}"));
            string odd = Path.GetDirectoryName(Write("Share/PC-A/2026-09-02_010101/Other.txt", "x"));
            string kept = Path.GetDirectoryName(Write("Share/PC-A/2026-10-23_010101/Results.json", "{}"));
            string strange = Path.GetDirectoryName(Write("Share/PC-A/Notes/Results.json", "{}"));
            JObject first = Ask("clean");
            Assert.Equal("problems", (string)Ask("clean", first["state"], "days", "29")["type"]);
            JObject review = Ask("clean", first["state"], "days", "90");
            Assert.Equal("_Delete 2", (string)review["button"]);
            Assert.True(Directory.Exists(old));
            JObject done = Ask("clean", review["state"]);
            Assert.False(Directory.Exists(old));
            Assert.True(Directory.Exists(odd) && Directory.Exists(kept) && Directory.Exists(strange));
            Assert.Equal("warning", (string)done["result"]);
            Assert.Equal("1 could not be deleted", (string)done["heading"]);
        }

        [Theory]
        [InlineData(1, "warning", "1 of 2 collections were deleted. Windows did not let you delete 1 of them.")]
        [InlineData(0, "error", "0 of 2 collections were deleted. Windows did not let you delete any of them.")]
        public void Says_how_many_went_when_Windows_refuses(int allowed, string result, string text)
        {
            Write("Share/PC-A/2026-09-01_010101/Results.json", "{}");
            Write("Share/PC-A/2026-09-02_010101/Results.json", "{}");
            int calls = 0;
            JObject done = new CleanPages(share, Now, log.Add, (path, name) =>
            {
                if (++calls > allowed) { throw new UnauthorizedAccessException("Denied"); }
            }).Answer(new JObject { ["before"] = "2026-10-01" }, new Dictionary<string, string>(), delegate { });
            Assert.Equal(result, (string)done["result"]);
            Assert.StartsWith(text, (string)done["text"]);
            Assert.True((bool)done["partly"]);
            Assert.Equal(2, calls);
        }

        [Fact]
        public void Explains_a_code_for_the_action_that_gave_it()
        {
            Send("PC-A", Run(1, 1, package: "Sample.One"), Run(70021, 1, "", "Sample.Two", action: "Uninstall"));
            JObject page = Ask("show");
            string Describe(string package) => (string)page["table"]["rows"].First(row =>
                (string)row["cells"]["package"] == package)["detail"];
            Assert.StartsWith("1: From the installer itself.", Describe("Sample.One"));
            Assert.StartsWith("70021: The install or uninstall itself worked, but another", Describe("Sample.Two"));
            Assert.DoesNotContain("run the install again", Describe("Sample.Two"));
            // This one has no version, and then no gap either.
            string all = page.ToString();
            Assert.Contains("\"Sample.Two, code 70021\"", all);
            Assert.Contains("\"Sample.One 1.0, code 1\"", all);
            string shown = Ask("assistant", Ask("assistant")["state"], "days", "28", "package", "All packages",
                "folder", Root).ToString();
            Assert.Contains("## Sample.Two, Uninstall", shown);
        }

        [Fact]
        public void Copies_the_scripts_with_commands_that_fit()
        {
            JObject first = Ask("script");
            JObject Go(string shared) => Ask("script", first["state"], "shared", shared, "folder", Root);
            Assert.NotNull(Go(@"D:\Results")["problems"]["shared"]);
            Assert.NotNull(Go("\\\\server\\a\" -x")["problems"]["shared"]);
            string source = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Plugins", "Packager.LogCollector",
                "Collector");
            string path = Path.Combine(Root, "Packager.ResultCollector");
            JObject done = new ScriptPages(source, "", log.Add).Answer(new JObject(), new Dictionary<string, string>
            {
                ["shared"] = @"\\server.example.com\Results\", ["folder"] = Root
            });
            Assert.Equal("success", (string)done["result"]);
            Assert.Equal(new[] { "Commands.txt", "Send-PackageResult.ps1", "Set-ResultFolderRight.ps1" },
                Directory.GetFiles(path).Select(Path.GetFileName).OrderBy(name => name));
            Assert.Contains("Send-PackageResult.ps1 -ResultFolder \"\\\\server.example.com\\Results\"\r\n",
                File.ReadAllText(Path.Combine(path, "Commands.txt")));
            Assert.NotNull(Go(@"\\server.example.com\Results")["problems"]["folder"]);
        }

        [Fact]
        public void Says_what_is_missing()
        {
            Assert.Equal("No PC has sent a result yet", (string)Ask("show")["heading"]);
            Assert.Equal("There are no results to count", (string)Ask("count")["heading"]);
            Directory.Delete(share, true);
            JObject away = Ask("show");
            Assert.Equal("error", (string)away["result"]);
            Assert.Equal("The shared folder could not be read", (string)away["heading"]);
            Assert.Equal("error", (string)Ask("clean")["result"]);
        }

        [Theory]
        [InlineData("\"day\":\"2027-01-02\"", "\"day\":\"2 January\"", "day must look like")]
        [InlineData("\"runs\":1", "\"runs\":-1", "runs must be a whole number")]
        [InlineData("\"exitCode\":5", "\"pc\":\"x\",\"exitCode\":5", "pc")]
        [InlineData("\"isFailure\":true", "\"step\":\"x\"", "needs isFailure")]
        public void Refuses_numbers_that_are_not_in_the_format(string from, string to, string problem)
        {
            const string answer = "{\"type\":\"done\",\"heading\":\"x\",\"data\":{\"format\":\"runResult\",\"place\":"
                + "\"x\",\"rows\":[{\"package\":\"\",\"name\":\"a\",\"action\":\"Install\",\"exitCode\":5,"
                + "\"day\":\"2027-01-02\",\"runs\":1,\"isFailure\":true}]}}";
            PluginAnswer.Read(answer, "the test");
            string changed = answer.Replace(from, to);
            Assert.NotEqual(answer, changed);
            Assert.Contains(problem, Assert.Throws<PackageException>(() => PluginAnswer.Read(changed, "x")).Message);
        }
    }
}
