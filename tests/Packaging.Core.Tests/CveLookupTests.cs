using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.CveLookup;
using Packaging.Files;
using Packaging.Plugins;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>
    /// The plugin CVE lookup with stand-ins for the two lists. CveAnswers holds what NVD really answered on 2027-01-01
    /// about three products, without the long texts.
    /// </summary>
    public class CveLookupTests : TemporaryFolder
    {
        private const string Notepad = "nvd: notepad-plus-plus / notepad++";
        private const string NotepadMaker = "maker: notepad-plus-plus / notepad-plus-plus";

        /// <summary>Answers from a file or a text, and writes down what was asked.</summary>
        private sealed class StandIn : CveSource
        {
            public StandIn(Action<string> log) : base(log) { }

            public Dictionary<string, Func<string>> Answers { get; } = new Dictionary<string, Func<string>>
            {
                ["cisa.gov"] = () => "{\"vulnerabilities\":[{\"cveID\":\"CVE-2020-0002\"}]}"
            };
            public List<string> Asked { get; } = new List<string>();
            public List<double> Waited { get; } = new List<double>();

            protected override void Wait(TimeSpan time) => Waited.Add(time.TotalSeconds);

            protected override string Read(string address)
            {
                Asked.Add(address);
                string key = Answers.Keys.FirstOrDefault(part => Uri.UnescapeDataString(address).Contains(part));
                return key != null ? Answers[key]() : throw new IOException("services.nvd.nist.gov didn't answer.");
            }
        }

        private readonly List<string> log = new List<string>();
        private readonly List<string> progress = new List<string>();
        private readonly StandIn source;
        private readonly JArray packages = new JArray();

        public CveLookupTests() => source = new StandIn(log.Add);

        private static string ReadAnswer(string name)
        {
            return File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "CveAnswers", name));
        }

        private static IReadOnlyList<CveEntry> Read(string text)
        {
            return ((JArray)JObject.Parse(text)["vulnerabilities"]).Select(item => CveEntry.Read((JObject)item["cve"]))
                .ToList();
        }

        private static string MakeList(params string[] entries)
        {
            return "{\"totalResults\":" + entries.Length + ",\"vulnerabilities\":["
                + string.Join(",", entries.Select(entry => "{\"cve\":" + entry + "}")) + "]}";
        }

        /// <summary>An entry whose maker names these versions of Sample App.</summary>
        private static string MakeEntry(string id, string versions, double score = 5, string more = "")
        {
            return "{\"id\":\"" + id + "\",\"vulnStatus\":\"Deferred\",\"metrics\":{\"cvssMetricV31\":[{\"type\":\"Primary\","
                + "\"cvssData\":{\"baseScore\":" + score.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ",\"baseSeverity\":\"MEDIUM\"}}]},\"affected\":[{\"affectedData\":[{\"vendor\":\"Sample\",\"product\":"
                + "\"Sample App\",\"versions\":[" + versions + "]" + more + "}]}]}";
        }

        private JObject AddPackage(string app, string version, string words = "", string names = "", bool isLive = true)
        {
            var saved = new JObject();
            if (words.Length > 0) { saved["words"] = words; }
            if (names.Length > 0) { saved["names"] = names; }
            var package = new JObject
            {
                ["type"] = "Applications", ["name"] = app.Replace(" ", ""), ["app"] = app, ["version"] = version,
                ["id"] = version + "-b1", ["isLive"] = isLive, ["madeAt"] = isLive ? "2020-02-01" : "2020-01-01",
                ["saved"] = saved
            };
            packages.Add(package);
            return package;
        }

        private JObject Ask(string action, JToken state = null, params string[] answers)
        {
            var given = new JObject();
            for (int index = 0; index < answers.Length; index += 2) { given[answers[index]] = answers[index + 1]; }
            JObject answer = Program.Answer(new JObject
            {
                ["action"] = action, ["answers"] = given, ["state"] = state, ["packages"] = packages.DeepClone(),
                ["ownFolder"] = Path.Combine(Root, "Own")
            }, source, log.Add, progress.Add);
            // The tool must understand each answer.
            PluginAnswer.Read(answer.ToString(Newtonsoft.Json.Formatting.None), "the test");
            return answer;
        }

        private JObject LookUp() => Ask("lookup", Ask("lookup")["state"]);

        // ----- Versions -----

        [Theory]
        [InlineData("8.9.8", "8.9.8", true)]
        [InlineData("v8.9.8", "8.9.8.0", true)]
        [InlineData("24.08 (x64)", "24.8", true)]
        [InlineData("= 8.9.6.1", "8.9.6", false)]
        [InlineData("< 8.9.8", "8.9.7", true)]
        [InlineData("< 8.9.8", "8.9.8", false)]
        [InlineData("<2.2.5", "2.2.4", true)]
        [InlineData("<= 8.5.6", "8.5.6", true)]
        [InlineData("<= 8.5.6", "8.5.7", false)]
        [InlineData(">= 8.9.4, < 8.9.6", "8.9.3", false)]
        [InlineData(">= 8.9.4, < 8.9.6", "8.9.4", true)]
        [InlineData(">= 8.9.4, < 8.9.6", "8.9.10", false)]
        [InlineData("> 2.0", "2.0", false)]
        [InlineData("prior to 73.0.3683.75", "72.0", true)]
        [InlineData("before 54.0.2840.100", "54.0.2840.100", false)]
        [InlineData("2017.011.30140 and earlier version", "17.011.30139", true)]
        [InlineData("32.0.0.114\u202fand earlier", "32.0.0.114", true)]
        [InlineData("2.2.*", "2.2.9", true)]
        [InlineData("2.2.*", "2.3", false)]
        [InlineData("1.0, 1.2", "1.2", true)]
        [InlineData("1.0, 1.2", "1.1", false)]
        // These can't be read for certain.
        [InlineData("n/a", "1.0", null)]
        [InlineData("unspecified", "1.0", null)]
        // All that there were on that day.
        [InlineData("All versions", "1.0", null)]
        [InlineData("Fixed in 3.0.7", "3.0.6", null)]
        [InlineData("20.005.3031x", "20.005.30310", null)]
        [InlineData("2018.011.20058 and earlier, 2017.011.30099 and earlier", "17.0", null)]
        [InlineData("< 2019", "16.0", null)]
        public void Reads_what_a_maker_writes_about_versions(string text, string ours, bool? expected)
        {
            Version version = VersionRange.ReadVersion(ours);
            bool?[] answers = VersionRange.ReadText(text).Select(range => range.Holds(version)).ToArray();
            Assert.Equal(expected, answers.Contains(true) ? true : answers.Contains(null) ? null : (bool?)false);
        }

        // ----- The real answers -----

        [Theory]
        [InlineData("notepad++.json", "8.9.1", 5, 17, "notepad")]
        [InlineData("notepad++.json", "8.9.7", 0, 7, "notepad")]
        [InlineData("notepad++.json", "8.9.8", 0, 0, "notepad")]
        [InlineData("vlc.json", "3.0.20", 0, 8, "vlc")]
        [InlineData("7-zip.json", "24.08", 15, 17, "7zip")]
        public void Finds_what_the_trial_found(string file, string version, int byNvd, int all, string product)
        {
            IReadOnlyList<CveEntry> entries = Read(ReadAnswer(file));
            string[] names = product == "notepad" ? new[] { Notepad, NotepadMaker }
                : product == "vlc" ? new[] { "nvd: videolan / vlc_media_player", "maker: videolan / vlc media player",
                    "maker: videolan / vlc", "maker: videolan / vlc_media_player" }
                : new[] { "nvd: 7-zip / 7-zip", "maker: 7-zip / 7-zip", "maker: 7-zip / 7zip", "maker: ipavlov / 7-zip" };
            List<CveFinding> found = CveFinding.Find(entries, names, VersionRange.ReadVersion(version))
                .Where(finding => finding.IsCertain).ToList();
            string list = string.Join("\n", found.Select(finding => finding.Entry.Id + " " + finding.Basis));
            Assert.True(byNvd == found.Count(finding => finding.Basis.StartsWith("NVD")) && all == found.Count, list);
        }

        // ----- Linking -----

        private const string SampleKey = "maker: sample / sample app";
        private const string Before2 = "{\"version\":\"1.0\",\"lessThan\":\"2.0\",\"status\":\"affected\","
            + "\"versionType\":\"custom\"}";

        private static string Title(JObject answer) => (string)answer["title"] ?? (string)answer["heading"];

        private static string[] Values(JObject page, string part)
        {
            return page["fields"].Select(field => (string)field[part]).ToArray();
        }

        private static JObject[] Rows(JObject answer) => answer["data"]["rows"].Cast<JObject>().ToArray();

        [Fact]
        public void Deletes_answers_that_are_too_old_to_use()
        {
            var cache = new CveCache(Root);
            cache.Keep("old", new JObject[0], DateTime.UtcNow);
            cache.Keep("recent", new JObject[0], DateTime.UtcNow);
            string[] before = Directory.GetFiles(Path.Combine(Root, "Answers"));
            Assert.Equal(2, before.Length);
            File.SetLastWriteTimeUtc(before[0], DateTime.UtcNow.AddHours(-13));
            cache.Keep("new", new JObject[0], DateTime.UtcNow);
            Assert.Equal(2, Directory.GetFiles(Path.Combine(Root, "Answers")).Length);
            Assert.False(File.Exists(before[0]));
        }

        [Fact]
        public void Shows_the_words_before_anything_is_sent()
        {
            AddPackage("Sample App 8.9 (64-bit x64)", "8.9.1");
            AddPackage("Linked", "1.0", "linked", SampleKey);
            AddPackage("Ours", "1.0")["saved"]["notListed"] = "yes";
            AddPackage("Old", "1.0", isLive: false);
            JObject page = Ask("link");
            Assert.Equal(new[] { "Sample App" }, Values(page, "value"));
            Assert.Contains("services.nvd.nist.gov", (string)page["intro"]);
            Assert.Empty(source.Asked);
            // The selected packages can be linked again.
            Assert.Equal(new[] { "linked", "Ours", "Sample App" }, Values(Ask("linkSelected"), "value"));
        }

        [Fact]
        public void Finds_the_names_of_a_real_product_and_saves_the_ticked_ones()
        {
            AddPackage("Notepad++", "8.9.1");
            source.Answers["Notepad"] = () => ReadAnswer("notepad++.json");
            JObject page = Ask("link", Ask("link")["state"], "words0", "Notepad++");
            string[] titles = Values(page, "title");
            // Both lists write it in their own way, and that is one line here.
            Assert.StartsWith("notepad-plus-plus by notepad-plus-plus (", titles[1]);
            Assert.Equal("yes", (string)page["fields"][1]["value"]);
            Assert.Equal("Link it to the names that are ticked", (string)page["fields"][0]["value"]);

            JObject refused = Ask("link", page["state"], "decision", "Link it to the names that are ticked");
            Assert.Equal("problems", (string)refused["type"]);

            JObject done = Ask("link", page["state"], "decision", "Link it to the names that are ticked", "name0",
                "yes", "name1", "no");
            Assert.Equal("The links are saved", Title(done));
            JToken saved = Assert.Single(done["save"]);
            Assert.Equal("8.9.1-b1", (string)saved["id"]);
            Assert.Equal("Notepad++", (string)saved["values"]["words"]);
            Assert.Equal(new[]
            {
                "maker: notepad++ / notepad++", NotepadMaker, "nvd: notepad++ / notepad++", Notepad
            }, ((string)saved["values"]["names"]).Split('\n'));
            Assert.Equal("", (string)saved["values"]["notListed"]);
        }

        private string[] ListTicked(string app, string package, string file)
        {
            AddPackage(app, "1.0")["name"] = package;
            source.Answers["keywordSearch"] = () => ReadAnswer(file);
            JObject page = Ask("link", Ask("link")["state"], "words0", app);
            return page["fields"].Where(field => (string)field["value"] == "yes").Select(field =>
                System.Text.RegularExpressions.Regex.Replace((string)field["title"], @" \(\d+\)$", "")).OrderBy(title =>
                title, StringComparer.Ordinal).ToArray();
        }

        [Fact]
        public void Ticks_no_other_product_with_the_same_name()
        {
            string[] ticked = ListTicked("Git", "Git.Git", "git.json");
            Assert.Equal(new[] { "git by git", "git by git-for-windows", "git by git-scm", "git by git_project",
                "git by n/a" }, ticked.Select(title => title.ToLowerInvariant()).OrderBy(title => title,
                StringComparer.Ordinal));
        }

        [Fact]
        public void Shows_the_same_name_of_another_maker_right_after_the_ticked_ones()
        {
            ListTicked("Git", "Git.Git", "git.json");
            packages.Clear();
            AddPackage("Git", "1.0")["name"] = "Git.Git";
            string[] titles = Values(Ask("link", Ask("link")["state"], "words0", "Git"), "title");
            Assert.Equal(new[] { "git by codesys (1)", "git by cygwin (1)" }, titles.Skip(6).Take(2).OrderBy(title =>
                title));
            // This one is a part of Jenkins, and says so.
            Assert.Contains(titles, title => title.StartsWith("git for jenkins by jenkins ("));
        }

        [Fact]
        public void Ticks_a_product_that_the_list_writes_without_its_maker()
        {
            Assert.Equal(new[] { "Microsoft Teams by Microsoft", "Microsoft Teams for Desktop by Microsoft",
                "Teams by Microsoft" }, ListTicked("Microsoft Teams", "Microsoft.Teams", "teams.json"));
        }

        [Fact]
        public void A_link_to_Git_finds_no_hole_of_a_part_for_another_program()
        {
            IReadOnlyList<CveEntry> entries = Read(ReadAnswer("git.json"));
            // It was fixed in 4.11.2 of the part for Jenkins.
            CveEntry jenkins = Assert.Single(entries, entry => entry.Id == "CVE-2022-30947");
            Assert.DoesNotContain("nvd: jenkins / git", jenkins.Claims.Select(claim => claim.Key));
            Assert.Contains("nvd: jenkins / git for jenkins", jenkins.Claims.Select(claim => claim.Key));
            string[] names = { "nvd: git_project / git", "nvd: git-scm / git" };
            Assert.DoesNotContain(CveFinding.Find(entries, names, VersionRange.ReadVersion("2.56.0.4")),
                finding => finding.Entry.Claims.All(claim => claim.Product.Contains(" for ")));
        }

        // The list names a person or an earlier maker, and no other maker fits better.
        [Theory]
        [InlineData(1, 0, true)]
        [InlineData(2, 1, true)]
        [InlineData(1, 2, false)]
        public void Ticks_an_unknown_maker_only_without_a_better_one(int others, int fitting, bool expected)
        {
            JObject Make(int number, string maker)
            {
                string name = "cpe:2.3:a:" + maker + ":sample_app:1.0:*:*:*:*:*:*:*";
                return JObject.Parse("{'id':'CVE-2020-" + number.ToString("0000") + "','configurations':[{'nodes':"
                    + "[{'cpeMatch':[{'vulnerable':true,'criteria':'" + name + "'}]}]}]}");
            }
            List<CveEntry> entries = Enumerable.Range(1, others).Select(number => Make(number, "john_doe"))
                .Concat(Enumerable.Range(10, fitting).Select(number => Make(number, "tester"))).Select(CveEntry.Read)
                .ToList();
            IReadOnlyList<Candidate> found = Candidate.List(entries, "Sample App", "Sample App", "Tester.App");
            Assert.Equal(expected, found.Single(candidate => candidate.Title.EndsWith("john_doe")).IsLikely);
            Assert.All(found.Where(candidate => candidate.Title.EndsWith("tester")), one => Assert.True(one.IsLikely));
        }

        [Fact]
        public void Goes_through_the_packages_one_by_one()
        {
            foreach (string name in new[] { "App A", "App B", "App C", "App D" }) { AddPackage(name, "1.0"); }
            source.Answers["keywordSearch"] = () => MakeList(MakeEntry("CVE-2020-0001", Before2));
            JObject page = Ask("link", Ask("link")["state"], "words0", "Sample App", "words1", "", "words2",
                "Sample App", "words3", "Sample App");
            Assert.Equal("Package 1 of 4", Title(page));
            page = Ask("link", page["state"], "decision", "Link it to the names that are ticked", "name0", "yes");
            // The second one has no words, so nobody asked about it.
            Assert.Equal("Package 3 of 4", Title(page));
            page = Ask("link", page["state"], "decision", "It is on no public list, such as our own software", "name0",
                "yes");
            JObject done = Ask("link", page["state"], "decision", "Decide later", "name0", "yes");
            Assert.Equal("Linked: 1. On no public list: 1. Left for later: 2.", (string)done["text"]);
            Assert.Equal(new[] { "AppA", "AppC" }, done["save"].Select(item => (string)item["name"]));
            Assert.Equal(new[] { SampleKey, "" }, done["save"].Select(item => (string)item["values"]["names"]));
            Assert.Equal("yes", (string)done["save"][1]["values"]["notListed"]);
        }

        [Fact]
        public void Keeps_what_was_decided_when_the_internet_goes_away()
        {
            AddPackage("App A", "1.0");
            AddPackage("App B", "1.0");
            source.Answers["Sample"] = () => MakeList(MakeEntry("CVE-2020-0001", Before2));
            JObject page = Ask("link", Ask("link")["state"], "words0", "Sample App", "words1", "Other");
            JObject done = Ask("link", page["state"], "decision", "Link it to the names that are ticked", "name0",
                "yes");
            Assert.Equal("Part of the links are saved", Title(done));
            Assert.True((bool)done["partly"]);
            Assert.Equal("AppA", (string)Assert.Single(done["save"])["name"]);
            // Nothing was decided yet, so this is an error.
            Assert.Equal("error", (string)Ask("link", Ask("link")["state"], "words0", "Other", "words1", "")["result"]);
        }

        [Theory]
        [InlineData("x")]
        [InlineData("++")]
        // 101 letters.
        [InlineData("1234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890"
            + "1")]
        public void Refuses_words_that_find_everything_or_nothing(string words)
        {
            AddPackage("Sample App", "1.0");
            JObject answer = Ask("link", Ask("link")["state"], "words0", words);
            // "++" counts as "plusplus", so it is long enough.
            Assert.Equal(words == "++" ? "error" : "problems", (string)answer["result"] ?? (string)answer["type"]);
            Assert.Equal(words == "++", source.Asked.Count > 0);
        }

        [Fact]
        public void Says_when_the_list_has_no_such_product()
        {
            AddPackage("Sample App", "1.0");
            source.Answers["keywordSearch"] = () => MakeList();
            JObject page = Ask("link", Ask("link")["state"], "words0", "Sample App");
            Assert.Equal(new[] { "Decide later", "It is on no public list, such as our own software" },
                page["fields"][0]["choices"].Select(choice => (string)choice));
            Assert.Equal("Decide later", (string)page["fields"][0]["value"]);
        }

        // ----- Looking up -----

        [Fact]
        public void Says_what_it_will_send_and_asks_nothing_before()
        {
            AddPackage("A", "7.7.7", "Sample App", SampleKey);
            AddPackage("B", "1.0", "sample app", SampleKey);
            AddPackage("C", "1.0");
            AddPackage("D", "1.0")["saved"]["notListed"] = "yes";
            JObject page = Ask("lookup");
            Assert.Equal(new[] { "Sample App", "Nothing. It gives the list of holes that are attacked", "1 package",
                "1 package" }, page["rows"].Select(row => (string)row["value"]));
            Assert.Empty(source.Asked);
        }

        [Fact]
        public void Sends_the_words_and_never_a_version_or_a_name_of_ours()
        {
            AddPackage("Our Name For It", "7.7.7", "Sample App", SampleKey);
            source.Answers["keywordSearch"] = () => MakeList(MakeEntry("CVE-2020-0001", Before2));
            LookUp();
            Assert.Equal(new[]
            {
                "https://www.cisa.gov/sites/default/files/feeds/known_exploited_vulnerabilities.json",
                "https://services.nvd.nist.gov/rest/json/cves/2.0?keywordSearch=Sample%20App&resultsPerPage=2000"
                    + "&startIndex=0"
            }, source.Asked);
        }

        [Fact]
        public void Supplies_the_worst_holes_with_what_fixes_them()
        {
            AddPackage("Sample App", "1.5", "Sample App", SampleKey);
            AddPackage("Nobody Linked", "3.0");
            // Number 2 is on CISA's list, so it comes before the one with the higher score.
            source.Answers["keywordSearch"] = () => MakeList(Enumerable.Range(1, 7).Select(number =>
                MakeEntry("CVE-2020-000" + number, Before2, number == 2 ? 1 : 10 - number)).ToArray());
            JObject answer = LookUp();
            Assert.Equal("success", (string)answer["result"]);
            Assert.Contains("With known holes: 1, and 1 of them with one that is attacked", (string)answer["text"]);
            JObject[] rows = Rows(answer);
            Assert.Equal(new[] { "CVE-2020-0002", "CVE-2020-0001", "CVE-2020-0003", "CVE-2020-0004", "CVE-2020-0005",
                null }, rows.Select(row => (string)row["cve"]));
            Assert.Equal(new[] { true, false }, rows.Take(2).Select(row => (bool)row["attacked"]));
            Assert.Equal("2.0", (string)rows[0]["fixedIn"]);
            Assert.Equal("the maker's data", (string)rows[0]["basis"]);
            Assert.Equal(7, (int)rows[0]["total"]);
            Assert.Equal("Applications/SampleApp", (string)rows[0]["package"]);
            Assert.Equal("1.5-b1", (string)rows[0]["publishedId"]);
            Assert.Equal("Not linked", (string)rows[5]["result"]);
        }

        [Theory]
        [InlineData("2.0", "None found")]
        [InlineData("1.9.9", "Affected")]
        [InlineData("2020 spring", "Check by hand")]
        public void Compares_our_version(string version, string expected)
        {
            AddPackage("Sample App", version, "Sample App", SampleKey);
            source.Answers["keywordSearch"] = () => MakeList(MakeEntry("CVE-2020-0001", Before2));
            Assert.Equal(expected, (string)Assert.Single(Rows(LookUp()))["result"]);
        }

        [Fact]
        public void Leaves_out_what_is_only_on_phones_and_what_was_rejected()
        {
            AddPackage("Sample App", "1.5", "Sample App", SampleKey);
            source.Answers["keywordSearch"] = () => MakeList(
                MakeEntry("CVE-2020-0001", Before2, 9, ",\"platforms\":[\"Android\"]"),
                MakeEntry("CVE-2020-0003", Before2, 9).Replace("Deferred", "Rejected"),
                MakeEntry("CVE-2020-0004", Before2, 3, ",\"platforms\":[\"Windows\",\"Linux\"]"));
            Assert.Equal("CVE-2020-0004", (string)Assert.Single(Rows(LookUp()))["cve"]);
        }

        [Fact]
        public void A_new_version_keeps_the_link_of_the_last_one()
        {
            AddPackage("Sample App", "1.5", "Sample App", SampleKey, false);
            AddPackage("Sample App", "1.6");
            source.Answers["keywordSearch"] = () => MakeList(MakeEntry("CVE-2020-0001", Before2));
            JObject row = Assert.Single(Rows(LookUp()));
            Assert.Equal("1.6", (string)row["version"]);
            Assert.Equal("Affected", (string)row["result"]);
        }

        [Fact]
        public void Asks_once_for_two_packages_and_not_again_the_same_day()
        {
            AddPackage("Sample A", "1.5", "Sample App", SampleKey);
            AddPackage("Sample B", "2.5", "Sample App", SampleKey);
            source.Answers["keywordSearch"] = () => MakeList(MakeEntry("CVE-2020-0001", Before2));
            string first = LookUp()["data"].ToString();
            Assert.Equal(first, LookUp()["data"].ToString());
            Assert.Single(source.Asked, address => address.Contains("nvd"));

            // A damaged answer, and one from yesterday, are asked again.
            string kept = Assert.Single(Directory.GetFiles(Path.Combine(Root, "Own", "Answers")));
            string text = File.ReadAllText(kept);
            File.WriteAllText(kept, text.Substring(0, 40));
            LookUp();
            Assert.Equal(2, source.Asked.Count(address => address.Contains("nvd")));
            JObject old = JObject.Parse(text);
            old["at"] = DateTime.UtcNow.AddHours(-13).ToString("o");
            File.WriteAllText(kept, old.ToString());
            LookUp();
            Assert.Equal(3, source.Asked.Count(address => address.Contains("nvd")));
        }

        [Fact]
        public void Reads_a_long_list_in_parts_with_a_pause()
        {
            AddPackage("Sample App", "1.5", "Sample App", SampleKey);
            string Part(string id) => MakeList(MakeEntry(id, Before2)).Replace("\"totalResults\":1",
                "\"totalResults\":2");
            source.Answers["startIndex=0"] = () => Part("CVE-2020-0001");
            source.Answers["startIndex=1"] = () => Part("CVE-2020-0003");
            Assert.Equal(new[] { "CVE-2020-0003", "CVE-2020-0001" }, Rows(LookUp()).Select(row => (string)row["cve"]));
            Assert.InRange(Assert.Single(source.Waited), 1, 6.5);
        }

        [Fact]
        public void Without_internet_it_says_so_and_supplies_nothing()
        {
            void Add(int number) => AddPackage("App " + number, "1", "Word " + number, SampleKey);
            for (int number = 1; number <= 5; number++) { Add(number); }
            source.Answers.Clear();
            JObject answer = LookUp();
            Assert.Equal("error", (string)answer["result"]);
            Assert.Null(answer["data"]);
            Assert.Contains("The numbers of the last time stay", (string)answer["text"]);
            // After three packages it is clear that there is no internet.
            Assert.Equal(3, source.Asked.Count(address => address.Contains("nvd")));
        }

        [Fact]
        public void Names_the_packages_that_it_could_not_look_up()
        {
            AddPackage("App A", "1.5", "Sample App", SampleKey);
            AddPackage("App B", "1.5", "Other", SampleKey);
            source.Answers["Sample App"] = () => MakeList(MakeEntry("CVE-2020-0001", Before2));
            source.Answers["Other"] = () => "<html>Blocked by the web filter</html>";
            JObject answer = LookUp();
            Assert.Equal("warning", (string)answer["result"]);
            Assert.True((bool)answer["partly"]);
            Assert.Contains("Looked up: 1 of 2 packages.", (string)answer["text"]);
            Assert.Contains("Not looked up: App B.", (string)answer["text"]);
            Assert.Contains("didn't answer with data", (string)answer["text"]);
            Assert.Equal("Applications/AppA", (string)Assert.Single(Rows(answer))["package"]);
        }

        [Fact]
        public void A_link_that_the_list_no_longer_has_is_not_a_clean_result()
        {
            AddPackage("App A", "1.5", "Sample App", "maker: gone / gone");
            source.Answers["keywordSearch"] = () => MakeList(MakeEntry("CVE-2020-0001", Before2));
            JObject answer = LookUp();
            Assert.Equal("error", (string)answer["result"]);
            Assert.Contains("Link it again", (string)answer["text"]);
        }

        [Theory]
        [InlineData("{}")]
        [InlineData("{\"totalResults\":5,\"vulnerabilities\":[]}")]
        [InlineData("{\"vulnerabilities\":[]}")]
        public void An_answer_in_another_form_is_not_a_clean_result(string text)
        {
            AddPackage("App A", "1.5", "Sample App", SampleKey);
            source.Answers["keywordSearch"] = () => text;
            JObject answer = LookUp();
            Assert.Equal("error", (string)answer["result"]);
            Assert.Contains("an answer that this plugin doesn't know", (string)answer["text"]);
        }

        [Fact]
        public void Waits_when_the_list_is_busy()
        {
            AddPackage("App A", "1.5", "Sample App", SampleKey);
            int tries = 0;
            source.Answers["keywordSearch"] = () => ++tries < 3 ? throw new BusyException("Busy.")
                : MakeList(MakeEntry("CVE-2020-0001", Before2));
            Assert.Equal("success", (string)LookUp()["result"]);
            Assert.Contains(15, source.Waited);
            Assert.Contains(35, source.Waited);
        }

        [Fact]
        public void Without_the_list_of_attacked_holes_it_says_what_is_missing()
        {
            AddPackage("App A", "1.5", "Sample App", SampleKey);
            source.Answers.Remove("cisa.gov");
            source.Answers["keywordSearch"] = () => MakeList(MakeEntry("CVE-2020-0001", Before2));
            JObject answer = LookUp();
            Assert.Equal("warning", (string)answer["result"]);
            Assert.Contains("the newest ones may not be marked", (string)answer["text"]);
            Assert.Single(Rows(answer));
        }

        [Fact]
        public void Says_what_to_do_when_nothing_is_linked_or_published()
        {
            Assert.Equal("There is no published package", Title(Ask("link")));
            AddPackage("App A", "1.5");
            Assert.Equal("No package is linked to the CVE list yet", Title(Ask("lookup")));
        }
    }
}
