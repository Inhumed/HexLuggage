using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;
using Packaging.SignIn;

namespace Packaging.Notifications
{
    /// <summary>The plugin's program: sends what is new about packages by email.</summary>
    internal static class Program
    {
        private static int Main()
        {
            return PluginProgram.Run((question, progress) => Answer(question, new Mailbox(Console.Error.WriteLine),
                DateTime.UtcNow, Console.Error.WriteLine, progress));
        }

        /// <summary>One question, and its last answer.</summary>
        internal static JObject Answer(JObject question, Mailbox mailbox, DateTime now, Action<string> log,
            Action<string> progress)
        {
            Dictionary<string, string> answers = ((JObject)question["answers"]).Properties()
                .ToDictionary(entry => entry.Name, entry => (string)entry.Value);
            var state = question["state"] as JObject;
            var action = (string)question["action"];
            if (action == "schedule")
            {
                string template = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Schedule",
                    "Register-PackageNews.ps1");
                return new SchedulePages(template, log).Answer(state, answers);
            }
            var settings = new NewsSettings((JObject)question["settings"]);
            string problem = settings.GetProblem();
            if (problem.Length > 0)
            {
                return PluginPages.Finish("error", "The settings are not complete", problem, "Choose Plugins > Manage "
                    + "plugins, and the settings of this plugin. Its README says where the two IDs come from.");
            }
            try
            {
                return action == "test" ? SendTest(settings, mailbox, state, answers, log, progress)
                    : new SendPages(settings, mailbox, (string)question["ownFolder"],
                        (string)question["packagesFolder"], now, log).Answer(state, answers,
                        (JArray)question["packages"], (JArray)question["data"], progress);
            }
            catch (NotDoneException error)
            {
                log("Error: " + error);
                return PluginPages.Finish("error", "Nothing was sent", error.Message, "Send a test message to see "
                    + "whether it is the sign-in. The README names the reasons. What is new stays for the next try.");
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                log("Error: " + error);
                return PluginPages.Finish("error", "It is not sure whether something was sent", error.Message,
                    "Look in Sent Items in Outlook. The next time, this plugin asks you about it.");
            }
        }

        private static JObject SendTest(NewsSettings settings, Mailbox mailbox, JObject state,
            IReadOnlyDictionary<string, string> answers, Action<string> log, Action<string> progress)
        {
            NewsMessage message = NewsMessage.WriteTest(settings.To);
            if (state == null)
            {
                return PluginPages.Show("Send a test message", "This goes out from your own work account, to everybody "
                    + "in the settings.", "_Send 1 test message", new JObject(), message.Describe(),
                    new[] { WorkAccount.MakeField() });
            }
            progress("Signing in with your work account");
            string token = mailbox.SignIn(settings, WorkAccount.CanAsk(answers), out string account);
            mailbox.Send(token, message, progress);
            log("Sent 1 test message from " + account + " to " + message.To.Count + " addresses");
            return PluginPages.Finish("success", "The test message is sent", "Microsoft accepted it for "
                + string.Join("; ", message.To) + ", from " + account + ".", "Check that it arrives, also in the junk "
                + "folder. A Teams channel can refuse mail from outside its team.");
        }
    }
}
