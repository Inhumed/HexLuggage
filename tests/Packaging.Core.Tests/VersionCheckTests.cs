using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Packages;
using Packaging.Plugins;
using Packaging.VersionCheck;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>The plugin Version check, with a stand-in for the script that asks winget.</summary>
    public class VersionCheckTests : TemporaryFolder
    {
        private sealed class StandIn : WingetSource
        {
            public StandIn(Action<string> log) : base(log) { }

            /// <summary>The questions, as the script gets them.</summary>
            public JObject Asked { get; private set; }
            public List<string> Lines { get; } = new List<string>();
            public int Code { get; set; }
            /// <summary>When the list was made, as the last line of the script says it.</summary>
            public string MadeAt { get; set; } = DateTime.UtcNow.AddHours(-2).ToString("yyyy-MM-ddTHH:mm:ssZ");
            public bool IsOffline { get; set; }
            public override bool HasNetwork => !IsOffline;

            public void Answer(string problem, params string[] apps)
            {
                Lines.Add(new JObject
                {
                    ["problem"] = problem,
                    ["apps"] = new JArray(apps.Select(app => app.Split('|')).Select(app => new JObject
                    {
                        ["id"] = app[0], ["name"] = app[1], ["version"] = app[2]
                    }).Cast<object>().ToArray())
                }.ToString(Formatting.None));
            }

            protected override int Run(string input, Action<string> useLine)
            {
                Asked = JObject.Parse(input);
                Lines.ForEach(useLine);
                if (Code == 0 && Lines.Count > 0) { useLine("{\"listTime\":\"" + MadeAt + "\"}"); }
                return Code;
            }
        }

        private readonly List<string> log = new List<string>();
        private readonly StandIn source;
        private readonly JArray packages = new JArray();
        private readonly JArray data = new JArray();

        public VersionCheckTests() => source = new StandIn(log.Add);

        private JObject AddPackage(string name, string version, string wingetId = "", bool isLive = true,
            string madeAt = "2020-01-01", string updatesItself = "")
        {
            var saved = new JObject();
            if (wingetId.Length > 0) { saved["wingetId"] = wingetId; }
            var package = new JObject
            {
                ["type"] = "Applications", ["name"] = name, ["app"] = name.Split('.')[1], ["version"] = version,
                ["id"] = version + "-b1", ["isLive"] = isLive, ["madeAt"] = madeAt, ["saved"] = saved,
                ["downloadAddress"] = "https://example.com/" + name, ["updatesItself"] = updatesItself
            };
            packages.Add(package);
            return package;
        }

        private void Supply(string format, params JObject[] rows)
        {
            foreach (JObject row in rows) { row["package"] = "Applications/" + row["package"]; }
            data.Add(new JObject
            {
                ["format"] = format, ["place"] = "Sample", ["takenAt"] = "2020-01-02T03:04:05Z",
                ["rows"] = new JArray(rows.Cast<object>().ToArray())
            });
        }

        /// <summary>Asks one question, and lets the real tool read the answer.</summary>
        private JObject Ask(string action, JToken state = null, params string[] answers)
        {
            var given = new JObject();
            for (int index = 0; index < answers.Length; index += 2) { given[answers[index]] = answers[index + 1]; }
            JObject answer = Program.Answer(new JObject
            {
                ["action"] = action, ["answers"] = given, ["state"] = state, ["packages"] = packages.DeepClone(),
                ["data"] = data.DeepClone(), ["settings"] = new JObject()
            }, source, log.Add, delegate { });
            PluginAnswer.Read(answer.ToString(Formatting.None), "the test");
            return answer;
        }

        private JObject Check() => Ask("check", Ask("check")["state"]);

        private static string Get(JObject page, int row, string column)
        {
            return (string)page["table"]["rows"][row]["cells"][column];
        }

        [Fact]
        public void Shows_what_it_asks_for_and_never_sends_a_version()
        {
            AddPackage("Sample.App", "1.2.3", "Sample.App");
            AddPackage("Sample.Other", "2.0", "sample.app");
            AddPackage("Sample.Open", "2.0");
            JObject page = Ask("check");
            Assert.Null(source.Asked);
            Assert.Equal("_Check 2 packages", (string)page["button"]);
            Assert.Equal(new[] { "Sample.App", "1 package", "0 packages" },
                page["rows"].Select(row => (string)row["value"]));
            source.Answer("", "Sample.App|Sample App|1.3");
            Ask("check", page["state"]);
            Assert.Equal("{\"questions\":[{\"id\":\"Sample.App\"}]}", source.Asked.ToString(Formatting.None));
        }

        [Fact]
        public void Supplies_what_winget_knows()
        {
            AddPackage("Sample.Newer", "1.9", "Sample.Newer");
            AddPackage("Sample.Same", "1.10.0", "Sample.Same");
            AddPackage("Sample.Gone", "1.0", "Sample.Gone");
            AddPackage("Sample.Zero", "1.0");
            source.Answer("");
            source.Answer("", "Sample.Newer|Newer|1.10");
            source.Answer("", "Sample.Same.Beta|Same Beta|9", "Sample.Same|Same|1.10");
            JObject done = Check();
            Assert.Equal("warning", (string)done["result"]);
            Assert.Null(done["partly"]);
            Assert.Contains("Checked: 3 of 3 packages. winget has a newer version for: 1.", (string)done["text"]);
            Assert.Contains("Not in the list any more: Gone.", (string)done["text"]);
            Assert.Equal(new[] { "Gone Not found ", "Newer Found 1.10", "Same Found 1.10", "Zero Not linked " },
                done["data"]["rows"].Select(row => ((string)row["package"]).Split('.')[1] + " " + row["result"] + " "
                    + row["version"]));
        }

        [Fact]
        public void Goes_on_when_one_question_has_no_answer()
        {
            AddPackage("Sample.Bad", "1.0", "Sample.Bad");
            AddPackage("Sample.Good", "1.0", "Sample.Good");
            source.Answer("It took too long");
            source.Answer("", "Sample.Good|Good|1.0");
            JObject done = Check();
            Assert.True((bool)done["partly"]);
            Assert.Contains("Not checked: Bad.", (string)done["text"]);
            // Nothing is known about it, and that is not the same as not found.
            Assert.Equal("Applications/Sample.Good", (string)Assert.Single(done["data"]["rows"])["package"]);
            Assert.Contains("Error: Sample.Bad: It took too long", log);
        }

        [Fact]
        public void Keeps_the_age_of_the_list_and_not_of_the_question()
        {
            AddPackage("Sample.App", "1.0", "Sample.App");
            source.Answer("", "Sample.App|App|1.0");
            JObject done = Check();
            Assert.Equal("success The check is done", done["result"] + " " + done["heading"]);
            Assert.Equal(source.MadeAt, (string)done["data"]["rows"][0]["sourceTime"]);
            string time = DateTimeOffset.Parse(source.MadeAt).ToLocalTime().ToString("g");
            Assert.StartsWith("winget's list is from " + time + ". Checked: 1 of 1", (string)done["text"]);

            var supply = (JObject)done["data"].DeepClone();
            supply["takenAt"] = "2020-01-02T03:04:05Z";
            data.Add(supply);
            Assert.Equal("From " + time, (string)Ask("show")["rows"][0]["value"]);
            ((JObject)supply["rows"][0]).Remove("sourceTime");
            data[0] = supply;
            Assert.StartsWith("Age of the list not known. Asked ", (string)Ask("show")["rows"][0]["value"]);
        }

        [Theory]
        [InlineData(true, 2, "This PC has no network")]
        [InlineData(false, 25, "winget did not get a newer list")]
        [InlineData(false, 0, "how old that is can't be told")]
        public void Warns_when_winget_used_an_old_list(bool isOffline, int hours, string expected)
        {
            AddPackage("Sample.App", "1.0", "Sample.App");
            source.Answer("", "Sample.App|App|1.0");
            source.IsOffline = isOffline;
            source.MadeAt = hours == 0 ? "" : DateTime.UtcNow.AddHours(-hours).ToString("yyyy-MM-ddTHH:mm:ssZ");
            JObject done = Check();
            Assert.Equal("warning The check is done, with an old list", done["result"] + " " + done["heading"]);
            Assert.Contains(expected, (string)done["text"]);
            Assert.Null(done["partly"]);
            Assert.Equal(hours == 0, done["data"]["rows"][0]["sourceTime"] == null);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(2, 1)]
        public void Keeps_the_old_numbers_when_winget_does_not_work(int code, int answers)
        {
            AddPackage("Sample.App", "1.0", "Sample.App");
            source.Code = code;
            if (answers > 0) { source.Answer("", "Sample.App|App|1.0"); }
            JObject done = Check();
            Assert.Equal("error", (string)done["result"]);
            Assert.Null(done["data"]);
            Assert.Contains("code " + code + " after " + answers + " of 1", (string)done["text"]);

            source.Code = 0;
            source.Lines.Clear();
            source.Answer("No internet");
            done = Check();
            Assert.Equal("error No internet", done["result"] + " " + ((string)done["text"]).Substring(0, 11));
            source.Lines[0] = "no JSON";
            Assert.Contains("can't be read", (string)Check()["text"]);
        }

        [Fact]
        public void Says_only_once_why_winget_has_no_list()
        {
            foreach (string name in new[] { "Sample.App", "Sample.Other", "Sample.Third" })
            {
                AddPackage(name, "1.0", name);
                source.Answer("No list");
            }
            Assert.Equal("error", (string)Check()["result"]);
            Assert.Equal("Error: No list", Assert.Single(log, line => line.Contains("No list")));

            // Different reasons are all there, each with its app.
            log.Clear();
            source.Lines.Clear();
            source.Answer("No list");
            source.Answer("Too slow");
            source.Answer("Too slow");
            Assert.Equal("error", (string)Check()["result"]);
            Assert.Equal(3, log.Count(line => line.StartsWith("Error: Sample.")));
        }

        [Fact]
        public void A_new_version_keeps_the_link()
        {
            AddPackage("Sample.App", "1.0", "Sample.App", isLive: false);
            AddPackage("Sample.App", "2.0", madeAt: "2020-02-01");
            source.Answer("", "Sample.App|App|2.0");
            Assert.Contains("newer version for: 0.", (string)Check()["text"]);
            Assert.Equal("Every package is linked already", (string)Ask("link")["heading"]);
            Assert.Equal("page", (string)Ask("linkSelected")["type"]);
        }

        [Fact]
        public void Suggests_an_app_and_saves_what_the_person_chose()
        {
            AddPackage("Google.Chrome", "1.0")["app"] = "Google Chrome 1.0 (x64)";
            AddPackage("Sample.Tool", "1.0")["app"] = "Tool";
            AddPackage("Sample.Twin", "1.0")["app"] = "Twin";
            AddPackage("Sample.Zone", "1.0")["app"] = "Zone";
            JObject words = Ask("link");
            Assert.Equal(new[] { "Google Chrome", "Tool", "Twin", "Zone" },
                words["fields"].Select(field => (string)field["value"]));
            source.Answer("", "Google.Chrome.Beta|Google Chrome Beta|2", "Google.Chrome|Google Chrome|1.5");
            source.Answer("", "Other.Tool|Tool|3", "Sample.ToolKit|Tool|4.0");
            source.Answer("", "Other.Twin|Twin|3");
            source.Answer("Too slow");
            JObject page = Ask("link", words["state"], "words0", "Google Chrome", "words1", "Tool", "words2", "Twin",
                "words3", "Zone");
            Assert.Equal("{\"words\":\"Google Chrome\",\"id\":\"Google.Chrome\"}",
                source.Asked["questions"][0].ToString(Formatting.None));
            // The same maker and name is a suggestion. The same name of another maker is not.
            Assert.Equal(new[] { "1. Google.Chrome, Google Chrome 1.5", "1. Sample.ToolKit, Tool 4.0", "Decide later",
                "Decide later" }, page["fields"].Select(field => (string)field["value"]));
            Assert.Contains("gave no answer", (string)page["fields"][3]["hint"]);

            JObject done = Ask("link", page["state"], "app0", "2. Google.Chrome.Beta, Google Chrome Beta 2",
                "app1", "Decide later", "app2", "winget doesn't have it, such as our own software", "app3",
                "Decide later");
            Assert.Equal("Linked: 1. Not in winget: 1. Left for later: 2.", (string)done["text"]);
            Assert.Equal("{\"wingetId\":\"Google.Chrome.Beta\",\"notListed\":\"\"}",
                done["save"][0]["values"].ToString(Formatting.None));
            Assert.Equal("Sample.Twin {\"wingetId\":\"\",\"notListed\":\"yes\"}", done["save"][1]["name"] + " "
                + done["save"][1]["values"].ToString(Formatting.None));
        }

        [Fact]
        public void Searches_only_for_the_words_that_are_left()
        {
            AddPackage("Sample.App", "1.0");
            AddPackage("Sample.Secret", "1.0");
            JToken state = Ask("link")["state"];
            Assert.Contains("2 to 100", (string)Ask("link", state, "words0", "a")["problems"]["words0"]);
            Assert.Equal("Nothing was linked", (string)Ask("link", state, "words0", "", "words1", " ")["heading"]);
            Assert.Null(source.Asked);
            source.Answer("", "Sample.App|App|1");
            JObject page = Ask("link", state, "words0", "App", "words1", "");
            Assert.DoesNotContain("Secret", source.Asked.ToString());
            Assert.Equal("Sample.App", (string)Ask("link", page["state"], "app0", (string)page["fields"][0]["value"])
                ["save"][0]["values"]["wingetId"]);
        }

        [Fact]
        public void Asks_for_ten_packages_at_a_time()
        {
            for (int number = 10; number < 22; number++) { AddPackage("Sample.App" + number, "1.0"); }
            JObject page = Ask("link");
            Assert.Equal(10, page["fields"].Count());
            Assert.Contains("the first 10 of 12 packages", (string)page["intro"]);
        }

        [Theory]
        [InlineData("1.10", "Newer version found", "1.10")]
        [InlineData("1.9.0.0", "No newer version known", "1.9.0.0")]
        [InlineData("1.8", "winget is behind", "1.8")]
        [InlineData("2024", "Not known", "")]
        [InlineData("Latest", "Not known", "")]
        public void Compares_ours_with_winget(string theirs, string expected, string newest)
        {
            AddPackage("Sample.App", "1.9", "Sample.App");
            Supply("availableVersion", new JObject
            {
                ["package"] = "Sample.App", ["result"] = "Found", ["version"] = theirs, ["externalId"] = "Sample.App"
            });
            JObject page = Ask("show");
            Assert.Equal(expected + " " + newest, Get(page, 0, "result") + " " + Get(page, 0, "newest"));
            Assert.Contains("winget has version " + theirs, (string)page["table"]["rows"][0]["detail"]);
        }

        private static JObject Hole(string package, string fixedIn, string id = "1.0-b1", string cve = "CVE-2020-0001")
        {
            var row = new JObject
            {
                ["package"] = package, ["version"] = "1.0", ["publishedId"] = id, ["result"] = "Affected",
                ["cve"] = cve,
                ["severity"] = "High", ["attacked"] = true, ["basis"] = "sample list"
            };
            if (fixedIn.Length > 0) { row["fixedIn"] = fixedIn; }
            return row;
        }

        [Fact]
        public void A_security_hole_counts_most_and_then_what_is_on_the_PCs()
        {
            foreach (string name in new[] { "Hole", "Pc", "Open", "Same", "Past" })
            {
                AddPackage("Sample." + name, "1.0", "Sample." + name);
            }
            AddPackage("Sample.Zeta", "1.0", "Sample.Zeta", updatesItself: "no");
            Supply("availableVersion", new[] { "Hole", "Pc", "Open", "Same", "Past", "Zeta" }.Select(name => new JObject
            {
                ["package"] = "Sample." + name, ["result"] = "Found", ["version"] = "1.0", ["externalId"] = name
            }).ToArray());
            Supply("vulnerability", Hole("Sample.Hole", "1.2"), Hole("Sample.Hole", "1.10", cve: "CVE-2020-0002"),
                Hole("Sample.Open", ""), Hole("Sample.Past", "1.2", "0.9-b1"));
            Supply("inventory", new JObject { ["package"] = "Sample.Pc", ["name"] = "Pc", ["version"] = "1.1" },
                new JObject { ["package"] = "Sample.Pc", ["name"] = "Pc", ["version"] = "0.9" },
                new JObject { ["package"] = "Sample.Pc", ["name"] = "Pc" });
            JObject page = Ask("show");
            // The ones that only we update come first within a result.
            Assert.Equal(new[] { "Hole Update needed 1.10", "Pc Newer version exists 1.1",
                "Zeta No newer version known 1.0", "Open No newer version known 1.0", "Past No newer version known 1.0",
                "Same No newer version known 1.0" }, page["table"]["rows"].Select(row => row["cells"]["app"] + " "
                    + row["cells"]["result"] + " " + row["cells"]["newest"]));
            string[] details = page["table"]["rows"].Select(row => (string)row["detail"]).ToArray();
            Assert.StartsWith("Our version has the security hole CVE-2020-0001 (High, attacked in real life).",
                details[0]);
            Assert.Contains("https://example.com/Sample.Hole", details[0]);
            Assert.Contains("Only a new package updates this app.", details[2]);
            Assert.Contains("No version is known that fixes it.", details[3]);
            Assert.DoesNotContain("security hole", details[4]);
            Assert.Equal(new[] { "1", "1", "0", "4", "0" }, page["numbers"].Select(number => (string)number["value"]));
        }

        [Fact]
        public void Says_what_is_missing_when_nothing_was_checked()
        {
            AddPackage("Sample.App", "1.0");
            AddPackage("Sample.Linked", "1.0", "Sample.Linked");
            AddPackage("Sample.Own", "1.0")["saved"]["notListed"] = "yes";
            JObject page = Ask("show");
            Assert.Equal(new[] { "It is not linked to winget.", "winget was not asked about it yet.",
                "Somebody said that winget doesn't have it." },
                page["table"]["rows"].Select(row => (string)row["detail"]));
            Assert.All(page["rows"], row => Assert.StartsWith("Not known.", (string)row["value"]));
            packages.Clear();
            Assert.Equal("There is no published package", (string)Ask("show")["heading"]);
            Assert.Equal("No package is linked to winget yet", (string)Ask("check")["heading"]);
        }

        [Fact]
        public void The_plugin_brings_its_script_and_the_module_of_Microsoft()
        {
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Plugins", "Packager.VersionCheck");
            Assert.True(File.Exists(Path.Combine(folder, "Find-WingetApp.ps1")));
            Assert.True(File.Exists(Path.Combine(folder, "Packager.Plugin.psm1")));
            string module = Path.Combine(folder, "Microsoft.WinGet.Client");
            Assert.Contains("'1.30.320'", File.ReadAllText(Path.Combine(module, "Microsoft.WinGet.Client.psd1")));
            Assert.True(File.Exists(Path.Combine(module, "NOTICE.txt")));
            Assert.Equal(new[] { "x64" }, Directory.GetDirectories(Path.Combine(module, "net48", "SharedDependencies"))
                .Select(Path.GetFileName));
        }
    }
}
