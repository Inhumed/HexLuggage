using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.JiraTickets
{
    /// <summary>The plugin's program: makes Jira tickets for packages with a newer version.</summary>
    internal static class Program
    {
        private static int Main()
        {
            return PluginProgram.Run((question, progress) => Answer(question, new AskingTokenSource(
                (string)question["theme"] ?? "System"),
                (settings, token) => new JiraSite(settings.Form, settings.Email, token, Console.Error.WriteLine,
                    progress), Console.Error.WriteLine, progress));
        }

        /// <summary>One question, and its last answer.</summary>
        internal static JObject Answer(JObject question, ITokenSource tokens,
            Func<TicketSettings, string, JiraSite> connect, Action<string> log, Action<string> progress)
        {
            var settings = new TicketSettings((JObject)question["settings"]);
            string problem = settings.GetProblem();
            if (problem.Length > 0)
            {
                return PluginPages.Finish("error", "The settings are not complete", problem, "Choose Plugins > Manage "
                    + "plugins, and the settings of this plugin. Its README says where to find the address.");
            }
            JiraSite SignIn()
            {
                progress("Waiting for your token");
                string token = tokens.Get(settings.Email, settings.Form.Host);
                if (token == null) { return null; }
                progress("Signing in to " + settings.Form.Host);
                JiraSite site = connect(settings, token);
                site.Open();
                return site;
            }
            Dictionary<string, string> answers = ((JObject)question["answers"]).Properties()
                .ToDictionary(entry => entry.Name, entry => (string)entry.Value);
            try
            {
                TicketJournal journal = TicketJournal.Read((string)question["ownFolder"],
                    (string)question["packagesFolder"]);
                var pages = new TicketPages(OutdatedApp.List((JArray)question["packages"], (JArray)question["data"],
                    journal), journal, SignIn, log, progress);
                var state = question["state"] as JObject;
                return (string)question["action"] == "published" ? pages.AnswerDone(state, answers)
                    : pages.Answer(state, answers);
            }
            // Each ticket has its own catch, so this is always before the first one.
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                log("Error: " + error);
                return PluginPages.Finish("error", "Nothing was sent", error.Message,
                    "The README of this plugin names the usual reasons.");
            }
        }
    }
}
