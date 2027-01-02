using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Plugins;
using Packaging.SignIn;

namespace Packaging.Notifications
{
    /// <summary>Shows the message with what is new, and sends it once.</summary>
    internal sealed class SendPages
    {
        private static readonly TimeSpan OldAge = TimeSpan.FromDays(7);

        private readonly NewsSettings settings;
        private readonly Mailbox mailbox;
        private readonly string ownFolder;
        private readonly string packagesFolder;
        private readonly DateTime now;
        private readonly Action<string> log;

        public SendPages(NewsSettings settings, Mailbox mailbox, string ownFolder, string packagesFolder, DateTime now,
            Action<string> log)
        {
            this.settings = settings;
            this.mailbox = mailbox;
            this.ownFolder = ownFolder;
            this.packagesFolder = packagesFolder;
            this.now = now;
            this.log = log;
        }

        public JObject Answer(JObject state, IReadOnlyDictionary<string, string> answers, JArray packages, JArray data,
            Action<string> progress)
        {
            // Two runs at once, such as a person and a scheduled task, would both send the same.
            using (Stream own = OpenLock())
            {
                if (own == null)
                {
                    return PluginPages.Finish("error", "Another run is sending right now", "Nothing was sent.",
                        "Wait a minute and try again.");
                }
                SentNews sent = SentNews.Read(ownFolder, packagesFolder);
                if (state != null && answers.TryGetValue("arrived", out string arrived) && arrived == "yes")
                {
                    sent.EndSending(isSent: true);
                    log("The person says that the last message arrived.");
                    // Without what it said, the message is another one, so it is shown again.
                    return Show(sent, packages, data);
                }
                // Somebody sent in the meantime, so what the page showed is old news.
                bool isOld = state != null && (int)state["turn"] != sent.Turn;
                return state == null || isOld ? Show(sent, packages, data) : Send(sent, state, answers, progress);
            }
        }

        private JObject Show(SentNews sent, JArray packages, JArray data)
        {
            IReadOnlyList<PackageSigns> signs = PackageSigns.List(packages, data);
            List<NewsItem> items = Collect(sent, signs, data).Where(sent.IsNew).ToList();
            Dictionary<string, LiveVersion> live = signs.ToDictionary(package => package.Key, package =>
                new LiveVersion(package.Id, package.Version, (string)package.Live["madeAt"]));
            List<string> sources = DescribeSources(data).ToList();
            if (items.Count == 0)
            {
                sent.SetLive(live);
                return PluginPages.Finish("info", "There is nothing new to send", string.Join("\n", sources),
                    "These numbers don't refresh by themselves. Start the other plugins first, and then this one.");
            }
            NewsMessage message = NewsMessage.Write(settings.To, items, sources);
            var rows = new List<JObject>();
            var fields = new List<JObject>();
            if (sent.Unsure.Count > 0)
            {
                string time = sent.UnsureSince?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
                rows.Add(PluginPages.Row("Last time", "A message from " + time + " may have arrived, because this "
                    + "plugin was stopped or got no answer. Look in Sent Items in Outlook. Its lines are in this "
                    + "message again."));
                fields.Add(new JObject
                {
                    ["key"] = "arrived", ["title"] = "The last message arrived, so leave its lines out",
                    ["kind"] = "yesno", ["value"] = "no"
                });
            }
            fields.Add(WorkAccount.MakeField());
            rows.AddRange(message.Describe());
            return PluginPages.Show("Send news by email", "This goes out from your own work account. It names packages "
                + "and counts, and no PC.", "_Send 1 message", new JObject
                {
                    ["message"] = message.Keep(),
                    ["keys"] = new JArray(items.SelectMany(item => item.Keys).Distinct()),
                    ["live"] = SentNews.WriteLive(live), ["turn"] = sent.Turn
                }, rows, fields);
        }

        /// <summary>Everything that is the case now, sent before or not.</summary>
        private IEnumerable<NewsItem> Collect(SentNews sent, IReadOnlyList<PackageSigns> signs, JArray data)
        {
            IEnumerable<NewsItem> Take(NewsKind kind, bool isOn, string format, Func<int, IEnumerable<NewsItem>> list)
            {
                // Without an answer, nothing is known. Then what was sent stays as it is.
                if (format.Length > 0 && data.All(supply => (string)supply["format"] != format))
                {
                    return new NewsItem[0];
                }
                // A failure on a few PCs less is still the same one.
                if (format.Length > 0) { sent.Forget(kind, list(1).SelectMany(item => item.Keys)); }
                return isOn ? list(settings.FewestPcs) : new NewsItem[0];
            }
            IEnumerable<JObject> runs = PackageSigns.ListRows(data, PluginRows.RunResult);
            return Take(NewsKind.Holes, settings.HasHoles, PluginRows.Vulnerability, pcs => NewsItem.ListHoles(signs))
                .Concat(Take(NewsKind.Failures, settings.HasFailures, PluginRows.RunResult,
                    pcs => NewsItem.ListFailures(runs, pcs)))
                .Concat(Take(NewsKind.Newer, settings.HasNewer, PluginRows.AvailableVersion,
                    pcs => NewsItem.ListNewer(signs)))
                .Concat(Take(NewsKind.Published, settings.HasPublished, "",
                    pcs => NewsItem.ListPublished(signs, sent.Live)));
        }

        /// <summary>How old each source is, or that nobody asked it.</summary>
        private IEnumerable<string> DescribeSources(JArray data)
        {
            string Describe(string title, string format, string plugin)
            {
                DateTime[] times = data.Where(supply => (string)supply["format"] == format).Select(supply =>
                    PluginRows.GetTime(supply.Value<JObject>()).UtcDateTime).ToArray();
                if (times.Length == 0) { return title + ": not known, because " + plugin + " was never started"; }
                DateTime oldest = times.Min();
                return title + ": from " + oldest.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
                    + (now - oldest > OldAge ? ", which is " + (now - oldest).Days + " days ago" : "");
            }
            if (settings.HasHoles) { yield return Describe("Security holes", PluginRows.Vulnerability, "CVE lookup"); }
            if (settings.HasFailures) { yield return Describe("Failures", PluginRows.RunResult, "Log collector"); }
            if (settings.HasNewer)
            {
                yield return Describe("Newer versions", PluginRows.AvailableVersion, "Version check");
            }
            if (settings.HasPublished) { yield return "Published packages: from the Packages folder, just now"; }
        }

        private JObject Send(SentNews sent, JObject state, IReadOnlyDictionary<string, string> answers,
            Action<string> progress)
        {
            NewsMessage message = NewsMessage.Read(state["message"]);
            progress("Signing in with your work account");
            string token = mailbox.SignIn(settings, WorkAccount.CanAsk(answers), out string account);
            progress("Sending 1 message");
            sent.StartSending(state["keys"].Select(key => (string)key), SentNews.ReadLive(state["live"]), now);
            try { mailbox.Send(token, message, progress); }
            catch (NotDoneException)
            {
                sent.EndSending(isSent: false);
                throw;
            }
            sent.EndSending(isSent: true);
            log("Sent 1 message from " + account + " to " + message.To.Count + " addresses: " + message.Subject);
            return PluginPages.Finish("success", "The message is sent", "Microsoft accepted it for "
                + string.Join("; ", message.To) + ", from " + account + ". That doesn't mean that it arrived.",
                "You find it in Sent Items in Outlook.");
        }

        private Stream OpenLock()
        {
            FileStore.CreateFolder(ownFolder);
            try
            {
                return new FileStream(Path.Combine(ownFolder, "Sending.lock"), FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None);
            }
            catch (UnauthorizedAccessException) { throw; }
            catch (IOException error)
            {
                log("Warning: " + error.Message);
                return null;
            }
        }
    }
}
