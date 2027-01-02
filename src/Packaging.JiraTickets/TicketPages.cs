using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.JiraTickets
{
    /// <summary>Choose the apps, see every text, and make the tickets.</summary>
    internal sealed class TicketPages
    {
        // A page of the tool holds 40 fields.
        private const int MostFields = 39;
        private const string Nothing = "Nothing";
        private const string Another = "Make a new one anyway";
        // What to do with one app. They are only kept from the review page to the work.
        private const string Create = "create";
        private const string CreateAnyway = "createAnyway";
        private const string Comment = "comment";
        private const string Link = "link";

        private readonly IReadOnlyList<OutdatedApp> apps;
        private readonly TicketJournal journal;
        private readonly Func<JiraSite> signIn;
        private readonly Action<string> log;
        private readonly Action<string> progress;

        /// <param name="signIn">Asks for the token and opens Jira. Null when the person didn't give one.</param>
        public TicketPages(IReadOnlyList<OutdatedApp> apps, TicketJournal journal, Func<JiraSite> signIn,
            Action<string> log, Action<string> progress)
        {
            this.apps = apps;
            this.journal = journal;
            this.signIn = signIn;
            this.log = log;
            this.progress = progress;
        }

        public JObject Answer(JObject state, IReadOnlyDictionary<string, string> answers)
        {
            return state == null ? Choose() : (string)state["page"] == "choose" ? Review(state, answers) : Work(state);
        }

        private static string NameLink(OutdatedApp app) => "Link " + app.Found.Key;

        private JObject Choose()
        {
            List<OutdatedApp> outdated = apps.Where(app => app.Newest.Length > 0).ToList();
            List<OutdatedApp> open = outdated.Where(app => !app.IsTicketUpToDate).ToList();
            List<OutdatedApp> shown = open.Take(MostFields).ToList();
            List<JObject> rows = outdated.Where(app => app.IsTicketUpToDate).Select(app =>
                PluginPages.Row(app.App, "Has the ticket " + app.Ticket.Key + " for " + app.TicketVersion + ": "
                    + app.Ticket.Link)).ToList();
            if (shown.Count == 0)
            {
                return Finish("info", outdated.Count == 0 ? "No app is known to be out of date"
                    : "Every outdated app has a ticket", string.Join("\n", rows.Select(row => row["name"] + ": "
                    + row["value"])), "This plugin only knows what Version check, CVE lookup and App discovery found. "
                    + "Start them first to have the newest.", new JObject[0]);
            }
            if (open.Count > shown.Count)
            {
                rows.Insert(0, PluginPages.Row("Not on this page", (open.Count - shown.Count)
                    + " more apps. Start this again after these."));
            }
            return PluginPages.Show("Make tickets for outdated apps", "Nothing is sent yet. The next page shows every "
                + "text. Apps with a security fix come first and are ticked.", "_Next", new JObject
                {
                    ["page"] = "choose", ["apps"] = new JArray(shown.Select(app => app.Key))
                }, rows, shown.Select(MakeField));
        }

        private static JObject MakeField(OutdatedApp app, int index)
        {
            string versions = app.Version + " to " + app.Newest;
            var field = new JObject { ["key"] = "app" + index, ["title"] = Shorten(app.App + ": " + versions) };
            if (app.Found != null)
            {
                field["kind"] = "choice";
                field["choices"] = new JArray(Nothing, NameLink(app), Another);
                field["value"] = Nothing;
                field["hint"] = "There is an open ticket already: " + app.Found.Link;
                return field;
            }
            field["kind"] = "yesno";
            field["value"] = app.HasFix && !app.IsUnsure ? "yes" : "no";
            field["hint"] = app.IsUnsure ? "The last try got no answer, so there may be a ticket. Look in Jira first."
                : app.Ticket != null ? "Adds a comment to " + app.Ticket.Key + ", which is about " + app.TicketVersion
                    + ". If that is closed, makes a new ticket."
                : app.HasFix ? "The newer version closes a known security hole." : "";
            return field;
        }

        private static string Shorten(string title) => title.Length <= 100 ? title : title.Substring(0, 97) + "...";

        private JObject Review(JObject state, IReadOnlyDictionary<string, string> answers)
        {
            List<string> keys = state["apps"].Select(key => (string)key).ToList();
            var items = new List<JObject>();
            for (int index = 0; index < keys.Count; index++)
            {
                answers.TryGetValue("app" + index, out string choice);
                OutdatedApp app = apps.FirstOrDefault(one => one.Key == keys[index]);
                // Published or taken away while the page was open.
                if (app == null || app.Newest.Length == 0 || app.IsTicketUpToDate) { continue; }
                string work = app.Found != null && choice == NameLink(app) ? Link
                    : choice == Another ? CreateAnyway
                    : choice != "yes" ? "" : app.Ticket != null ? Comment : Create;
                if (work.Length > 0)
                {
                    items.Add(new JObject
                    {
                        ["key"] = app.Key, ["newest"] = app.Newest, ["work"] = work, ["title"] = app.Title,
                        ["text"] = app.Describe(), ["comment"] = app.DescribeUpdate()
                    });
                }
            }
            if (items.Count == 0) { return PluginPages.Refuse("app0", "Choose at least one app, or press Cancel."); }
            int CountWork(params string[] works) => items.Count(item => works.Contains((string)item["work"]));
            bool isOnlyLinks = CountWork(Link) == items.Count;
            return PluginPages.Show("Check the tickets", isOnlyLinks ? "Nothing is sent. The tool only remembers the "
                + "tickets." : "This is exactly what is sent, in your name. A small window then asks for your Jira "
                + "token. Before each new ticket, Jira is searched for an open one.",
                isOnlyLinks ? "_Link " + Count(items.Count, "ticket") : "_Send " + Count(CountWork(Create, CreateAnyway,
                    Comment), "text") + " to Jira",
                new JObject { ["page"] = "review", ["items"] = new JArray(items) }, items.Select(DescribeItem),
                new JObject[0]);
        }

        private JObject DescribeItem(JObject item)
        {
            OutdatedApp app = apps.First(one => one.Key == (string)item["key"]);
            switch ((string)item["work"])
            {
                case Link:
                    return PluginPages.Row(app.App, "Links " + app.Found.Key + " to this package: " + app.Found.Link);
                case Comment:
                    return PluginPages.Row("Comment on " + app.Ticket.Key, item["comment"]
                        + "\n\n(If that ticket is closed: a new one with the title " + item["title"]
                        + " and this text without its first line.)");
                default: return PluginPages.Row((string)item["title"], (string)item["text"]);
            }
        }

        private JObject Work(JObject state)
        {
            List<JObject> items = state["items"].Cast<JObject>().ToList();
            JiraSite site = null;
            if (items.Any(item => (string)item["work"] != Link))
            {
                site = signIn();
                if (site == null) { return NoToken(); }
            }
            var run = new TicketRun(items.Count, log, progress);
            foreach (JObject item in items)
            {
                var key = (string)item["key"];
                OutdatedApp app = apps.FirstOrDefault(one => one.Key == key);
                if (app == null || app.Newest != (string)item["newest"] || app.IsTicketUpToDate)
                {
                    run.Skip(app?.App ?? key, "It changed since the last page.");
                    continue;
                }
                run.Do(app.App, (string)item["work"] == Link ? null : site, () => Work(app, item, site));
            }
            return run.Finish(ListMissed(run.Saves), "Tickets");
        }

        /// <summary>One app. Returns what to tell and what to save.</summary>
        private TicketResult Work(OutdatedApp app, JObject item, JiraSite site)
        {
            var work = (string)item["work"];
            if (work == Link)
            {
                journal.Set(app.Key, app.Newest, app.Found);
                return new TicketResult("Linked " + app.Found.Key, app.Save(app.Found, app.Newest, false));
            }
            if (work == Comment && site.IsOpen(app.Ticket.Key))
            {
                site.Comment(app.Ticket.Key, (string)item["comment"]);
                journal.Set(app.Key, app.Newest, app.Ticket);
                return new TicketResult("Added a comment to " + app.Ticket.Key,
                    app.Save(app.Ticket, app.Newest, false));
            }
            Ticket found = work == CreateAnyway ? null : site.FindOpen(app.TitleStart, app.Name);
            if (found != null)
            {
                // Perhaps the one of a try that got no answer. A person decides, and is asked the next time.
                journal.Remove(app.Key, app.Newest);
                return new TicketResult("No new ticket, because " + found.Key + " is open: " + found.Link
                    + " Start this again to link it", app.SaveFound(found), needsLook: true);
            }
            journal.Start(app.Key, app.Newest);
            Ticket made;
            try { made = site.Create((string)item["title"], (string)item["text"]); }
            catch (NotDoneException)
            {
                journal.Remove(app.Key, app.Newest);
                throw;
            }
            journal.Set(app.Key, app.Newest, made);
            return new TicketResult("Made " + made.Key + ": " + made.Link, app.Save(made, app.Newest, false));
        }

        private JArray ListMissed(IEnumerable<JObject> saves)
        {
            List<JObject> all = saves.ToList();
            return new JArray(all.Concat(apps.Select(app => app.SaveMissed()).Where(missed => missed != null
                && all.All(save => PluginPackages.GetKey(save) != PluginPackages.GetKey(missed)))));
        }

        private JObject Finish(string result, string heading, string text, string next, IEnumerable<JObject> saves)
        {
            JObject answer = PluginPages.Finish(result, heading, text, next);
            answer["save"] = ListMissed(saves);
            return answer;
        }

        private JObject NoToken()
        {
            return Finish("info", "Nothing was sent", "You closed the window for the token.", "", new JObject[0]);
        }

        /// <summary>The other action: tells the tickets that what they asked for is published.</summary>
        public JObject AnswerDone(JObject state, IReadOnlyDictionary<string, string> answers)
        {
            List<OutdatedApp> done = apps.Where(app => app.IsDone).Take(MostFields).ToList();
            if (state == null)
            {
                if (done.Count == 0)
                {
                    return Finish("info", "No ticket waits for this", "No package with a ticket got its new version "
                        + "since the last time.", "", new JObject[0]);
                }
                return PluginPages.Show("Tell tickets that the new version is live", "The ticked comments are sent in "
                    + "your name, exactly as they are here. A small window then asks for your Jira token. Closing the "
                    + "ticket stays your job.", "_Add the ticked comments",
                    new JObject { ["apps"] = new JArray(done.Select(app => app.Key + "|" + app.Id)) },
                    done.Select(app => PluginPages.Row(app.Ticket.Key, app.DescribeDone())),
                    done.Select((app, index) => new JObject
                    {
                        ["key"] = "app" + index, ["kind"] = "yesno", ["value"] = "yes",
                        ["title"] = Shorten("Comment on " + app.Ticket.Key + ", " + app.App), ["hint"] = app.Ticket.Link
                    }));
            }
            List<string> ticked = state["apps"].Select(key => (string)key).Where((key, index) =>
                answers.TryGetValue("app" + index, out string choice) && choice == "yes").ToList();
            if (ticked.Count == 0) { return PluginPages.Refuse("app0", "Tick at least one, or press Cancel."); }
            JiraSite site = signIn();
            if (site == null) { return NoToken(); }
            var run = new TicketRun(ticked.Count, log, progress);
            foreach (string key in ticked)
            {
                OutdatedApp app = apps.FirstOrDefault(one => one.IsDone && one.Key + "|" + one.Id == key);
                if (app == null)
                {
                    run.Skip(key, "It changed since the last page.");
                    continue;
                }
                run.Do(app.App, site, () => Tell(app, site));
            }
            return run.Finish(ListMissed(run.Saves), "Comments");
        }

        private TicketResult Tell(OutdatedApp app, JiraSite site)
        {
            // In some projects a comment opens a closed ticket again.
            bool isOpen = site.IsOpen(app.Ticket.Key);
            if (isOpen) { site.Comment(app.Ticket.Key, app.DescribeDone()); }
            journal.SetTold(app.Key, app.Id, app.Ticket);
            return new TicketResult(isOpen ? "Added a comment to " + app.Ticket.Key
                : app.Ticket.Key + " is closed already, or you can't see it. Nothing was sent",
                app.Save(app.Ticket, app.TicketVersion, true));
        }

        internal static string Count(int number, string what) => number + " " + what + (number == 1 ? "" : "s");
    }
}
