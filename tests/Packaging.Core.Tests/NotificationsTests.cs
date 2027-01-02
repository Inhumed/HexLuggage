using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Notifications;
using Packaging.Plugins;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>The plugin that sends news by email, with a stand-in for Microsoft's sign-in and mail.</summary>
    public class NotificationsTests : TemporaryFolder
    {
        private const string Token = "made-up-token";
        private static readonly DateTime Now = new DateTime(2027, 1, 20, 12, 0, 0, DateTimeKind.Utc);

        private readonly List<string> log = new List<string>();
        private readonly List<string> progress = new List<string>();
        private readonly FakeMailbox mailbox;
        private readonly JObject settings;
        private JArray packages = new JArray(Package("Sample.App", "1.0", "b1"));
        private JArray data = new JArray();

        public NotificationsTests()
        {
            mailbox = new FakeMailbox(log.Add);
            settings = new JObject
            {
                ["to"] = "packages@example.com; team@example.com", ["tenant"] = "example.com",
                ["clientId"] = "00000000-0000-0000-0000-000000000001", ["holes"] = "yes", ["newer"] = "yes",
                ["failures"] = "yes", ["published"] = "no", ["pcs"] = "5"
            };
        }

        private sealed class FakeMailbox : Mailbox
        {
            public FakeMailbox(Action<string> log) : base(log) { }

            public Queue<object> Answers { get; } = new Queue<object>();
            public List<JObject> Sent { get; } = new List<JObject>();
            public List<TimeSpan> Waits { get; } = new List<TimeSpan>();
            public bool NeedsPerson { get; set; }
            public bool WasAsked { get; private set; }
            public Action WhileSending { get; set; } = delegate { };

            public override string SignIn(NewsSettings settings, bool canAsk, out string account)
            {
                if (NeedsPerson && !canAsk) { throw new NotDoneException("Windows needs you"); }
                WasAsked = NeedsPerson;
                account = "sample@example.com";
                return Token;
            }

            protected override void Wait(TimeSpan time) => Waits.Add(time);

            protected override WebAnswer Post(string token, string text)
            {
                Assert.Equal(Token, token);
                WhileSending();
                object answer = Answers.Count > 0 ? Answers.Dequeue() : new WebAnswer(202, "", null);
                if (answer is Exception error) { throw error; }
                if (((WebAnswer)answer).Code == 202) { Sent.Add(JObject.Parse(text)); }
                return (WebAnswer)answer;
            }
        }

        private static JObject Package(string name, string version, string id, bool isLive = true,
            string madeAt = "2027-01-02T03:04:05Z")
        {
            return new JObject
            {
                ["type"] = "Applications", ["name"] = name, ["app"] = name.Replace('.', ' '), ["version"] = version,
                ["id"] = id, ["isLive"] = isLive, ["madeAt"] = madeAt, ["publishedBy"] = "Sample Person",
                ["saved"] = new JObject()
            };
        }

        /// <summary>Numbers as the tool gives them, after it checked them.</summary>
        private static JObject Supply(string format, params JObject[] rows)
        {
            var all = new JArray(rows.Cast<object>().ToArray());
            PluginRows.Read(new JObject
            {
                ["format"] = format, ["place"] = "Test", ["rows"] = all.DeepClone()
            }, "the test");
            return new JObject
            {
                ["format"] = format, ["place"] = "Test", ["takenAt"] = "2027-01-20T08:00:00Z", ["rows"] = all
            };
        }

        private static JObject Hole(string cve, double score = 8, bool isAttacked = false, string fixedIn = "1.1",
            string id = "b1", int? total = null, string package = "Applications/Sample.App")
        {
            var row = new JObject
            {
                ["package"] = package, ["version"] = "1.0", ["publishedId"] = id, ["result"] = "Affected",
                ["cve"] = cve, ["severity"] = score >= 9 ? "Critical" : "High", ["score"] = score,
                ["attacked"] = isAttacked, ["fixedIn"] = fixedIn, ["basis"] = "Sample"
            };
            if (total != null) { row["total"] = total; }
            return row;
        }

        private static JObject Newer(string version, string package = "Applications/Sample.App")
        {
            return new JObject { ["package"] = package, ["result"] = "Found", ["version"] = version };
        }

        private static JObject Failure(int pcs, string day = "2027-01-19", int code = 1603, bool isFailure = true)
        {
            return new JObject
            {
                ["package"] = "Applications/Sample.App", ["name"] = "Sample.App", ["version"] = "1.0",
                ["action"] = "Install", ["exitCode"] = code, ["step"] = "Msi sample.msi", ["day"] = day,
                ["runs"] = pcs * 2, ["pcs"] = pcs, ["repeating"] = 0, ["isFailure"] = isFailure
            };
        }

        private JObject Ask(string action, JToken state = null, params string[] answers)
        {
            var given = new JObject();
            for (int index = 0; index < answers.Length; index += 2) { given[answers[index]] = answers[index + 1]; }
            JObject answer = Program.Answer(new JObject
            {
                ["action"] = action, ["answers"] = given, ["state"] = state?.DeepClone(), ["packages"] = packages,
                ["data"] = data, ["settings"] = settings, ["packagesFolder"] = "Packages",
                ["ownFolder"] = Path.Combine(Root, "Own")
            }, mailbox, Now, log.Add, progress.Add);
            PluginAnswer.Read(answer.ToString(Formatting.None), "the test");
            return answer;
        }

        private JObject SendAll()
        {
            JObject page = Ask("send");
            Assert.Equal("page", (string)page["type"]);
            return Ask("send", page["state"], "signIn", "Ask me");
        }

        private string LastText => (string)mailbox.Sent.Last()["message"]["body"]["content"];

        private static string ShowAll(JObject page) => string.Join("\n", page["rows"].Select(row =>
            row["name"] + ": " + row["value"]));

        [Fact]
        public void Shows_the_whole_message_before_it_sends_exactly_that()
        {
            data = new JArray(Supply("vulnerability", Hole("CVE-2026-0001", 9.8, isAttacked: true)),
                Supply("availableVersion", Newer("1.2")), Supply("runResult", Failure(7)));
            JObject page = Ask("send");
            Assert.Empty(mailbox.Sent);
            Assert.Equal("_Send 1 message", (string)page["button"]);
            string shown = ShowAll(page);
            Assert.Contains("To: packages@example.com; team@example.com", shown);
            Assert.Contains("Subject: Packages: 1 package with security holes, 1 failure on many PCs, 1 newer version",
                shown);
            Assert.Contains("Sample App 1.0: 1 known security hole, CVE-2026-0001 (Critical, used in real attacks). "
                + "Version 1.1 fixes it.", shown);
            Assert.Contains("Sample App: 1.2 is out, and we have 1.0.", shown);
            Assert.Contains("Sample.App 1.0: Install ended with code 1603 in Msi sample.msi on 7 PCs in one day.",
                shown);

            JObject done = Ask("send", page["state"], "signIn", "Ask me");
            Assert.Equal("success", (string)done["result"]);
            JToken message = Assert.Single(mailbox.Sent)["message"];
            Assert.Equal("Text", (string)message["body"]["contentType"]);
            Assert.Equal(new[] { "packages@example.com", "team@example.com" }, message["toRecipients"].Select(person =>
                (string)person["emailAddress"]["address"]));
            foreach (JToken row in page["rows"].Skip(2))
            {
                Assert.Contains((string)row["name"] + "\n" + row["value"], LastText.Replace("\r\n", "\n"));
            }
            Assert.DoesNotContain("Sample Person", LastText);
            string everything = string.Join("\n", log.Concat(progress)) + done + string.Concat(Directory.GetFiles(
                Path.Combine(Root, "Own")).Where(file => file.EndsWith(".json")).Select(File.ReadAllText));
            Assert.DoesNotContain(Token, everything);
            Assert.Contains(log, line => line.StartsWith("Sent 1 message from sample@example.com"));
        }

        [Fact]
        public void Sends_everything_only_once()
        {
            data = new JArray(Supply("vulnerability", Hole("CVE-2026-0001")), Supply("availableVersion", Newer("1.2")),
                Supply("runResult", Failure(7)));
            SendAll();
            Assert.Equal("There is nothing new to send", (string)Ask("send")["heading"]);

            data[0] = Supply("vulnerability", Hole("CVE-2026-0001"), Hole("CVE-2026-0002", 9.9));
            SendAll();
            Assert.Equal(2, mailbox.Sent.Count);
            Assert.Contains("2 known security holes, the worst is CVE-2026-0002 (Critical). Version 1.1 fixes them.",
                LastText);
            Assert.DoesNotContain("is out", LastText);
            Assert.DoesNotContain("1603", LastText);
        }

        [Fact]
        public void Does_not_send_what_somebody_sent_while_the_page_was_open()
        {
            data = new JArray(Supply("availableVersion", Newer("1.2")));
            JObject page = Ask("send");
            SendAll();
            JObject again = Ask("send", page["state"], "signIn", "Ask me");
            Assert.Equal("There is nothing new to send", (string)again["heading"]);
            Assert.Single(mailbox.Sent);
        }

        [Fact]
        public void Does_not_send_while_another_run_does()
        {
            data = new JArray(Supply("availableVersion", Newer("1.2")));
            string second = "";
            mailbox.WhileSending = () => second = (string)Ask("send")["heading"];
            SendAll();
            Assert.Equal("Another run is sending right now", second);
        }

        [Fact]
        public void Says_it_again_when_it_comes_back_or_gets_a_fix()
        {
            data = new JArray(Supply("vulnerability", Hole("CVE-2026-0001", fixedIn: "")),
                Supply("runResult", Failure(7)));
            SendAll();
            Assert.Contains("No version is known that fixes it.", LastText);

            data = new JArray(Supply("vulnerability", Hole("CVE-2026-0001")), Supply("runResult", Failure(2)));
            SendAll();
            Assert.Contains("Version 1.1 fixes it.", LastText);
            Assert.DoesNotContain("1603", LastText);

            // It was still there on two PCs, so more PCs are no news.
            data[1] = Supply("runResult", Failure(9));
            Assert.Equal("info", (string)Ask("send")["result"]);
            data[1] = Supply("runResult", Failure(9, code: 0, isFailure: false));
            Assert.Equal("info", (string)Ask("send")["result"]);
            data[1] = Supply("runResult", Failure(9));
            SendAll();
            Assert.Contains("1603", LastText);
        }

        [Fact]
        public void Names_the_age_of_the_list_and_not_of_the_question()
        {
            JObject newer = Newer("1.2");
            newer["sourceTime"] = "2027-01-05T08:00:00Z";
            data = new JArray(Supply("availableVersion", newer));
            string time = DateTimeOffset.Parse("2027-01-05T08:00:00Z").ToLocalTime().ToString("g");
            Assert.Contains("Newer versions: from " + time, ShowAll(Ask("send")));
        }

        [Fact]
        public void Remembers_what_was_sent_when_a_source_has_no_numbers()
        {
            data = new JArray(Supply("availableVersion", Newer("1.2")));
            SendAll();
            data = new JArray();
            JObject nothing = Ask("send");
            Assert.Contains("Newer versions: not known, because Version check was never started",
                (string)nothing["text"]);
            data = new JArray(Supply("availableVersion", Newer("1.2")));
            Assert.Equal("info", (string)Ask("send")["result"]);
        }

        [Fact]
        public void Leaves_out_what_is_no_news()
        {
            data = new JArray(
                Supply("vulnerability", Hole("CVE-2026-0001", id: "another-version"),
                    new JObject
                    {
                        ["package"] = "Applications/Sample.App", ["version"] = "1.0", ["publishedId"] = "b1",
                        ["result"] = "None found"
                    }),
                Supply("availableVersion", Newer("0.9"), Newer("2.0", "Applications/Not.Ours")),
                // Two days with the same PCs are no eight PCs.
                Supply("runResult", Failure(4), Failure(4, "2027-01-18"), Failure(50, code: 70027, isFailure: false)));
            Assert.Equal("info", (string)Ask("send")["result"]);
        }

        [Theory]
        [InlineData("holes", "CVE-2026-0001")]
        [InlineData("newer", "is out")]
        [InlineData("failures", "1603")]
        public void Leaves_out_what_is_turned_off(string key, string text)
        {
            data = new JArray(Supply("vulnerability", Hole("CVE-2026-0001")), Supply("availableVersion", Newer("1.2")),
                Supply("runResult", Failure(7)));
            Assert.Contains(text, ShowAll(Ask("send")));
            settings[key] = "no";
            Assert.DoesNotContain(text, ShowAll(Ask("send")));
        }

        [Fact]
        public void Tells_a_new_version_from_a_rollback()
        {
            settings["published"] = "yes";
            Assert.Equal("info", (string)Ask("send")["result"]);
            packages = new JArray(Package("Sample.App", "2.0", "b2", madeAt: "2027-01-10T00:00:00Z"),
                Package("Sample.App", "1.0", "b1", isLive: false), Package("Sample.Other", "5.0", "b1"));
            SendAll();
            Assert.Contains("Sample App 2.0: published, it was 1.0.", LastText);
            Assert.Contains("Sample Other 5.0: published. The package is new.", LastText);
            Assert.Equal("info", (string)Ask("send")["result"]);

            packages = new JArray(Package("Sample.App", "1.0", "b1"), Package("Sample.Other", "5.0", "b1"));
            SendAll();
            Assert.Contains("Sample App 1.0: rolled back to this version, it was 2.0.", LastText);
            packages[0] = Package("Sample.App", "2.0", "b2", madeAt: "2027-01-10T00:00:00Z");
            SendAll();
            Assert.Contains("Sample App 2.0: published, it was 1.0.", LastText);
        }

        [Fact]
        public void Keeps_the_news_when_Microsoft_refuses()
        {
            data = new JArray(Supply("availableVersion", Newer("1.2")));
            mailbox.Answers.Enqueue(new WebAnswer(403,
                "{\"error\":{\"code\":\"ErrorAccessDenied\",\"message\":\"Access is denied.\"}}", null));
            JObject refused = SendAll();
            Assert.Equal("Nothing was sent", (string)refused["heading"]);
            Assert.Contains("code 403, ErrorAccessDenied: Access is denied.", (string)refused["text"]);
            JObject page = Ask("send");
            Assert.DoesNotContain("Last time", ShowAll(page));
            Assert.Equal("success", (string)Ask("send", page["state"], "signIn", "Ask me")["result"]);
        }

        [Theory]
        [InlineData(500)]
        [InlineData(504)]
        [InlineData(0)]
        public void Asks_when_nobody_knows_whether_it_arrived(int code)
        {
            data = new JArray(Supply("availableVersion", Newer("1.2")));
            mailbox.Answers.Enqueue(code == 0 ? new IOException("The time is over")
                : (object)new WebAnswer(code, "", null));
            Assert.Equal("It is not sure whether something was sent", (string)SendAll()["heading"]);

            JObject page = Ask("send");
            Assert.Contains("may have arrived", ShowAll(page));
            Assert.Equal("no", (string)page["fields"][0]["value"]);
            JObject arrived = Ask("send", page["state"], "arrived", "yes", "signIn", "Ask me");
            Assert.Equal("There is nothing new to send", (string)arrived["heading"]);
            Assert.Empty(mailbox.Sent);
            Assert.Equal("info", (string)Ask("send")["result"]);
        }

        [Fact]
        public void Sends_it_again_when_it_did_not_arrive()
        {
            data = new JArray(Supply("availableVersion", Newer("1.2")));
            mailbox.Answers.Enqueue(new IOException("The time is over"));
            SendAll();
            JObject page = Ask("send");
            Assert.Equal("success", (string)Ask("send", page["state"], "arrived", "no", "signIn", "Ask me")["result"]);
            Assert.Single(mailbox.Sent);
            Assert.Equal("info", (string)Ask("send")["result"]);
        }

        [Fact]
        public void Waits_when_Microsoft_is_busy_but_not_forever()
        {
            data = new JArray(Supply("availableVersion", Newer("1.2")));
            mailbox.Answers.Enqueue(new WebAnswer(429, "", TimeSpan.FromSeconds(7)));
            mailbox.Answers.Enqueue(new WebAnswer(503, "", null));
            Assert.Equal("success", (string)SendAll()["result"]);
            Assert.Equal(new[] { 7.0, 10.0 }, mailbox.Waits.Select(wait => wait.TotalSeconds));

            data = new JArray(Supply("availableVersion", Newer("1.3")));
            mailbox.Answers.Enqueue(new WebAnswer(429, "", TimeSpan.FromHours(1)));
            Assert.Equal("Nothing was sent", (string)SendAll()["heading"]);
            Assert.Equal(2, mailbox.Waits.Count);
            for (int index = 0; index < 4; index++) { mailbox.Answers.Enqueue(new WebAnswer(429, "", null)); }
            Assert.Equal("Nothing was sent", (string)SendAll()["heading"]);
            Assert.Single(mailbox.Answers);
        }

        /// <summary>The real code for the network, with a server on this PC instead of Microsoft's.</summary>
        private sealed class LocalMailbox : Mailbox
        {
            public LocalMailbox(int port, Action<string> log) : base(log) => Address = "http://127.0.0.1:" + port + "/";
            protected override string Address { get; }
            protected override void Wait(TimeSpan time) { }
        }

        [Theory]
        [InlineData("202 Accepted", "", null)]
        [InlineData("403 Forbidden", "{\"error\":{\"code\":\"ErrorAccessDenied\",\"message\":\"No.\"}}",
            "code 403, ErrorAccessDenied: No.")]
        [InlineData("302 Found", "<html>Sign in here</html>", "web filter")]
        public async Task Talks_with_the_server_as_Microsoft_describes(string status, string text, string problem)
        {
            var server = new TcpListener(IPAddress.Loopback, 0);
            server.Start();
            Task<string> asked = Task.Run(() =>
            {
                using (TcpClient client = server.AcceptTcpClient())
                using (var reader = new StreamReader(client.GetStream()))
                {
                    string question = "";
                    // The text ends the message, and nothing closes the line.
                    while (!question.EndsWith("}]}}")) { question += (char)reader.Read(); }
                    byte[] answer = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\n"
                        + "Location: http://example.com/\r\nContent-Length: " + text.Length + "\r\nConnection: close\r\n\r\n" + text);
                    client.GetStream().Write(answer, 0, answer.Length);
                    return question;
                }
            });
            var local = new LocalMailbox(((IPEndPoint)server.LocalEndpoint).Port, log.Add);
            NewsMessage message = NewsMessage.WriteTest(new[] { "team@example.com" });
            if (problem == null) { local.Send(Token, message, progress.Add); }
            else
            {
                Assert.Contains(problem, Assert.Throws<NotDoneException>(() =>
                    local.Send(Token, message, progress.Add)).Message);
            }
            server.Stop();
            string[] lines = (await asked).Split(new[] { "\r\n" }, StringSplitOptions.None);
            Assert.StartsWith("POST / ", lines[0]);
            Assert.Contains("Authorization: Bearer " + Token, lines);
            Assert.Contains("Content-Type: application/json", lines);
            Assert.True(JToken.DeepEquals(message.ToJson(), JObject.Parse(lines.Last())));
            Assert.DoesNotContain(log, line => line.Contains(Token));
        }

        [Fact]
        public void Asks_for_a_sign_in_only_when_it_may()
        {
            data = new JArray(Supply("availableVersion", Newer("1.2")));
            mailbox.NeedsPerson = true;
            JObject page = Ask("send");
            Assert.Equal("Nothing was sent", (string)Ask("send", page["state"], "signIn", "Stop")["heading"]);
            Assert.DoesNotContain("Last time", ShowAll(Ask("send")));
            Assert.Equal("success", (string)Ask("send", page["state"], "signIn", "Ask me")["result"]);
            Assert.True(mailbox.WasAsked);
        }

        [Fact]
        public void Sends_a_test_message_without_remembering_anything()
        {
            JObject page = Ask("test");
            Assert.Empty(mailbox.Sent);
            Assert.Contains("a test message", ShowAll(page));
            Assert.Equal("success", (string)Ask("test", page["state"], "signIn", "Ask me")["result"]);
            Assert.Contains("Nothing needs to be done", LastText);
            Assert.False(Directory.Exists(Path.Combine(Root, "Own")));
        }

        [Theory]
        [InlineData("clientId", "", "application ID")]
        [InlineData("clientId", "sample", "application ID")]
        [InlineData("tenant", "", "tenant")]
        [InlineData("tenant", "example.com/common", "tenant")]
        [InlineData("to", "", "Nobody is entered")]
        [InlineData("to", "team@example.com; sample", "no email address: sample")]
        public void Says_which_setting_is_missing(string key, string value, string problem)
        {
            settings[key] = value;
            Assert.Contains(problem, (string)Ask("send")["text"]);
            Assert.Contains(problem, (string)Ask("test")["text"]);
        }

        [Fact]
        public void Keeps_one_line_for_each_item_and_says_how_many_are_left_out()
        {
            packages = new JArray(Enumerable.Range(1, 18).Select(number => Package("Sample.App" + number, "1.0", "b1"))
                .Cast<object>().ToArray());
            packages[0]["app"] = "Bad\r\nSecurity holes\u0007 <b>app</b>" + new string('x', 400);
            data = new JArray(Supply("availableVersion", Enumerable.Range(1, 18).Select(number =>
                Newer("1.2", "Applications/Sample.App" + number)).ToArray()));
            SendAll();
            string[] lines = LastText.Replace("\r\n", "\n").Split('\n');
            Assert.DoesNotContain("Security holes", lines);
            Assert.Contains("- and 3 more, see Plugins > Newest versions in the packaging tool", lines);
            // The heading, 15 apps and the line about the others.
            Assert.Equal(17, lines.TakeWhile(line => line.Length > 0).Count());
            Assert.All(lines, line => Assert.True(line.Length <= 260 && !line.Any(char.IsControl), line));
            Assert.Equal("info", (string)Ask("send")["result"]);
        }

        [Fact]
        public void Says_how_many_holes_there_are_beyond_the_listed_ones()
        {
            data = new JArray(Supply("vulnerability", Hole("CVE-2026-0001", total: 40),
                Hole("CVE-2026-0002", 9.9, total: 40), Hole("CVE-2026-0003", 7, isAttacked: true, total: 40)));
            Assert.Contains("40 known security holes, the worst is CVE-2026-0003 (High, used in real attacks). Version "
                + "1.1 fixes 3 of them.", ShowAll(Ask("send")));
        }

        [Fact]
        public void Does_not_start_new_when_its_memory_is_damaged()
        {
            data = new JArray(Supply("availableVersion", Newer("1.2")));
            SendAll();
            string memory = Directory.GetFiles(Path.Combine(Root, "Own"), "*.json").Single();
            File.WriteAllText(memory, "{ half");
            JObject answer = Ask("send");
            Assert.Equal("error", (string)answer["result"]);
            Assert.Contains("is damaged", (string)answer["text"]);
        }

        [Fact]
        public void Writes_a_script_for_a_scheduled_task()
        {
            string tool = Write("It's/packager.exe", "");
            var pages = new SchedulePages(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Plugins",
                "Packager.Notifications", "Schedule", "Register-PackageNews.ps1"), log.Add);
            JObject page = Ask("schedule");
            JObject Go(string time, string path) => pages.Answer((JObject)page["state"], new Dictionary<string, string>
            {
                ["tool"] = path, ["time"] = time, ["holes"] = "yes", ["newer"] = "no", ["results"] = "yes",
                ["folder"] = Root
            });
            Assert.Equal(new[] { "tool", "time", "holes", "newer", "results", "folder" },
                page["fields"].Select(field => (string)field["key"]));
            Assert.Contains("Enter a time", (string)Go("25:00", tool)["problems"]["time"]);
            Assert.Contains("Choose packager.exe", (string)Go("7:30", Write("other.exe", ""))["problems"]["tool"]);
            Assert.Equal("success", (string)Go("7:30", tool)["result"]);
            string script = File.ReadAllText(Path.Combine(Root, "Register-PackageNews.ps1"));
            Assert.Contains("$Tool = '" + tool.Replace("'", "''") + "'", script);
            Assert.Contains("$Time = '07:30'", script);
            Assert.Contains("@('plugin run Packager.CveLookup lookup --yes', 'plugin run Packager.LogCollector count "
                + "--yes')", script);
            Assert.DoesNotContain("{tool}", script);
            Assert.NotNull(Go("7:30", tool)["problems"]["folder"]);
        }
    }
}
