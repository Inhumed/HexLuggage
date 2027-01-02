using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.JiraTickets
{
    /// <summary>A ticket, and where a person opens it.</summary>
    internal sealed class Ticket
    {
        public Ticket(string key, string link)
        {
            Key = key;
            Link = link;
        }

        public string Key { get; }
        public string Link { get; }
    }

    /// <summary>One Jira Cloud site, asked with the account and the token of the person.</summary>
    internal class JiraSite
    {
        private const string Gateway = "api.atlassian.com";
        private const string Desk = "/rest/servicedeskapi";

        private readonly JiraForm form;
        private readonly string authorization;
        private readonly Action<string> log;
        private readonly Action<string> progress;
        private string root;
        private string projectKey;

        /// <param name="form">The form for new tickets.</param>
        /// <param name="email">The address of the Atlassian account.</param>
        /// <param name="token">Its token. It stays in memory, and goes into no message and no log.</param>
        public JiraSite(JiraForm form, string email, string token, Action<string> log, Action<string> progress)
        {
            this.form = form;
            authorization = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(email + ":" + token));
            this.log = log;
            this.progress = progress;
            root = "https://" + form.Host;
        }

        /// <summary>False after an answer that the next question would get too.</summary>
        public bool CanGoOn { get; private set; } = true;

        /// <summary>Signs in, and checks the form before anything is made.</summary>
        /// <exception cref="NotDoneException">It can't be used. The message says why.</exception>
        public void Open()
        {
            string type = Desk + "/servicedesk/" + form.DeskId + "/requesttype/" + form.TypeId;
            WebAnswer answer = Ask("GET", type, null);
            if (answer.Code == (int)HttpStatusCode.Unauthorized)
            {
                // A token with limited rights only works at Atlassian's common address.
                root = "https://" + Gateway + "/ex/jira/" + GetCloudId();
                answer = Ask("GET", type, null);
            }
            if (answer.Code == (int)HttpStatusCode.Unauthorized)
            {
                throw new NotDoneException("Jira doesn't accept the token. Check the email address in the settings, "
                    + "and whether the token is over its last day.");
            }
            Check(answer, "the form");
            CheckFields(Check(Ask("GET", type + "/field", null), "the fields of the form"));
            projectKey = (string)Check(Ask("GET", Desk + "/servicedesk/" + form.DeskId, null),
                "the service project")["projectKey"];
            if (string.IsNullOrEmpty(projectKey)) { throw NotKnown("the service project"); }
        }

        private string GetCloudId()
        {
            // Without the token, because anybody may ask this.
            WebAnswer answer = Send("GET", "https://" + form.Host + "/_edge/tenant_info", "", null);
            string id = (string)Check(answer, "the number of the site")["cloudId"];
            return Guid.TryParse(id, out Guid number) ? number.ToString("D") : throw NotKnown("the number of the site");
        }

        private static void CheckFields(JObject answer)
        {
            string[] known = { "summary", "description" };
            if (!(answer["requestTypeFields"] is JArray fields)) { throw NotKnown("the fields of the form"); }
            string[] others = fields.Where(field => (bool?)field["required"] == true
                && !known.Contains((string)field["fieldId"])).Select(field => (string)field["name"]).ToArray();
            string missing = known.FirstOrDefault(name => fields.All(field => (string)field["fieldId"] != name));
            if (others.Length > 0)
            {
                throw new NotDoneException("The form asks for more than this plugin knows: " + string.Join(", ", others)
                    + ". Use a form that only needs a summary and a description.");
            }
            if (missing != null) { throw new NotDoneException("The form has no field " + missing + "."); }
        }

        /// <summary>An open ticket whose title begins like this. Null when this person can see none.</summary>
        public Ticket FindOpen(string titleStart, string name)
        {
            // Jira's search ignores signs such as the brackets, so the title is compared here once more.
            bool IsRight(JToken issue) => ((string)issue["fields"]?["summary"] ?? "")
                .StartsWith(titleStart, StringComparison.OrdinalIgnoreCase);
            return Search("summary ~ \"\\\"" + Escape(name) + "\\\"\"").Where(IsRight)
                .Select(issue => MakeTicket((string)issue["key"])).FirstOrDefault();
        }

        /// <summary>Whether this ticket is there and still open.</summary>
        public bool IsOpen(string key)
        {
            // One that was deleted is an error for Jira's search by key, and not an empty answer.
            return Search("issuekey in (\"" + Escape(key) + "\")").Any();
        }

        private IEnumerable<JToken> Search(string condition)
        {
            string query = "project = \"" + Escape(projectKey) + "\" AND statusCategory != Done AND " + condition
                + " ORDER BY created DESC";
            WebAnswer answer = Ask("GET", "/rest/api/3/search/jql?maxResults=50&fields=summary&jql="
                + Uri.EscapeDataString(query), null);
            if (answer.Code == (int)HttpStatusCode.BadRequest && condition.StartsWith("issuekey"))
            {
                return new JToken[0];
            }
            return Check(answer, "a search for open tickets")["issues"] as JArray
                ?? throw NotKnown("a search for open tickets");
        }

        private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("\"", "\\\"");

        /// <exception cref="NotDoneException">There is no new ticket.</exception>
        /// <exception cref="IOException">Nobody knows whether there is one.</exception>
        public Ticket Create(string title, string text)
        {
            JObject made = Check(Ask("POST", Desk + "/request", new JObject
            {
                ["serviceDeskId"] = form.DeskId, ["requestTypeId"] = form.TypeId,
                ["requestFieldValues"] = new JObject { ["summary"] = title, ["description"] = text }
            }), "a new ticket");
            var key = (string)made["issueKey"];
            if (string.IsNullOrEmpty(key)) { throw new IOException("Jira gave no number for the new ticket."); }
            log("Made the ticket " + key + ": " + title);
            return MakeTicket(key);
        }

        public void Comment(string key, string text)
        {
            Check(Ask("POST", Desk + "/request/" + Uri.EscapeDataString(key) + "/comment", new JObject
            {
                ["body"] = text, ["public"] = true
            }), "a comment on " + key);
            log("Added a comment to the ticket " + key);
        }

        private Ticket MakeTicket(string key) => new Ticket(key, "https://" + form.Host + "/browse/" + key);

        private WebAnswer Ask(string method, string path, JObject content)
        {
            // Stays like this when there is no answer at all.
            CanGoOn = false;
            WebAnswer answer = PluginWeb.AskPatiently(() => Send(method, root + path, authorization,
                content?.ToString(Formatting.None)), "Jira", Wait, progress);
            CanGoOn = answer.Code < 500 && !answer.IsBusy && answer.Code != (int)HttpStatusCode.Unauthorized;
            return answer;
        }

        protected virtual void Wait(TimeSpan time) => Thread.Sleep(time);

        protected virtual WebAnswer Send(string method, string address, string signIn, string json)
        {
            return PluginWeb.Ask(method, address, signIn, json);
        }

        /// <summary>The answer as data, or an error with Jira's own words.</summary>
        private JObject Check(WebAnswer answer, string what)
        {
            JObject data = null;
            try { data = answer.Text.Length == 0 ? new JObject() : JObject.Parse(answer.Text); }
            // A company's web filter can answer with a page of its own.
            catch (JsonException error) { log("Warning: The answer about " + what + " is no data. " + error.Message); }
            if (answer.IsGood && data != null) { return data; }
            string reason = (string)data?["errorMessage"] ?? (data?["errorMessages"] as JArray)?.Select(text =>
                (string)text).FirstOrDefault() ?? "";
            string rights = answer.Code == (int)HttpStatusCode.Forbidden ? " The account or the token lacks the right."
                : answer.Code == (int)HttpStatusCode.NotFound ? " It isn't there, or this account can't see it." : "";
            string problem = "Jira answered about " + what + " with code " + answer.Code + "."
                + (data == null ? " That came from something in between, such as a web filter." : rights)
                + (reason.Length > 0 ? " " + Shorten(reason) : "");
            log("Warning: " + problem);
            throw answer.IsSurelyNotDone ? new NotDoneException(problem) : new IOException(problem);
        }

        private static string Shorten(string text) => text.Length <= 300 ? text : text.Substring(0, 300) + "...";

        private static NotDoneException NotKnown(string what)
        {
            return new NotDoneException("Jira's answer about " + what + " is one that this plugin doesn't know.");
        }
    }
}
