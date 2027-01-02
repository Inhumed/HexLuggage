using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;
using Packaging.HexHerald;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>The plugin that reads from Intune, with a stand-in for Microsoft's sign-in and for Graph.</summary>
    public class HexHeraldTests
    {
        private const string Token = "made-up-token";
        private const string Tenant = "00000000-0000-0000-0000-00000000000a";
        private const string OtherTenant = "00000000-0000-0000-0000-00000000000b";
        private const string Graph = "https://graph.microsoft.com/beta/deviceAppManagement/mobileApps";
        private const string Win32 = "#microsoft.graph.win32LobApp";

        private readonly List<string> log = new List<string>();
        private readonly List<string> progress = new List<string>();
        private readonly FakeSite site;
        private readonly JObject settings = new JObject
        {
            ["clientId"] = "00000000-0000-0000-0000-000000000001", ["tenant"] = Tenant
        };
        private JArray packages = new JArray(Package("Sample.App", "2.0"));
        private JArray data = new JArray();

        public HexHeraldTests() => site = new FakeSite(log.Add);

        private sealed class FakeSite : IntuneSite
        {
            public FakeSite(Action<string> log) : base(log) { }

            /// <summary>What comes for each address, one after the other.</summary>
            public Queue<object> Answers { get; } = new Queue<object>();
            public List<string> Asked { get; } = new List<string>();
            public List<TimeSpan> Waits { get; } = new List<TimeSpan>();
            public bool NeedsPerson { get; set; }

            public override string SignIn(HeraldSettings settings, bool canAsk, out string account)
            {
                if (NeedsPerson && !canAsk) { throw new NotDoneException("Windows needs you"); }
                account = "sample@example.com";
                return Token;
            }

            protected override void Wait(TimeSpan time) => Waits.Add(time);

            protected override WebAnswer Get(string address, string token)
            {
                Assert.Equal(Token, token);
                Asked.Add(address);
                object answer = Answers.Count > 0 ? Answers.Dequeue() : new WebAnswer(404, "{}", null);
                return answer is Exception error ? throw error : (WebAnswer)answer;
            }
        }

        private static string Id(int number) => "00000000-0000-0000-0001-" + number.ToString("d12");

        private static JObject Package(string name, string version, string apps = null, string id = "b1",
            bool isLive = true, string status = "Validated")
        {
            var saved = new JObject();
            if (apps != null) { saved["apps1"] = apps; }
            return new JObject
            {
                ["type"] = "Applications", ["name"] = name, ["app"] = name.Replace('.', ' '), ["version"] = version,
                ["id"] = id, ["isLive"] = isLive, ["status"] = status, ["madeAt"] = "2027-01-02T03:04:05Z",
                ["saved"] = saved
            };
        }

        /// <summary>A link as the plugin saves it.</summary>
        private static string Link(params int[] apps) => string.Join(" ", apps.Select(app => Tenant + "/" + Id(app)));

        /// <summary>An app as Microsoft Graph describes it, with some of the entries that we don't use.</summary>
        private static JObject App(int number, string name, string version, bool? isAssigned = true,
            string state = "published", string kind = Win32)
        {
            var app = new JObject
            {
                ["@odata.type"] = kind, ["id"] = Id(number), ["displayName"] = name, ["publisher"] = "Sample",
                ["largeIcon"] = null, ["displayVersion"] = version, ["publishingState"] = state,
                ["roleScopeTagIds"] = new JArray("0")
            };
            if (isAssigned != null) { app["isAssigned"] = isAssigned; }
            return app;
        }

        private static WebAnswer Page(string next, params JObject[] apps)
        {
            var page = new JObject { ["value"] = new JArray(apps.Cast<object>().ToArray()) };
            if (next.Length > 0) { page["@odata.nextLink"] = next; }
            return new WebAnswer(200, page.ToString(Formatting.None), null);
        }

        private JObject Ask(string action, JToken state = null, params string[] answers)
        {
            var given = new JObject();
            for (int index = 0; index < answers.Length; index += 2) { given[answers[index]] = answers[index + 1]; }
            JObject answer = Program.Answer(new JObject
            {
                ["action"] = action, ["answers"] = given, ["state"] = state?.DeepClone(), ["packages"] = packages,
                ["data"] = data, ["settings"] = settings
            }, site, log.Add, progress.Add);
            // The tool refuses an answer that isn't in its format.
            PluginAnswer.Read(answer.ToString(Formatting.None), "the test");
            return answer;
        }

        /// <summary>Reads the apps, and keeps the numbers as the tool does.</summary>
        private JObject ReadAll(params JObject[] apps)
        {
            site.Answers.Enqueue(Page("", apps));
            return ReadAll();
        }

        private JObject ReadAll()
        {
            JObject done = Ask("read", Ask("read")["state"]);
            if (done["data"] != null)
            {
                var supply = (JObject)done["data"].DeepClone();
                supply["supplier"] = "Packager.HexHerald";
                supply["takenAt"] = "2027-01-20T08:00:00Z";
                data = new JArray(supply);
            }
            return done;
        }

        private JObject ShowRow(string name = "Sample.App")
        {
            return (JObject)Ask("show")["table"]["rows"].Single(row => (string)row["cells"]["package"] == name);
        }

        /// <summary>What is there after the tool saved it: it doesn't keep an empty value.</summary>
        private static JObject Keep(JToken values)
        {
            return new JObject(((JObject)values).Properties().Where(value => (string)value.Value != ""));
        }

        private static string[] Choices(JObject page, int field = 0)
        {
            return page["fields"][field]["choices"].Select(choice => (string)choice).ToArray();
        }

        [Theory]
        [InlineData("", Tenant, "application ID")]
        [InlineData("not-an-id", Tenant, "application ID")]
        [InlineData("00000000-0000-0000-0000-000000000001", "", "tenant ID")]
        [InlineData("00000000-0000-0000-0000-000000000001", "example.com", "tenant ID")]
        public void Needs_both_ids_first(string clientId, string tenant, string problem)
        {
            settings["clientId"] = clientId;
            settings["tenant"] = tenant;
            JObject answer = Ask("read");
            Assert.Equal("error", (string)answer["result"]);
            Assert.Contains(problem, (string)answer["text"]);
        }

        [Fact]
        public void Says_what_it_reads_before_it_signs_in()
        {
            JObject page = Ask("read");
            Assert.Contains("changes nothing", (string)page["intro"]);
            Assert.Contains(Tenant, page["rows"].ToString());
            Assert.Empty(site.Asked);
        }

        [Fact]
        public void Reads_every_page_and_supplies_the_windows_apps()
        {
            packages = new JArray(Package("Sample.App", "2.0", Link(1)));
            site.Answers.Enqueue(Page(Graph + "?$skiptoken=2", App(1, "Sample App", "1.0"),
                App(7, "Phone app", null, kind: "#microsoft.graph.iosStoreApp")));
            site.Answers.Enqueue(Page("", App(2, "Other", "3.1", isAssigned: null), App(3, " ", null, false)));
            JObject done = ReadAll();
            Assert.Equal("success", (string)done["result"]);
            Assert.Equal(new[] { Graph, Graph + "?$skiptoken=2" }, site.Asked);
            Assert.Equal("Intune", (string)done["data"]["place"]);
            Assert.Equal("deployment", (string)done["data"]["format"]);
            JArray expected = JArray.Parse("[{package:'Applications/Sample.App',externalId:'" + Id(1)
                + "',externalName:'Sample App',version:'1.0',assigned:true},{package:'',externalId:'" + Id(2)
                + "',externalName:'Other',version:'3.1'},{package:'',externalId:'" + Id(3)
                + "',externalName:'(no name)',assigned:false}]");
            Assert.Equal(expected.ToString(), done["data"]["rows"].ToString());
        }

        [Fact]
        public void Counts_an_app_once_that_comes_twice()
        {
            site.Answers.Enqueue(Page(Graph + "?$skiptoken=2", App(1, "Sample App", "1.0")));
            site.Answers.Enqueue(Page("", App(1, "Sample App", "1.1")));
            Assert.Equal("1.1", (string)ReadAll()["data"]["rows"].Single()["version"]);
        }

        [Fact]
        public void Supplies_nothing_when_a_later_page_fails()
        {
            site.Answers.Enqueue(Page(Graph + "?$skiptoken=2", App(1, "Sample App", "1.0")));
            site.Answers.Enqueue(new WebAnswer(500, "{\"error\":{\"code\":\"Broken\",\"message\":\"Sample\"}}", null));
            JObject done = ReadAll();
            Assert.Equal("error", (string)done["result"]);
            Assert.Contains("code 500, Broken: Sample. The numbers of the last time stay", (string)done["text"]);
            Assert.Null(done["data"]);
        }

        [Theory]
        [InlineData("https://graph.example.com/next")]
        [InlineData("http://graph.microsoft.com/next")]
        [InlineData("https://graph.microsoft.com.example.com/next")]
        public void Sends_the_sign_in_to_no_other_place(string next)
        {
            site.Answers.Enqueue(Page(next, App(1, "Sample App", "1.0")));
            JObject done = ReadAll();
            Assert.Contains("somewhere else", (string)done["text"]);
            Assert.Single(site.Asked);
        }

        [Fact]
        public void Ends_when_the_pages_go_in_a_circle()
        {
            site.Answers.Enqueue(Page(Graph, App(1, "Sample App", "1.0")));
            Assert.Contains("doesn't end", (string)ReadAll()["text"]);
        }

        [Theory]
        [InlineData("<html>Blocked</html>")]
        [InlineData("{}")]
        [InlineData("{\"value\":[1]}")]
        public void Refuses_an_answer_that_is_no_list(string text)
        {
            site.Answers.Enqueue(new WebAnswer(200, text, null));
            JObject done = ReadAll();
            Assert.Contains("no list of apps", (string)done["text"]);
            Assert.Null(done["data"]);
        }

        [Fact]
        public void Names_the_reason_when_the_account_may_not_read()
        {
            site.Answers.Enqueue(new WebAnswer(403, "{\"error\":{\"code\":\"Forbidden\",\"message\":\"No\"}}", null));
            Assert.Contains("Your account may not read the apps", (string)ReadAll()["text"]);
        }

        [Fact]
        public void Waits_as_long_as_microsoft_asks()
        {
            site.Answers.Enqueue(new WebAnswer(429, "", TimeSpan.FromSeconds(7)));
            Assert.Equal("success", (string)ReadAll(App(1, "Sample App", "1.0"))["result"]);
            Assert.Equal(TimeSpan.FromSeconds(7), site.Waits.Single());
        }

        [Fact]
        public void Stops_when_windows_needs_the_person_and_may_not_ask()
        {
            site.NeedsPerson = true;
            JObject page = Ask("read");
            JObject done = Ask("read", page["state"], "signIn", "Stop");
            Assert.Equal("error", (string)done["result"]);
            Assert.Empty(site.Asked);
        }

        [Fact]
        public void Leaves_out_an_app_whose_upload_is_not_finished()
        {
            packages = new JArray(Package("Sample.App", "2.0", Link(1)));
            JObject done = ReadAll(App(1, "Sample App", "2.0", state: "notPublished"), App(2, "Other", "1.0"));
            Assert.Contains("upload isn't finished: 1 app.", (string)done["text"]);
            Assert.Single(done["data"]["rows"]);
            Assert.Equal("Not in Intune", (string)ShowRow()["cells"]["result"]);
            Assert.Contains("1 linked app was not found", (string)ShowRow()["detail"]);
        }

        [Fact]
        public void Warns_when_intune_shows_nothing()
        {
            JObject done = ReadAll(new JObject[0]);
            Assert.Equal("warning", (string)done["result"]);
            Assert.Contains("may not see them", (string)done["text"]);
        }

        [Fact]
        public void Keeps_the_token_out_of_everything()
        {
            site.Answers.Enqueue(new WebAnswer(401, "", null));
            JObject failed = ReadAll();
            JObject done = ReadAll(App(1, "Sample App", "1.0"));
            string all = failed.ToString() + done + string.Join("\n", log) + string.Join("\n", progress);
            Assert.DoesNotContain(Token, all);
        }

        [Theory]
        [InlineData("1.0", "Older in Intune", "older")]
        [InlineData("2.0", "Same version", "same")]
        [InlineData("2.0.0.0", "Same version", "same")]
        [InlineData("10.0", "Newer in Intune", "newer")]
        [InlineData("new", "Can't be compared", "unclear")]
        [InlineData(null, "Can't be compared", "unclear")]
        public void Compares_the_linked_app_with_the_live_version(string version, string result, string tag)
        {
            packages = new JArray(Package("Sample.App", "2.0", Link(1)),
                Package("Sample.App", "1.0", id: "b0", isLive: false));
            ReadAll(App(1, "A name that says nothing", version));
            JObject row = ShowRow();
            Assert.Equal(result, (string)row["cells"]["result"]);
            Assert.Equal(version ?? "Not known", (string)row["cells"]["there"]);
            Assert.Equal(tag, (string)row["tags"].Single());
            Assert.Equal("1", (string)Ask("show")["numbers"].Single(number => (string)number["tag"] == tag)["value"]);
        }

        [Fact]
        public void Takes_the_newest_of_several_apps_and_says_when_only_the_old_one_is_assigned()
        {
            packages = new JArray(Package("Sample.App", "2.0", Link(1, 2)));
            ReadAll(App(1, "Sample App 1.0", "1.0"), App(2, "Sample App 2.0", "2.0", isAssigned: false));
            JObject row = ShowRow();
            Assert.Equal("Same version", (string)row["cells"]["result"]);
            Assert.Equal("2.0", (string)row["cells"]["there"]);
            Assert.Equal("No", (string)row["cells"]["assigned"]);
            Assert.Contains("PCs still get the older one", (string)row["detail"]);
            ReadAll(App(1, "Sample App 1.0", "1.0"), App(2, "Sample App 2.0", "2.0"));
            Assert.DoesNotContain("PCs still get", (string)ShowRow()["detail"]);
        }

        [Fact]
        public void Never_links_by_the_name_alone()
        {
            JObject done = ReadAll(App(1, "Sample App", "2.0"));
            Assert.Equal("", (string)done["data"]["rows"].Single()["package"]);
            Assert.Contains("Maybe there, but not linked: 1", (string)done["text"]);
            Assert.Equal("Maybe there, not linked", (string)ShowRow()["cells"]["result"]);
        }

        [Fact]
        public void Lists_what_is_not_in_intune_and_leaves_out_legacy()
        {
            packages = new JArray(Package("Sample.App", "2.0"), Package("Old.App", "1.0", status: "Legacy"),
                Package("New.Build", "1.0", id: "", isLive: false));
            JObject done = ReadAll(App(1, "Something else", "2.0"));
            Assert.Contains("Not in Intune: 1.", (string)done["text"]);
            Assert.Equal("Not in Intune", (string)Ask("show")["table"]["rows"].Single()["cells"]["result"]);
        }

        [Fact]
        public void Shows_the_last_reading_without_a_sign_in()
        {
            Assert.Contains("Nothing was read", (string)Ask("show")["heading"]);
            // Numbers of another supplier have no business here.
            data = new JArray(new JObject
            {
                ["supplier"] = "Sample.Numbers", ["format"] = "deployment", ["place"] = "Intune",
                ["takenAt"] = "2027-01-20T08:00:00Z", ["rows"] = new JArray()
            });
            Assert.Contains("Nothing was read", (string)Ask("show")["heading"]);
            ReadAll(App(1, "Other", "2.0"));
            int before = site.Asked.Count;
            Assert.Equal("1", (string)Ask("show")["rows"][1]["value"]);
            Assert.Equal(before, site.Asked.Count);
        }

        [Fact]
        public void Links_what_a_person_chose()
        {
            packages = new JArray(Package("Sample.App", "2.0", Link(5)), Package("Other.Tool", "1.0"));
            ReadAll(App(1, "Sample App", "2.0"), App(2, "Sample App Viewer", "9.0"), App(3, "Unrelated", "1.0"));
            JObject page = Ask("link");
            Assert.Single(page["fields"]);
            Assert.Equal("Decide later", (string)page["fields"][0]["value"]);
            string[] choices = Choices(page);
            Assert.Equal(new[]
            {
                "Decide later", "1. Sample App, version 2.0, assigned", "2. Sample App Viewer, version 9.0, assigned",
                "None of these is our package"
            }, choices);
            JObject done = Ask("link", page["state"], "app0", choices[1]);
            JToken save = done["save"].Single();
            Assert.Equal("Sample.App b1", save["name"] + " " + save["id"]);
            Assert.Equal(Link(5, 1), (string)save["values"]["apps1"]);
            Assert.Empty(Ask("link", page["state"], "app0", "Decide later")["save"]);
        }

        [Fact]
        public void Asks_only_once_about_an_app_that_is_another_one()
        {
            ReadAll(App(1, "Sample App", "2.0"));
            JObject page = Ask("link");
            JToken values = Ask("link", page["state"], "app0", "None of these is our package")["save"][0]["values"];
            Assert.Equal(Link(1), (string)values["declined1"]);
            packages[0]["saved"] = Keep(values);
            Assert.Equal("There is nothing to link", (string)Ask("link")["heading"]);
            Assert.Equal("Not in Intune", (string)ShowRow()["cells"]["result"]);
        }

        [Fact]
        public void Refuses_one_app_for_two_packages()
        {
            packages = new JArray(Package("Sample.App", "2.0"), Package("Sample.App2", "2.0"));
            packages[1]["app"] = "Sample App";
            ReadAll(App(1, "Sample App", "2.0"));
            JObject page = Ask("link");
            string choice = Choices(page)[1];
            Assert.Contains("another package", (string)Ask("link", page["state"], "app0", choice, "app1", choice)
                ["problems"]["app1"]);
        }

        [Fact]
        public void Finds_an_app_with_another_name_by_words()
        {
            ReadAll(App(1, "Renamed thing", "2.0"), App(2, "Sample App", "2.0"));
            JObject words = Ask("linkSelected");
            Assert.Equal("Sample App", (string)words["fields"][0]["value"]);
            JObject page = Ask("linkSelected", words["state"], "words0", "thing");
            Assert.Equal("1. Renamed thing, version 2.0, assigned", Choices(page)[1]);
            Assert.Equal(new[] { "Decide later" }, Choices(Ask("linkSelected", words["state"], "words0", "")));
        }

        [Fact]
        public void Offers_no_app_of_a_package_that_is_not_selected()
        {
            packages = new JArray(Package("Sample.App", "2.0"), Package("Sample.AppPro", "2.0", Link(1)));
            ReadAll(App(1, "Sample App", "2.0"));
            packages = new JArray(Package("Sample.App", "2.0"));
            JObject words = Ask("linkSelected");
            Assert.Equal(new[] { "Decide later" }, Choices(Ask("linkSelected", words["state"], "words0", "Sample")));
        }

        [Fact]
        public void Offers_no_app_that_was_linked_after_the_last_reading()
        {
            packages = new JArray(Package("Sample.App", "2.0"), Package("Sample.App2", "2.0"));
            packages[1]["app"] = "Sample App";
            ReadAll(App(1, "Sample App", "2.0"));
            Assert.Equal(2, Ask("link")["fields"].Count());
            packages[0]["saved"]["apps1"] = Link(1);
            Assert.Equal("There is nothing to link", (string)Ask("link")["heading"]);
        }

        [Fact]
        public void Removes_links_for_good()
        {
            packages = new JArray(Package("Sample.App", "2.0", Link(1)));
            ReadAll(App(1, "Sample App", "2.0"));
            JObject words = Ask("linkSelected");
            JObject page = Ask("linkSelected", words["state"], "words0", "Sample App");
            JToken values = Ask("linkSelected", page["state"], "app0", "Remove the links of this package")
                ["save"][0]["values"];
            // The older version still has the link, and it must not come back from there.
            packages = new JArray(Package("Sample.App", "2.0"),
                Package("Sample.App", "1.0", Link(1), id: "b0", isLive: false));
            packages[0]["saved"] = Keep(values);
            Assert.Equal("Maybe there, not linked", (string)ShowRow()["cells"]["result"]);
        }

        [Fact]
        public void A_new_version_keeps_the_links_of_the_one_before()
        {
            packages = new JArray(Package("Sample.App", "3.0", id: "b2"),
                Package("Sample.App", "2.0", Link(1), isLive: false));
            ReadAll(App(1, "Renamed", "2.0"));
            Assert.Equal("Older in Intune", (string)ShowRow()["cells"]["result"]);
        }

        [Fact]
        public void Keeps_the_links_of_another_tenant_apart()
        {
            string elsewhere = OtherTenant + "/" + Id(1);
            packages = new JArray(Package("Sample.App", "2.0", elsewhere));
            ReadAll(App(1, "Sample App", "2.0"));
            Assert.Equal("Maybe there, not linked", (string)ShowRow()["cells"]["result"]);
            JObject page = Ask("link");
            JToken save = Ask("link", page["state"], "app0", Choices(page)[1])["save"][0];
            Assert.Equal(elsewhere + " " + Link(1), (string)save["values"]["apps1"]);
        }

        [Fact]
        public void Says_when_two_packages_have_the_same_app()
        {
            packages = new JArray(Package("Sample.App", "2.0", Link(1)), Package("Other.Tool", "2.0", Link(1)));
            ReadAll(App(1, "Sample App", "2.0"));
            Assert.Contains("linked to Other.Tool too", (string)ShowRow()["detail"]);
        }

        [Theory]
        [InlineData("Sample App", "Sample App 2.0 (x64)", true)]
        [InlineData("7-Zip", "7Zip 24", true)]
        [InlineData("Notepad++", "Notepad", false)]
        [InlineData("Notepad", "Notepad++", true)]
        [InlineData("R", "Reader", false)]
        [InlineData("R", "R 4.4", true)]
        [InlineData("Sample App", "App Sample Edition", true)]
        [InlineData("Sample App", "Sample", false)]
        public void Finds_similar_names(string ours, string theirs, bool isSimilar)
        {
            packages[0]["app"] = ours;
            ReadAll(App(1, theirs, "2.0"));
            Assert.Equal(isSimilar ? "Maybe there, not linked" : "Not in Intune", (string)ShowRow()["cells"]["result"]);
        }

        [Fact]
        public void Stays_inside_the_limits_of_a_page()
        {
            packages = new JArray(Enumerable.Range(1, 12).Select(number => Package("Sample.App" + number, "1.0"))
                .Cast<object>().ToArray());
            foreach (JToken package in packages) { package["app"] = new string('a', 120); }
            ReadAll(Enumerable.Range(1, 60).Select(number => App(number, new string('a', 400), "1.0")).ToArray());
            JObject page = Ask("link");
            Assert.Equal(10, page["fields"].Count());
            Assert.Contains("first 10 of 12 packages", (string)page["intro"]);
            Assert.Contains("first 30 of 60", (string)page["fields"][0]["hint"]);
            var saved = (JArray)Ask("link", page["state"], "app0", "None of these is our package")["save"];
            // What was saved comes back whole, although it takes several values.
            packages[0]["saved"] = Keep(saved[0]["values"]);
            page = Ask("link");
            Assert.Equal("", (string)page["fields"][0]["hint"]);
            Assert.Equal(30, page["state"]["found"][0].Count());
            packages[0]["saved"] = new JObject
            {
                ["apps1"] = Link(Enumerable.Range(101, 13).ToArray()),
                ["apps2"] = Link(Enumerable.Range(114, 13).ToArray()),
                ["apps3"] = Link(Enumerable.Range(127, 13).ToArray())
            };
            page = Ask("link");
            saved = (JArray)Ask("link", page["state"], "app0", Choices(page)[1])["save"];
            // The list is full, so the oldest link goes and the new one is there.
            Assert.StartsWith(Link(102), (string)saved[0]["values"]["apps1"]);
            Assert.EndsWith((string)page["state"]["found"][0][0], (string)saved[0]["values"]["apps3"]);
        }
    }
}
