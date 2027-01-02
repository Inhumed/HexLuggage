using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;
using Packaging.SignIn;

namespace Packaging.HexHerald
{
    /// <summary>Signs in, reads the apps from Intune, and supplies them to Metrics and to its own pages.</summary>
    internal sealed class ReadPages
    {
        public const string Place = "Intune";
        // One answer to the tool can hold about 2 million signs, and one app takes about 300.
        private const int MostApps = 5000;

        private readonly HeraldSettings settings;
        private readonly IntuneSite site;
        private readonly Action<string> log;

        public ReadPages(HeraldSettings settings, IntuneSite site, Action<string> log)
        {
            this.settings = settings;
            this.site = site;
            this.log = log;
        }

        public JObject Answer(IReadOnlyList<OurPackage> packages, JObject state,
            IReadOnlyDictionary<string, string> answers, Action<string> progress)
        {
            return state == null ? Review(packages) : Read(packages, WorkAccount.CanAsk(answers), progress);
        }

        private JObject Review(IReadOnlyCollection<OurPackage> packages)
        {
            return PluginPages.Show("Read the apps in Intune", "This signs in with your own work account and reads the "
                + "list of apps in Intune. It changes nothing there, and sends nothing about your packages.",
                "_Read the apps", new JObject { ["go"] = true },
                new[]
                {
                    PluginPages.Row("Reads", "Name, version and ID of each Windows app (Win32), and whether "
                        + "it is assigned"),
                    PluginPages.Row("Tenant", settings.Tenant),
                    PluginPages.Row("Compares with", Count(packages.Count, "published package"))
                }, new[] { WorkAccount.MakeField() });
        }

        private JObject Read(IReadOnlyList<OurPackage> packages, bool canAsk, Action<string> progress)
        {
            progress("Signing in with your work account");
            string token = site.SignIn(settings, canAsk, out string account);
            progress("Reading the apps in Intune");
            IReadOnlyList<IntuneApp> all = site.ReadApps(token, progress, out int others);
            List<IntuneApp> apps = all.Where(app => app.IsFinished).ToList();
            log("Read as " + account + ": " + all.Count + " Win32 apps, " + (all.Count - apps.Count)
                + " of them without all files, and " + others + " of other kinds");
            if (apps.Count > MostApps)
            {
                throw new IOException("Intune has " + apps.Count + " Win32 apps. This plugin can compare " + MostApps
                    + ".");
            }
            IReadOnlyList<Comparison> results = Comparison.Make(packages, apps);
            JObject done = apps.Count == 0 ? FinishEmpty(others) : Finish(results, apps.Count, all.Count - apps.Count);
            done["data"] = new JObject
            {
                ["format"] = PluginRows.Deployment, ["place"] = Place,
                ["rows"] = new JArray(apps.Select(app => app.ToRow(packages.FirstOrDefault(package =>
                    package.Linked.Contains(app.Id))?.Key ?? "")).Cast<object>().ToArray())
            };
            return done;
        }

        /// <summary>A new tenant has none. But an account that may not see them gets the same answer.</summary>
        private static JObject FinishEmpty(int others)
        {
            return PluginPages.Finish("warning", "Intune shows no Win32 app", "Either there is none yet, or your "
                + "account may not see them. Apps of other kinds: " + others + ". Every package counts as not "
                + "in Intune now.",
                "Look in the Intune admin center, under Apps > Windows, with the same account.");
        }

        private static JObject Finish(IReadOnlyCollection<Comparison> results, int apps, int unfinished)
        {
            int Get(Verdict verdict) => results.Count(result => result.Verdict == verdict);
            string text = "Read: " + Count(apps, "app") + ". Older in Intune: " + Get(Verdict.Older)
                + ". Not in Intune: " + Get(Verdict.Missing) + ". Same version: " + Get(Verdict.Same) + ".";
            if (unfinished > 0)
            {
                text += " Left out, because the upload isn't finished: " + Count(unfinished, "app") + ".";
            }
            int similar = Get(Verdict.Similar);
            if (similar > 0)
            {
                text += "\n\nMaybe there, but not linked: " + similar + ". Until somebody links them, Metrics shows "
                    + "them as not there.";
            }
            return PluginPages.Finish("success", "The apps are read", text, similar > 0
                ? "Choose Plugins > Link packages to Intune, and then read the apps again."
                : "Choose Plugins > Our packages in Intune to see them.");
        }

        internal static string Count(int number, string what) => number + " " + what + (number == 1 ? "" : "s");

        /// <summary>The apps that this plugin read last. Null when it never did.</summary>
        internal static IReadOnlyList<IntuneApp> GetLast(JArray data, out string readAt)
        {
            JObject last = data.Cast<JObject>().FirstOrDefault(supply => (string)supply["supplier"] == Program.PluginId
                && (string)supply["format"] == PluginRows.Deployment && (string)supply["place"] == Place);
            readAt = (string)last?["takenAt"] ?? "";
            return last?["rows"].Select(IntuneApp.ReadRow).ToList();
        }

        internal static JObject AskToReadFirst()
        {
            return PluginPages.Finish("info", "Nothing was read from Intune yet", "This page shows what was read last.",
                "Choose Plugins > Read the apps in Intune.");
        }
    }
}
