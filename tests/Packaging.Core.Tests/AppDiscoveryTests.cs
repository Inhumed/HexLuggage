using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.AppDiscovery;
using Packaging.Files;
using Packaging.Packages;
using Packaging.Plugins;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>The plugin App discovery with made-up reports.</summary>
    public class AppDiscoveryTests : TemporaryFolder
    {
        private const string Header = "Computer,User,Name,Publisher,Version\n";

        private readonly List<string> log = new List<string>();
        private readonly JArray packages = new JArray();
        private readonly JObject choices = new JObject();
        private readonly JArray data = new JArray();
        private string fewest = "5";

        private void AddPackage(string name, string app, string version)
        {
            packages.Add(new JObject
            {
                ["type"] = "Applications", ["name"] = name, ["app"] = app, ["version"] = version, ["isLive"] = true,
                ["madeAt"] = "2020-01-01"
            });
        }

        private string WriteReport(string text, string name = "report.csv", Encoding encoding = null)
        {
            string path = Path.Combine(Root, name);
            File.WriteAllText(path, text, encoding ?? new UTF8Encoding(false));
            return path;
        }

        /// <summary>One row for each PC.</summary>
        private static string MakeRows(int pcs, string name, string publisher, string version)
        {
            return string.Concat(Enumerable.Range(1, pcs).Select(pc =>
                "PC-" + pc + ",user" + pc + ",\"" + name + "\",\"" + publisher + "\"," + version + "\n"));
        }

        /// <summary>Does what the tool does: keeps the choices and the numbers for the next question.</summary>
        private JObject Ask(string action, JToken state = null, params string[] answers)
        {
            var given = new JObject();
            for (int index = 0; index < answers.Length; index += 2) { given[answers[index]] = answers[index + 1]; }
            JObject answer = Program.Answer(new JObject
            {
                ["action"] = action, ["answers"] = given, ["state"] = state, ["packages"] = packages.DeepClone(),
                ["settings"] = new JObject { ["fewest"] = fewest }, ["choices"] = choices.DeepClone(),
                ["data"] = data.DeepClone()
            }, log.Add, delegate { });
            PluginAnswer.Read(answer.ToString(Formatting.None), "the test");
            if (answer["choices"] is JObject changes)
            {
                foreach (JProperty change in changes.Properties()) { choices[change.Name] = change.Value; }
            }
            if (answer["data"] is JObject rows)
            {
                rows["supplier"] = "Packager.AppDiscovery";
                rows["takenAt"] = "2020-01-02T03:04:05Z";
                data.Clear();
                data.Add(rows);
            }
            return answer;
        }

        private JObject ChooseFile(string path) => Ask("read", Ask("read")["state"], "file", path);

        private static string[] Accept(JObject page, params string[] changed)
        {
            return page["fields"].SelectMany(field =>
            {
                var key = (string)field["key"];
                int at = Array.IndexOf(changed, key);
                return new[] { key, at >= 0 ? changed[at + 1] : (string)field["value"] };
            }).ToArray();
        }

        private JObject Read(string path, params string[] changed)
        {
            JObject columns = ChooseFile(path);
            JObject review = Ask("read", columns["state"], Accept(columns, changed));
            return (string)review["type"] == "page" ? Ask("read", review["state"]) : review;
        }

        private JObject[] Rows => data[0]["rows"].Cast<JObject>().ToArray();

        // ----- Reading a report -----

        [Fact]
        public void Keeps_four_facts_and_never_a_PC_or_a_user()
        {
            string path = WriteReport(Header + MakeRows(7, "Sample App 1.2", "Sample, Inc.", "1.2")
                + MakeRows(6, "Sample App 1.10", "Sample Inc", "1.10") + MakeRows(3, "Rare", "Nobody", "2")
                + MakeRows(1, "Rare", "Nobody", "1"));
            JObject columns = ChooseFile(path);
            Assert.Equal(new[] { "Name", "Publisher", "Version", "(Each row is one PC)" },
                columns["fields"].Select(field => (string)field["value"]));
            JObject review = Ask("read", columns["state"], Accept(columns));
            Assert.Equal(new[] { "2", "0", "Sample, Inc., 13 PCs, 2 versions", "Nobody, 4 PCs, 2 versions" },
                review["rows"].Select(row => (string)row["value"]));
            Assert.Empty(data);

            JObject done = Ask("read", review["state"]);
            Assert.Equal("success", (string)done["result"]);
            Assert.Equal(new[] { "1.10", "1.2", "2" }, Rows.Select(row => (string)row["version"]));
            Assert.Equal(new int?[] { 6, 7, null }, Rows.Select(row => (int?)row["installed"]));
            Assert.True((bool)Rows[2]["isFew"]);
            string all = done + review.ToString() + columns + string.Concat(log);
            Assert.DoesNotContain("PC-1", all);
            Assert.DoesNotContain("user1", all);
        }

        [Theory]
        [InlineData("Name;Number of PCs\nSample;\"1,234\"\n", 1234)]
        [InlineData("Name\tCount\r\nSample\t1.234\r\n", 1234)]
        [InlineData("Software report\n2020-01-01\n\nName,Installations\n\"Sample\",12\n", 12)]
        [InlineData("Name,Devices\nSample,12\nSample,8\n", 20)]
        // Nothing but a whole number counts.
        [InlineData("Name,Devices\nSample,12\nOther,many\nOther,1.5\nOther,0\nOther,-3\n", 12)]
        public void Reads_what_programs_write(string text, int expected)
        {
            Assert.Equal("success", (string)Read(WriteReport(text))["result"]);
            Assert.Equal(expected, (int)Assert.Single(Rows)["installed"]);
        }

        [Fact]
        public void Reads_quotes_line_ends_and_other_letters()
        {
            string text = "Name,Publisher,Count\n\"A \"\"quoted\"\", name\",\"Two\nlines\",9\n"
                + "\u00dcber,M\u00fcller,8\n";
            foreach (Encoding encoding in new Encoding[] { new UTF8Encoding(false), new UTF8Encoding(true),
                Encoding.Unicode, Encoding.GetEncoding(1252) })
            {
                // The code page of this PC is the one that an old program would have used.
                if (encoding.CodePage == 1252 && Encoding.Default.CodePage != 1252) { continue; }
                Read(WriteReport(text, encoding: encoding));
                Assert.Equal(new[] { "A \"quoted\", name", "\u00dcber" }, Rows.Select(row => (string)row["name"]));
                Assert.Equal(new[] { "Two lines", "M\u00fcller" }, Rows.Select(row => (string)row["publisher"]));
            }
        }

        [Theory]
        [InlineData("<r><head a='1' b='2'/><apps><app><Name>No count</Name></app>"
            + "<app><Name>Sample</Name><Version>1.0</Version><Count>9</Count></app>"
            + "<app><Name>Other</Name><Count>8</Count><Maker>M</Maker></app></apps></r>")]
        [InlineData("<r xmlns:x='urn:x'><app Name='Sample' Version='1.0' Count='9'/><app Name='Other' Count='8'/></r>")]
        [InlineData("<r><row><c>Name</c><c>Count</c></row><row><c>Sample</c><c>9</c></row><row><c>Other</c><c>8</c>"
            + "</row></r>")]
        public void Reads_any_XML_with_an_element_for_each_row(string text)
        {
            Read(WriteReport(text, "report.xml"));
            Assert.Equal(new[] { "Sample", "Other" }, Rows.Select(row => (string)row["name"]));
            Assert.Equal(new[] { 9, 8 }, Rows.Select(row => (int)row["installed"]));
        }

        [Theory]
        [InlineData("report.csv", "", "no rows with the names")]
        [InlineData("report.csv", "Name,name\nx,1\n", "in the file twice")]
        [InlineData("report.csv", "Name,Count\n\"Sample,1\n", "in the middle of a cell")]
        [InlineData("report.xlsx", "x", "Save it as CSV")]
        [InlineData("report.xml", "<r><a x='1' y='2'>", "")]
        [InlineData("report.xml", "<Workbook xmlns='urn:schemas-microsoft-com:office:spreadsheet'/>", "Save it as CSV")]
        // A file that wants to read another one along.
        [InlineData("report.xml", "<!DOCTYPE r [<!ENTITY e SYSTEM 'file:///c:/windows/win.ini'>]><r><a x='1' y='2'>&e;"
            + "</a></r>", "")]
        [InlineData("report.xml", "<!DOCTYPE r><r><a x='1' y='2'/></r>", "")]
        public void Says_what_is_wrong_with_a_file(string name, string text, string problem)
        {
            JObject answer = ChooseFile(WriteReport(text, name));
            if ((string)answer["type"] == "page") { answer = Ask("read", answer["state"], Accept(answer)); }
            Assert.Equal("error", (string)answer["result"]);
            Assert.Contains(problem, (string)answer["text"]);
            Assert.Empty(data);
        }

        [Fact]
        public void Refuses_a_missing_file_a_column_twice_and_columns_without_apps()
        {
            Assert.Equal("This file is not there. Choose another one.",
                (string)ChooseFile(Path.Combine(Root, "missing.csv"))["problems"]["file"]);
            string path = WriteReport("Name,Empty,Count\nSample,,9\n");
            Assert.Equal("This column is chosen twice.", (string)Read(path, "publisher", "Name")["problems"]["name"]);
            Assert.Contains("No row has an app", (string)Read(path, "name", "Empty")["problems"]["name"]);
        }

        [Fact]
        public void Stops_when_the_report_changed_after_the_review()
        {
            string path = WriteReport("Name,Count\nSample,9\n");
            JObject columns = ChooseFile(path);
            JObject review = Ask("read", columns["state"], Accept(columns));
            WriteReport("Name,Count\nPC-1,9\nPC-2,9\n");
            JObject answer = Ask("read", review["state"]);
            Assert.Equal("error", (string)answer["result"]);
            Assert.Empty(data);
        }

        [Fact]
        public void Remembers_the_columns_for_the_next_report()
        {
            string text = "Title,Label,Count\nSample,Other,9\n";
            Assert.Equal("Title", (string)ChooseFile(WriteReport(text))["fields"][0]["value"]);
            Read(WriteReport(text), "name", "Label");
            Assert.Equal("Label", (string)ChooseFile(WriteReport(text))["fields"][0]["value"]);
            Assert.Equal("Name", (string)ChooseFile(WriteReport("Name,Count\nx,1\n"))["fields"][0]["value"]);
        }

        [Fact]
        public void Leaves_out_the_rarest_apps_when_there_are_too_many()
        {
            WriteReport("Name,Count\n" + string.Concat(Enumerable.Range(1, 9000).Select(number =>
                "App " + number + "x," + number + "\n")));
            JObject done = Read(Path.Combine(Root, "report.csv"));
            Assert.Equal(8000, Rows.Length);
            Assert.Equal("App 9000x", (string)Rows[0]["name"]);
            Assert.Contains("The 1000 rarest ones didn't fit", (string)done["text"]);
        }

        // ----- Sorting -----

        private const string Editor = "Has our package Sample.Editor (Applications)";

        private JObject ReadApps()
        {
            AddPackage("Sample.Editor", "Sample Editor", "2.0");
            AddPackage("Other.Editor", "Sample Editor", "2.0");
            AddPackage("Third.Tool", "Third Tool", "1.0");
            return Read(WriteReport("Name,Publisher,Version,Count\nSample Editor 1.0 (x64),\"Sample, Inc.\",1.0,30\n"
                + "Sample Editor 2.0,Sample Inc,2.0.0,20\nSample Editor 3.0,SAMPLE LLC,3.0,10\n"
                + "Runtime,Sample Inc,1.0,90\nDriver,Chip Maker,7,80\nOne PC Only,Somebody,1,1\n"));
        }

        private JObject AskForEach(string which = null, string find = "")
        {
            JObject first = Ask("sort");
            return Ask("sort", first["state"], Accept(first, "find", find, "which", which
                ?? (string)first["fields"][0]["value"]));
        }

        [Fact]
        public void Suggests_a_package_only_for_the_same_name_and_maker()
        {
            ReadApps();
            JObject page = AskForEach();
            Assert.Equal(new[] { "Runtime (90 PCs)", "Driver (80 PCs)", "Sample Editor (60 PCs)",
                "One PC Only (few PCs)" },
                page["fields"].Select(field => (string)field["title"]));
            Assert.Equal(new[] { "Decide later", "Decide later", Editor, "Decide later" },
                page["fields"].Select(field => (string)field["value"]));
            // The one of another maker can be chosen, but is not suggested. So can all others on a short page.
            string[] offered = page["fields"][2]["choices"].Select(choice => (string)choice).ToArray();
            Assert.Equal(new[] { "Decide later", Editor, "Has our package Other.Editor (Applications)",
                "Has our package Third.Tool (Applications)", "Worth a package", "Ignore: part of Windows" },
                offered.Take(6));
        }

        [Fact]
        public void Never_suggests_the_package_of_another_maker()
        {
            AddPackage("Sample.Editor", "Editor", "1.0");
            Read(WriteReport("Name,Publisher,Count\nEditor,Somebody Else,9\nEditor,,8\n"));
            JObject page = AskForEach();
            Assert.Equal(new[] { "Decide later", "Decide later" },
                page["fields"].Select(field => (string)field["value"]));
            Assert.Contains(Editor, page["fields"][0]["choices"].Select(choice => (string)choice));
        }

        [Fact]
        public void Remembers_each_choice_and_asks_only_about_the_rest()
        {
            ReadApps();
            JObject page = AskForEach();
            JObject done = Ask("sort", page["state"], Accept(page, "app0", "Ignore: part of Windows", "app1",
                "Worth a package"));
            Assert.Equal("With a package: 1. Worth a package: 1. Ignored: 1. Left for later: 1.", (string)done["text"]);
            Assert.Equal(new[] { "Applications/Sample.Editor" }, Rows.Select(row => (string)row["package"])
                .Where(name => name.Length > 0).Distinct());
            page = AskForEach();
            Assert.Equal("One PC Only (few PCs)", (string)Assert.Single(page["fields"])["title"]);

            // A new report keeps them, and somebody can change them.
            ReadApps();
            JObject newest = Rows.First(row => (string)row["version"] == "3.0");
            Assert.Equal("Applications/Sample.Editor", (string)newest["package"]);
            page = AskForEach("All, to change something", "RUNTIME");
            Assert.Equal("Ignore: part of Windows", (string)Assert.Single(page["fields"])["value"]);
            Ask("sort", page["state"], "app0", "Decide later");
            Assert.Equal(2, AskForEach()["fields"].Count());
        }

        [Fact]
        public void Finds_a_choice_again_when_the_name_ends_in_an_odd_way()
        {
            string path = WriteReport("Name,Count\n\"Sample - 1.3, 1.2,\",9\n");
            Read(path);
            JObject page = AskForEach();
            Ask("sort", page["state"], "app0", "Worth a package");
            Assert.Contains("and 0 of them are not sorted yet", (string)Read(path)["text"]);
            Assert.Equal("1", Numbers(Ask("show"))[0]);
            Assert.Equal("All, to change something", (string)Ask("sort")["fields"][0]["value"]);
        }

        [Fact]
        public void A_link_to_a_package_that_is_gone_is_open_again()
        {
            ReadApps();
            JObject page = AskForEach();
            Ask("sort", page["state"], Accept(page));
            packages.RemoveAt(0);
            Assert.Contains("Sample Editor (60 PCs)", AskForEach()["fields"].Select(field => (string)field["title"]));
        }

        [Fact]
        public void Asks_about_forty_at_a_time()
        {
            Read(WriteReport("Name,Count\n" + string.Concat(Enumerable.Range(1, 50).Select(number =>
                "App " + number + "x," + number + "\n"))));
            JObject page = AskForEach();
            Assert.Equal(40, page["fields"].Count());
            Assert.Contains("the first 40 of 50", (string)page["intro"]);
            Assert.Equal("App 50x (50 PCs)", (string)page["fields"][0]["title"]);
            Assert.Contains("No app fits", (string)AskForEach(find: "nothing")["problems"]["find"]);
        }

        // ----- The result -----

        private static string Cell(JObject page, string app, string column)
        {
            return (string)page["table"]["rows"].First(row => (string)row["cells"]["app"] == app)["cells"][column];
        }

        private static string[] Numbers(JObject page) => page["numbers"].Select(number => (string)number["value"])
            .ToArray();

        [Fact]
        public void Shows_groups_and_compares_versions()
        {
            ReadApps();
            Assert.Equal(new[] { "0", "4", "0", "0", "0", "0" }, Numbers(Ask("show")));
            JObject sort = AskForEach();
            Ask("sort", sort["state"], Accept(sort, "app0", "Ignore: part of Windows", "app1", "Worth a package"));
            JObject page = Ask("show");
            Assert.Equal(new[] { "1", "1", "1", "1", "1", "1" }, Numbers(page));
            Assert.Equal(new[] { "60", "Has a package", "3.0", "2.0", "30", "20", "10" },
                new[] { "pcs", "group", "newest", "ours", "older", "same", "newer" }.Select(column =>
                    Cell(page, "Sample Editor", column)));
            Assert.Equal("Fewer than 5", Cell(page, "One PC Only", "pcs"));
            fewest = "70";
            page = Ask("show");
            Assert.Equal(new[] { "Fewer than 70", "Few" }, new[] { Cell(page, "Sample Editor", "pcs"),
                Cell(page, "Sample Editor", "older") });
        }

        [Fact]
        public void Does_not_say_0_when_versions_can_not_be_compared()
        {
            AddPackage("Sample.App", "Sample App", "spring");
            Read(WriteReport("Name,Publisher,Version,Count\nSample App,Sample,1.0,9\n"));
            JObject sort = AskForEach();
            Ask("sort", sort["state"], Accept(sort));
            Assert.Null(Cell(Ask("show"), "Sample App", "older"));
        }

        [Fact]
        public void Says_what_to_do_without_a_report()
        {
            Assert.Equal("There is no list of installed apps yet", (string)Ask("sort")["heading"]);
            Assert.Equal("There is no list of installed apps yet", (string)Ask("show")["heading"]);
        }

        [Fact]
        public void Runs_through_the_real_tool()
        {
            PackagesFolder folder = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            Plugin plugin = Plugin.Read(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Plugins",
                "Packager.AppDiscovery"));
            string path = WriteReport("Name,Publisher,Count\n\u00dcber Sample,Sample Inc,9\n");
            PluginAnswer Run(string id, params string[][] steps)
            {
                PluginAction action = plugin.Manifest.FindAction(id);
                var run = new PluginRun(folder, new UserSettings(Path.Combine(Root, "Own")), plugin, action,
                    PluginRun.ListChosen(folder, action, new SavedPackage[0]), new PluginTests.TestGuard(),
                    (level, line) => { lock (log) { log.Add(line); } });
                PluginAnswer last = null;
                foreach (string[] step in new[] { new string[0] }.Concat(steps))
                {
                    last = run.Continue(Enumerable.Range(0, step.Length / 2).ToDictionary(index => step[2 * index],
                        index => step[2 * index + 1]), delegate { }, CancellationToken.None);
                }
                return last;
            }

            PluginAnswer read = Run("read", new[] { "file", path }, new[]
            {
                "name", "Name", "publisher", "Publisher", "version", "(The report doesn't have this)", "pcs", "Count"
            }, new string[0]);
            Assert.True(read.Result == "success", read.Title + " " + read.Text + string.Join(" ", log));
            Assert.Equal("success", Run("sort", new[] { "which", "All, to change something", "find", "\u00fcber" },
                new[] { "app0", "Worth a package" }).Result);
            PluginAnswer page = Run("show");
            Assert.Equal("Worth a package", Assert.Single(page.Table.Rows).Cells["group"]);
            Assert.Single(Directory.GetFiles(Path.Combine(Root, "Packages", "Plugin choices")));
        }
    }
}
