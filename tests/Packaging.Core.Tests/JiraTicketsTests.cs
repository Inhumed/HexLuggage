using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.JiraTickets;
using Packaging.Plugins;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>The plugin that makes Jira tickets, with a stand-in for Jira and for the window.</summary>
    public class JiraTicketsTests : TemporaryFolder
    {
        private const string Token = "made-up-token-for-tests";
        private const string Site = "https://example.atlassian.net";
        private const string Form = Site + "/servicedesk/customer/portal/7/group/12/create/34";

        private readonly List<string> log = new List<string>();
        private readonly List<string> progress = new List<string>();
        private readonly FakeJira jira = new FakeJira();
        private readonly FakeTokens tokens = new FakeTokens();
        private readonly JObject settings = new JObject { ["form"] = Form, ["email"] = "sample@example.com" };
        private JArray packages = new JArray(Package("Sample.App", "1.0", "b1"));
        private JArray data = new JArray(Newer("Sample.App", "1.1"));

        private sealed class FakeTokens : ITokenSource
        {
            public string Token { get; set; } = JiraTicketsTests.Token;
            public int Count { get; private set; }

            public string Get(string email, string host)
            {
                Assert.Equal("sample@example.com", email);
                Assert.Equal("example.atlassian.net", host);
                Count++;
                return Token;
            }
        }

        /// <summary>Answers as Jira's documentation says.</summary>
        private sealed class FakeJira
        {
            public List<string> Asked { get; } = new List<string>();
            public List<JObject> Made { get; } = new List<JObject>();
            public List<KeyValuePair<string, string>> Comments { get; } = new List<KeyValuePair<string, string>>();
            public List<KeyValuePair<string, string>> Open { get; } = new List<KeyValuePair<string, string>>();
            public Func<string, string, object> Instead { get; set; } = (method, address) => null;
            public string[] Required { get; set; } = { "summary", "description" };
            public bool OnlyTakesGateway { get; set; }
            public string Query { get; private set; } = "";

            public WebAnswer Answer(string method, string address, string signIn, string json)
            {
                Asked.Add(method + " " + address);
                object instead = Instead(method, address);
                if (instead is Exception error) { throw error; }
                if (instead != null) { return (WebAnswer)instead; }
                if (address.EndsWith("/_edge/tenant_info"))
                {
                    Assert.Equal("", signIn);
                    return Good("{\"cloudId\":\"11111111-2222-3333-4444-555555555555\"}");
                }
                Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("sample@example.com:" + Token)),
                    signIn);
                const string gateway = "https://api.atlassian.com/ex/jira/11111111-2222-3333-4444-555555555555";
                if (OnlyTakesGateway && !address.StartsWith(gateway)) { return new WebAnswer(401, "", null); }
                string path = address.Replace(gateway, "").Replace(Site, "");
                const string desk = "/rest/servicedeskapi/servicedesk/7";
                if (method == "GET")
                {
                    if (path == desk) { return Good("{\"projectKey\":\"HELP\"}"); }
                    if (path == desk + "/requesttype/34") { return Good("{\"id\":\"34\"}"); }
                    if (path == desk + "/requesttype/34/field")
                    {
                        return Good(new JObject
                        {
                            ["requestTypeFields"] = new JArray(new[] { "summary", "description", "room" }.Select(id =>
                                new JObject { ["fieldId"] = id, ["name"] = id, ["required"] = Required.Contains(id) }))
                        }.ToString());
                    }
                    const string search = "/rest/api/3/search/jql?maxResults=50&fields=summary&jql=";
                    Assert.StartsWith(search, path);
                    return Search(Uri.UnescapeDataString(path.Substring(search.Length)));
                }
                JObject sent = JObject.Parse(json);
                if (path == "/rest/servicedeskapi/request")
                {
                    Made.Add(sent);
                    return new WebAnswer(201, "{\"issueKey\":\"HELP-" + (100 + Made.Count) + "\"}", null);
                }
                Assert.Matches(@"^/rest/servicedeskapi/request/HELP-\d+/comment$", path);
                Assert.True((bool)sent["public"]);
                Comments.Add(new KeyValuePair<string, string>(path.Split('/')[4], (string)sent["body"]));
                return new WebAnswer(201, "{}", null);
            }

            private WebAnswer Search(string query)
            {
                Query = query;
                Assert.StartsWith("project = \"HELP\" AND statusCategory != Done AND ", query);
                IEnumerable<KeyValuePair<string, string>> hits = query.Contains("issuekey in (")
                    ? Open.Where(issue => query.Contains("\"" + issue.Key + "\"")) : Open;
                return Good(new JObject
                {
                    ["issues"] = new JArray(hits.Select(issue => new JObject
                    {
                        ["key"] = issue.Key, ["fields"] = new JObject { ["summary"] = issue.Value }
                    }))
                }.ToString());
            }

            private static WebAnswer Good(string text) => new WebAnswer(200, text, null);

            public void AddOpen(string key, string title) => Open.Add(new KeyValuePair<string, string>(key, title));
        }

        private sealed class FakeSite : JiraSite
        {
            private readonly FakeJira jira;

            public FakeSite(FakeJira jira, TicketSettings settings, string token, Action<string> log,
                Action<string> progress) : base(settings.Form, settings.Email, token, log, progress)
            {
                this.jira = jira;
            }

            protected override void Wait(TimeSpan time) { }

            protected override WebAnswer Send(string method, string address, string signIn, string json)
            {
                return jira.Answer(method, address, signIn, json);
            }
        }

        private static JObject Package(string name, string version, string id, bool isLive = true, JObject saved = null)
        {
            return new JObject
            {
                ["type"] = "Applications", ["name"] = name, ["app"] = name.Replace('.', ' '), ["version"] = version,
                ["id"] = id, ["isLive"] = isLive, ["madeAt"] = isLive ? "2027-01-02T03:04:05Z" : "2027-01-01T03:04:05Z",
                ["downloadAddress"] = "https://example.com/download", ["saved"] = saved ?? new JObject()
            };
        }

        private static JObject Supply(string format, params JObject[] rows)
        {
            var all = new JArray(rows.Cast<object>().ToArray());
            PluginRows.Read(new JObject { ["format"] = format, ["place"] = "Test", ["rows"] = all.DeepClone() }, "it");
            return new JObject
            {
                ["format"] = format, ["place"] = "Test", ["takenAt"] = "2027-01-20T08:00:00Z", ["rows"] = all
            };
        }

        private static JObject Newer(string name, string version)
        {
            return Supply(PluginRows.AvailableVersion, new JObject
            {
                ["package"] = "Applications/" + name, ["result"] = "Found",
                ["version"] = version, ["externalId"] = "Sample.Id"
            });
        }

        private static JObject Hole(string name = "Sample.App", string fixedIn = "1.1")
        {
            return Supply(PluginRows.Vulnerability, new JObject
            {
                ["package"] = "Applications/" + name, ["version"] = "1.0", ["publishedId"] = "b1",
                ["result"] = "Affected", ["cve"] = "CVE-2099-0001", ["severity"] = "High", ["score"] = 8,
                ["attacked"] = true, ["fixedIn"] = fixedIn, ["basis"] = "Sample"
            });
        }

        private JObject Ask(JObject state = null, JObject answers = null, string action = "make")
        {
            var question = new JObject
            {
                ["action"] = action, ["settings"] = settings, ["answers"] = answers ?? new JObject(),
                ["state"] = state, ["packages"] = packages, ["data"] = data, ["ownFolder"] = Root,
                ["packagesFolder"] = @"X:\Packages"
            };
            // Each question starts the program anew, so nothing but text gets from one to the next.
            JObject answer = Program.Answer(JObject.Parse(question.ToString()), tokens, (own, token) =>
                new FakeSite(jira, own, token, log.Add, progress.Add), log.Add, progress.Add);
            PluginAnswer.Read(answer.ToString(Formatting.None), "the plugin");
            return answer;
        }

        /// <summary>Through all pages, with the same choice for every app.</summary>
        private JObject Make(string choice = "yes")
        {
            JObject review = Review(choice);
            return (string)review["type"] == "page" ? Ask((JObject)review["state"]) : review;
        }

        private JObject Review(string choice = "yes")
        {
            JObject page = Ask();
            Assert.Equal("page", (string)page["type"]);
            return Ask((JObject)page["state"], new JObject(page["fields"].Select(field =>
                new JProperty((string)field["key"], choice))));
        }

        private JObject Tell(string choice = "yes")
        {
            JObject page = Ask(action: "published");
            return (string)page["type"] != "page" ? page : Ask((JObject)page["state"],
                new JObject(page["fields"].Select(field => new JProperty((string)field["key"], choice))), "published");
        }

        private static JObject Saved(JObject answer) => (JObject)answer["save"].Single()["values"];

        /// <summary>What the tool does with the values.</summary>
        private void Keep(JObject answer)
        {
            foreach (JToken save in answer["save"])
            {
                JToken package = packages.Single(one => one["name"].Equals(save["name"])
                    && one["id"].Equals(save["id"]));
                foreach (JProperty value in ((JObject)save["values"]).Properties())
                {
                    if ((string)value.Value == "") { ((JObject)package["saved"]).Remove(value.Name); }
                    else { package["saved"][value.Name] = value.Value; }
                }
            }
        }

        [Theory]
        [InlineData(Form, "7", "34")]
        [InlineData(" https://EXAMPLE.atlassian.net/servicedesk/customer/portal/7/create/34?x=1 ", "7", "34")]
        public void Reads_the_address_of_the_form(string address, string desk, string type)
        {
            JiraForm form = JiraForm.Parse(address);
            Assert.Equal(new[] { "example.atlassian.net", desk, type }, new[] { form.Host, form.DeskId, form.TypeId });
        }

        [Theory]
        [InlineData("")]
        [InlineData("http://example.atlassian.net/servicedesk/customer/portal/7/create/34")]
        [InlineData("https://example.atlassian.net.example.com/servicedesk/customer/portal/7/create/34")]
        [InlineData("https://example.com/servicedesk/customer/portal/7/create/34")]
        [InlineData("https://sample@example.com/.atlassian.net/servicedesk/customer/portal/7/create/34")]
        [InlineData("https://example.atlassian.net/servicedesk/customer/portal/7")]
        public void The_token_goes_to_no_other_address(string address)
        {
            settings["form"] = address;
            Assert.Equal("The settings are not complete", (string)Ask()["heading"]);
            Assert.Equal(0, tokens.Count);
        }

        [Fact]
        public void Needs_an_email_address()
        {
            settings["email"] = "sample:person@example.com";
            Assert.Contains("email address", (string)Ask()["text"]);
        }

        [Fact]
        public void Makes_exactly_the_ticket_that_was_shown()
        {
            data.Add(Hole());
            JObject review = Review();
            Assert.Equal("_Send 1 text to Jira", (string)review["button"]);
            Assert.Empty(jira.Asked);
            JObject done = Ask((JObject)review["state"]);
            JToken sent = jira.Made.Single();
            Assert.Equal("7", (string)sent["serviceDeskId"]);
            Assert.Equal("34", (string)sent["requestTypeId"]);
            JToken row = review["rows"].Single();
            Assert.Equal("[Sample.App] Update 1.0 to 1.1", (string)row["name"]);
            Assert.Equal((string)row["name"], (string)sent["requestFieldValues"]["summary"]);
            Assert.Equal((string)row["value"], (string)sent["requestFieldValues"]["description"]);
            Assert.Equal("success", (string)done["result"]);
            Assert.Contains("HELP-101: " + Site + "/browse/HELP-101", (string)done["text"]);
            Assert.Equal("HELP-101", (string)Saved(done)["ticket"]);
            Assert.Equal("1.1", (string)Saved(done)["ticketVersion"]);
            Assert.Equal("b1", (string)done["save"][0]["id"]);
        }

        [Fact]
        public void The_text_says_how_it_is_known()
        {
            data.Add(Hole());
            data.Add(Supply(PluginRows.Inventory, new JObject
            {
                ["package"] = "Applications/Sample.App", ["name"] = "Sample App", ["version"] = "1.0",
                ["installed"] = 12
            }));
            var text = (string)Review()["rows"][0]["value"];
            foreach (string part in new[]
            {
                "Our version: 1.0", "Newer version: 1.1", "winget has it, and the public list", "CVE-2099-0001",
                "used in real attacks", "Installed on: 12 PCs", "https://example.com/download"
            }) { Assert.Contains(part, text); }
        }

        [Fact]
        public void Only_a_security_fix_is_ticked_and_it_comes_first()
        {
            packages = new JArray(Package("Alpha.App", "1.0", "b1"), Package("Sample.App", "1.0", "b1"));
            data = new JArray(Newer("Alpha.App", "1.1"), Newer("Sample.App", "1.1"), Hole());
            Assert.Equal(new[] { "Sample App: 1.0 to 1.1 yes", "Alpha App: 1.0 to 1.1 no" },
                Ask()["fields"].Select(field => field["title"] + " " + field["value"]));
        }

        [Fact]
        public void Nothing_known_is_not_called_up_to_date()
        {
            data = new JArray();
            JObject answer = Ask();
            Assert.Equal("No app is known to be out of date", (string)answer["heading"]);
            Assert.Contains("Start them first", (string)answer["next"]);
        }

        [Fact]
        public void A_page_never_has_too_many_fields()
        {
            string[] names = Enumerable.Range(10, 45).Select(number => "App" + number).ToArray();
            packages = new JArray(names.Select(name => Package(name, "1.0", "b1")));
            data = new JArray(names.Select(name => Newer(name, "1.1")));
            JObject page = Ask();
            Assert.Equal(39, page["fields"].Count());
            Assert.Contains("6 more apps", (string)page["rows"][0]["value"]);
        }

        [Fact]
        public void A_saved_ticket_is_not_made_again()
        {
            Keep(Make());
            JObject answer = Ask();
            Assert.Equal("Every outdated app has a ticket", (string)answer["heading"]);
            Assert.Contains("HELP-101", (string)answer["text"]);
        }

        [Fact]
        public void After_Stop_the_ticket_is_still_known()
        {
            // The tool never got this answer.
            Make();
            JObject answer = Ask();
            Assert.Equal("Every outdated app has a ticket", (string)answer["heading"]);
            Assert.Equal("HELP-101", (string)Saved(answer)["ticket"]);
            Keep(answer);
            Assert.Empty(Ask()["save"]);
        }

        [Fact]
        public void An_open_ticket_stops_a_second_one()
        {
            jira.AddOpen("HELP-1", "Other words about Sample.App");
            jira.AddOpen("HELP-2", "[Sample.App] Update 0.9 to 1.0");
            JObject done = Make();
            Assert.Empty(jira.Made);
            Assert.Contains("summary ~ \"\\\"Sample.App\\\"\"", jira.Query);
            Assert.Equal("warning", (string)done["result"]);
            Assert.Equal("HELP-2", (string)Saved(done)["foundTicket"]);
            Assert.DoesNotContain("HELP-1:", (string)done["text"]);
        }

        [Fact]
        public void A_found_ticket_is_linked_without_a_token()
        {
            jira.AddOpen("HELP-2", "[Sample.App] Update 0.9 to 1.0");
            Keep(Make());
            int asked = tokens.Count;
            JObject review = Review("Link HELP-2");
            Assert.Equal("_Link 1 ticket", (string)review["button"]);
            JObject done = Ask((JObject)review["state"]);
            Keep(done);
            Assert.Equal(asked, tokens.Count);
            Assert.Equal("HELP-2", (string)Saved(done)["ticket"]);
            Assert.Equal("", (string)Saved(done)["foundTicket"]);
            Assert.Equal("Every outdated app has a ticket", (string)Ask()["heading"]);
        }

        [Fact]
        public void A_person_can_want_a_second_ticket()
        {
            jira.AddOpen("HELP-2", "[Sample.App] Update 0.9 to 1.0");
            Keep(Make());
            Keep(Make("Make a new one anyway"));
            Assert.Single(jira.Made);
            Assert.Equal("HELP-101", (string)packages[0]["saved"]["ticket"]);
        }

        [Fact]
        public void An_even_newer_version_goes_to_the_same_ticket()
        {
            Keep(Make());
            jira.AddOpen("HELP-101", "[Sample.App] Update 1.0 to 1.1");
            data = new JArray(Newer("Sample.App", "1.2"));
            JObject review = Review();
            JObject done = Ask((JObject)review["state"]);
            Assert.Single(jira.Made);
            Assert.Equal("HELP-101", jira.Comments.Single().Key);
            Assert.Contains("Newer version: 1.2", jira.Comments[0].Value);
            Assert.StartsWith(jira.Comments[0].Value, (string)review["rows"][0]["value"]);
            Assert.Equal("1.2", (string)Saved(done)["ticketVersion"]);
        }

        [Fact]
        public void A_closed_ticket_gets_a_new_one()
        {
            Keep(Make());
            data = new JArray(Newer("Sample.App", "1.2"));
            Keep(Make());
            Assert.Empty(jira.Comments);
            Assert.Equal(2, jira.Made.Count);
            Assert.Equal("HELP-102", (string)packages[0]["saved"]["ticket"]);
        }

        [Fact]
        public void A_deleted_ticket_counts_as_closed()
        {
            Keep(Make());
            data = new JArray(Newer("Sample.App", "1.2"));
            jira.Instead = (method, address) => address.Contains("issuekey") ? new WebAnswer(400,
                "{\"errorMessages\":[\"An issue with key 'HELP-101' does not exist\"]}", null) : null;
            Make();
            Assert.Equal(2, jira.Made.Count);
        }

        [Fact]
        public void No_answer_is_not_called_a_failure()
        {
            jira.Instead = (method, address) => address.EndsWith("/request") ? new IOException("No answer") : null;
            JObject done = Make();
            Assert.Equal("error", (string)done["result"]);
            Assert.Contains("Nobody knows", (string)done["text"]);
            data.Add(Hole());
            JToken field = Ask()["fields"][0];
            Assert.Equal("no", (string)field["value"]);
            Assert.Contains("Look in Jira first", (string)field["hint"]);
        }

        [Fact]
        public void A_refused_ticket_does_not_stop_the_others()
        {
            packages = new JArray(Package("Alpha.App", "1.0", "b1"), Package("Sample.App", "1.0", "b1"));
            data = new JArray(Newer("Alpha.App", "1.1"), Newer("Sample.App", "1.1"));
            int count = 0;
            jira.Instead = (method, address) => address.EndsWith("/request") && count++ == 0
                ? new WebAnswer(400, "{\"errorMessage\":\"The summary is too long\"}", null) : null;
            JObject done = Make();
            Assert.Equal("Tickets: 1 done, 1 failed", (string)done["heading"]);
            Assert.True((bool)done["partly"]);
            Assert.Contains("Alpha App: Not done. ", (string)done["text"]);
            Assert.Contains("The summary is too long", (string)done["text"]);
            Assert.Equal("Sample.App", (string)done["save"].Single()["name"]);
            // It was surely not made, so nobody has to look.
            Assert.DoesNotContain("no answer", (string)Ask()["fields"][0]["hint"]);
        }

        [Theory]
        [InlineData(500)]
        [InlineData(429)]
        [InlineData(401)]
        [InlineData(0)]
        public void Stops_when_Jira_is_in_trouble(int code)
        {
            packages = new JArray(Package("Alpha.App", "1.0", "b1"), Package("Sample.App", "1.0", "b1"));
            data = new JArray(Newer("Alpha.App", "1.1"), Newer("Sample.App", "1.1"));
            jira.Instead = (method, address) => !address.EndsWith("/request") ? null
                : code == 0 ? new NotDoneException("Not reached") : (object)new WebAnswer(code, "", null);
            JObject done = Make();
            Assert.Equal("Tickets: 0 done, 1 failed, 1 skipped", (string)done["heading"]);
        }

        [Fact]
        public void A_token_with_few_rights_works_at_the_common_address()
        {
            jira.OnlyTakesGateway = true;
            Assert.Equal("success", (string)Make()["result"]);
            Assert.Single(jira.Made);
        }

        [Fact]
        public void A_wrong_token_makes_nothing_and_is_never_written_down()
        {
            jira.Instead = (method, address) => address.Contains("/rest/") ? new WebAnswer(401, "", null) : null;
            JObject done = Make();
            Assert.Equal("Nothing was sent", (string)done["heading"]);
            Assert.Contains("doesn't accept the token", (string)done["text"]);
            jira.Instead = (method, address) => null;
            done = Make();
            IEnumerable<string> files = Directory.GetFiles(Root, "*", SearchOption.AllDirectories)
                .Select(File.ReadAllText);
            string all = done + string.Join("\n", log.Concat(progress).Concat(files));
            Assert.Contains("HELP-101", all);
            Assert.DoesNotContain(Token, all);
            Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes("sample@example.com:" + Token)), all);
        }

        [Fact]
        public void Without_a_token_nothing_is_asked()
        {
            tokens.Token = null;
            Assert.Contains("closed the window", (string)Make()["text"]);
            Assert.Empty(jira.Asked);
        }

        [Fact]
        public void A_form_with_more_required_fields_is_refused()
        {
            jira.Required = new[] { "summary", "room" };
            JObject done = Make();
            Assert.Contains("asks for more than this plugin knows: room", (string)done["text"]);
            Assert.Empty(jira.Made);
        }

        [Fact]
        public void A_page_of_a_web_filter_is_no_answer()
        {
            jira.Instead = (method, address) => new WebAnswer(200, "<html>Blocked</html>", null);
            Assert.Contains("web filter", (string)Make()["text"]);
        }

        [Fact]
        public void Choosing_nothing_sends_nothing()
        {
            Assert.Equal("problems", (string)Review("no")["type"]);
        }

        [Fact]
        public void A_change_since_the_review_is_not_sent()
        {
            JObject review = Review();
            data = new JArray(Newer("Sample.App", "1.2"));
            JObject done = Ask((JObject)review["state"]);
            Assert.Equal("Tickets: 0 done, 1 skipped", (string)done["heading"]);
            Assert.Empty(jira.Made);
        }

        [Fact]
        public void Tells_a_ticket_once_that_the_version_is_live()
        {
            Keep(Make());
            Assert.Equal("No ticket waits for this", (string)Tell()["heading"]);
            jira.AddOpen("HELP-101", "[Sample.App] Update 1.0 to 1.1");
            packages[0]["isLive"] = false;
            packages.Add(Package("Sample.App", "1.1", "b2"));
            JObject page = Ask(action: "published");
            JObject done = Tell();
            Assert.Equal((string)page["rows"][0]["value"], jira.Comments.Single().Value);
            Assert.Contains("Sample App 1.1 is published", jira.Comments[0].Value);
            Assert.Equal("b2", (string)done["save"].Single()["id"]);
            Assert.Equal("b2", (string)Saved(done)["ticketTold"]);
            // Also when somebody pressed Stop and the tool never got the answer.
            Assert.Equal("No ticket waits for this", (string)Tell()["heading"]);
            Keep(done);
            Assert.Equal("No ticket waits for this", (string)Tell()["heading"]);
            Assert.Single(jira.Comments);
        }

        [Fact]
        public void A_closed_ticket_is_not_opened_by_a_comment()
        {
            Keep(Make());
            packages[0]["isLive"] = false;
            packages.Add(Package("Sample.App", "1.1", "b2"));
            JObject done = Tell();
            Assert.Empty(jira.Comments);
            Assert.Contains("closed already", (string)done["text"]);
            Keep(done);
            Assert.Equal("No ticket waits for this", (string)Tell()["heading"]);
        }

        [Fact]
        public void A_found_ticket_does_not_push_out_the_own_one()
        {
            Keep(Make());
            packages[0]["isLive"] = false;
            packages.Add(Package("Sample.App", "1.1", "b2"));
            data = new JArray(Newer("Sample.App", "1.2"));
            jira.AddOpen("HELP-5", "[Sample.App] Something else");
            Keep(Make());
            Assert.Equal("HELP-101", (string)packages[1]["saved"]["ticket"]);
            Assert.Equal("HELP-5", (string)packages[1]["saved"]["foundTicket"]);
        }

        [Fact]
        public void A_damaged_list_stops_before_anything_is_sent()
        {
            Make();
            string file = Directory.GetFiles(Root, "Tickets *.json").Single();
            File.WriteAllText(file, "{");
            JObject answer = Ask();
            Assert.Equal("error", (string)answer["result"]);
            Assert.Contains("is damaged", (string)answer["text"]);
        }

        /// <summary>The window belongs to another program, so the wizard has to say which colors it uses.</summary>
        [Theory]
        [InlineData("Dark", "#FF191919")]
        [InlineData("Light", "#FFFFFFFF")]
        public void Asks_for_the_token_in_the_colors_of_the_wizard(string theme, string color)
        {
            string background = "";
            AssignmentTests.OnScreen(() => background =
                new TokenWindow("sample@example.com", "example.atlassian.net", theme).Background.ToString());
            Assert.Equal(color, background);
        }

        [Theory]
        [InlineData("", "Paste your token")]
        [InlineData("short", "no token")]
        [InlineData("made-up-token with-a-space", "no token")]
        [InlineData(Token, "")]
        public void Checks_the_entry_without_repeating_it(string entered, string problem)
        {
            string answer = TokenWindow.GetProblem(entered);
            Assert.Contains(problem, answer);
            Assert.Equal(problem.Length == 0, answer.Length == 0);
            if (entered.Length > 0) { Assert.DoesNotContain(entered, answer); }
        }
    }
}
