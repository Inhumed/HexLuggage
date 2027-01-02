using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.JiraTickets
{
    /// <summary>What happened with one app.</summary>
    internal sealed class TicketResult
    {
        public TicketResult(string text, JObject save, bool needsLook = false)
        {
            Text = text;
            Save = save;
            NeedsLook = needsLook;
        }

        public string Text { get; }
        public JObject Save { get; }
        public bool NeedsLook { get; }
    }

    /// <summary>Goes through the apps, and counts what worked and what didn't.</summary>
    internal sealed class TicketRun
    {
        private readonly int total;
        private readonly Action<string> log;
        private readonly Action<string> progress;
        private readonly List<JObject> saves = new List<JObject>();
        private readonly List<string> lines = new List<string>();
        private int number;
        private int done;
        private int looks;
        private int failed;
        private int skipped;

        public TicketRun(int total, Action<string> log, Action<string> progress)
        {
            this.total = total;
            this.log = log;
            this.progress = progress;
        }

        public IReadOnlyList<JObject> Saves => saves;

        /// <param name="app">Its name, for the person.</param>
        /// <param name="site">Jira. Null when the work doesn't need it.</param>
        /// <param name="work">The work for this one.</param>
        public void Do(string app, JiraSite site, Func<TicketResult> work)
        {
            if (site != null && !site.CanGoOn)
            {
                Skip(app, "Jira gave no useful answer before.");
                return;
            }
            number++;
            progress(app + " (" + number + " of " + total + ")");
            try
            {
                TicketResult result = work();
                saves.Add(result.Save);
                done += result.NeedsLook ? 0 : 1;
                looks += result.NeedsLook ? 1 : 0;
                lines.Add(app + ": " + result.Text);
            }
            catch (NotDoneException error) { Fail(app, error, "Not done. "); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Fail(app, error, "Nobody knows whether Jira did it, so look there. ");
            }
        }

        private void Fail(string app, Exception error, string meaning)
        {
            failed++;
            log("Error: " + app + ": " + error);
            lines.Add(app + ": " + meaning + error.Message);
        }

        public void Skip(string app, string reason)
        {
            number++;
            skipped++;
            log("Warning: Skipped " + app + ". " + reason);
            lines.Add(app + ": Skipped. " + reason);
        }

        /// <param name="save">What the tool keeps.</param>
        /// <param name="what">Tickets or Comments.</param>
        public JObject Finish(JArray save, string what)
        {
            bool isPartly = failed + skipped > 0;
            string counts = done + " done" + (looks > 0 ? ", " + looks + " with an open ticket already" : "")
                + (failed > 0 ? ", " + failed + " failed" : "") + (skipped > 0 ? ", " + skipped + " skipped" : "");
            JObject answer = PluginPages.Finish(isPartly && done + looks == 0 ? "error"
                : isPartly || looks > 0 ? "warning" : "success", what + ": " + counts, JoinLines(),
                failed > 0 ? "The README of this plugin names the usual reasons. You can start this again at any time."
                    : "");
            answer["save"] = save;
            answer["partly"] = isPartly;
            return answer;
        }

        /// <summary>The tool takes 4,000 characters. The log has all.</summary>
        private string JoinLines()
        {
            const int most = 3800;
            var shown = new List<string>();
            foreach (string line in lines)
            {
                if (shown.Sum(one => one.Length + 1) + line.Length > most)
                {
                    shown.Add("And " + (lines.Count - shown.Count) + " more, which the log has.");
                    break;
                }
                shown.Add(line);
            }
            foreach (string line in lines) { log(line); }
            return string.Join("\n", shown);
        }
    }
}
