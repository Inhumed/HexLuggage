using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.AppDiscovery
{
    /// <summary>Asks for each app what it is to us. The answers count for everybody.</summary>
    internal sealed class SortPages
    {
        private const int MostApps = 40;
        // With more apps than this on a page, each list only has the packages with a similar name.
        private const int FewApps = 10;
        private const int MostPackages = 300;
        private const string OnlyOpen = "Not sorted yet, the most common first";
        private const string AlsoSorted = "All, to change something";
        private const string Later = "Decide later";
        private const string Worth = "Worth a package";
        private const string PackageText = "Has our package ";
        private const string IgnoreText = "Ignore: ";
        private static readonly string[] Reasons = { "part of Windows", "a driver", "not allowed here",
            "another reason" };

        private readonly Decisions decisions;
        private readonly Inventory inventory;

        public SortPages(Decisions decisions, Inventory inventory)
        {
            this.decisions = decisions;
            this.inventory = inventory;
        }

        public JObject Answer(JObject state, IDictionary<string, string> answers)
        {
            if (inventory.Apps.Count == 0)
            {
                return PluginPages.Finish("info", "There is no list of installed apps yet", "Sorting needs a report "
                    + "first.", "Choose Plugins > Read a report of installed apps.");
            }
            if (state == null) { return AskWhich(); }
            return state["apps"] == null ? AskForEach(answers) : Save((JArray)state["apps"], answers);
        }

        private JObject AskWhich()
        {
            int open = inventory.Apps.Count(app => decisions.Find(app) == null);
            return PluginPages.Show("Sort the installed apps", "Say for each app whether it has a package, is "
                + "worth one, or can be ignored. That counts for everybody who uses this Packages folder.", "_Next",
                new JObject(), new[]
                {
                    PluginPages.Row("Installed apps", inventory.Apps.Count.ToString()),
                    PluginPages.Row("Not sorted yet", open.ToString())
                }, new[]
                {
                    new JObject
                    {
                        ["key"] = "which", ["title"] = "Which apps", ["kind"] = "choice",
                        ["choices"] = new JArray(OnlyOpen, AlsoSorted), ["value"] = open > 0 ? OnlyOpen : AlsoSorted
                    },
                    new JObject
                    {
                        ["key"] = "find", ["title"] = "Name or publisher contains",
                        ["hint"] = "Empty for all. With 10 apps or fewer, you can choose from all of your packages."
                    }
                });
        }

        private JObject AskForEach(IDictionary<string, string> answers)
        {
            string find = answers["find"].Trim();
            bool isFound(string text) => text.IndexOf(find, StringComparison.CurrentCultureIgnoreCase) >= 0;
            List<InstalledApp> fitting = inventory.Apps.Where(app => (answers["which"] == AlsoSorted
                || decisions.Find(app) == null) && (isFound(app.Name) || isFound(app.Publisher))).ToList();
            if (fitting.Count == 0)
            {
                return PluginPages.Refuse("find", "No app fits. Enter something else, or choose all apps above.");
            }
            List<InstalledApp> now = fitting.Take(MostApps).ToList();
            string more = fitting.Count > now.Count ? " These are the first " + now.Count + " of " + fitting.Count
                + ". Start again for the next ones." : "";
            return PluginPages.Show("What are these apps to us?", "A package is suggested when its name and its maker "
                + "are the same. Check it: names can be alike." + more, "_Save", new JObject
                {
                    ["apps"] = new JArray(now.Select(app => app.Key).Cast<object>().ToArray())
                }, new JObject[0], now.Select((app, index) => MakeField(app, index, now.Count <= FewApps)));
        }

        private JObject MakeField(InstalledApp app, int index, bool withAll)
        {
            List<OurPackage> near = decisions.Packages.Where(package => withAll || package.Compare(app) > 0)
                .OrderByDescending(package => package.Compare(app)).Take(MostPackages).ToList();
            Decision known = decisions.Find(app);
            OurPackage linked = decisions.Packages.FirstOrDefault(package => package.Key == known?.Package);
            if (linked != null && !near.Contains(linked)) { near.Insert(0, linked); }
            OurPackage suggested = near.FirstOrDefault(package => package.Compare(app) >= 3);
            string value = known == null ? suggested == null ? Later : Show(suggested)
                : linked != null ? Show(linked)
                : known.IgnoredBecause.Length > 0 ? IgnoreText + known.IgnoredBecause : Worth;
            string[] choices = new[] { Later }.Concat(near.Select(Show)).Concat(new[] { Worth })
                .Concat(Reasons.Select(reason => IgnoreText + reason)).ToArray();
            string pcs = app.IsFew ? "few PCs" : app.Pcs + " PCs";
            return new JObject
            {
                ["key"] = "app" + index, ["title"] = Shorten(app.Name, 90 - pcs.Length) + " (" + pcs + ")",
                ["hint"] = app.Publisher, ["kind"] = "choice",
                ["choices"] = new JArray(choices.Cast<object>().ToArray()), ["value"] = value
            };
        }

        // The name of a package is different for each one, so two can't look the same here.
        private static string Show(OurPackage package)
        {
            return Shorten(PackageText + package.Name + " (" + package.Key.Split('/')[0] + ")", 100);
        }

        private static string Shorten(string text, int longest)
        {
            return text.Length <= longest ? text : text.Substring(0, longest - 3) + "...";
        }

        private JObject Save(JArray apps, IDictionary<string, string> answers)
        {
            var changes = new JObject();
            int packages = 0, wanted = 0, ignored = 0, later = 0;
            for (int index = 0; index < apps.Count; index++)
            {
                string answer = answers["app" + index];
                Decision decision = null;
                if (answer == Worth) { decision = new Decision(); wanted++; }
                else if (answer.StartsWith(IgnoreText, StringComparison.Ordinal))
                {
                    decision = new Decision { IgnoredBecause = answer.Substring(IgnoreText.Length) };
                    ignored++;
                }
                else if (answer != Later)
                {
                    // A colleague may have removed the package in the meantime. Then it stays open.
                    OurPackage package = decisions.Packages.FirstOrDefault(ours => Show(ours) == answer);
                    if (package != null) { decision = new Decision { Package = package.Key }; packages++; }
                }
                if (decision == null) { later++; }
                decisions.Keep(changes, (string)apps[index], decision);
            }
            JObject done = PluginPages.Finish("success", "Your choices are saved", "With a package: " + packages
                + ". Worth a package: " + wanted + ". Ignored: " + ignored + ". Left for later: " + later + ".",
                "Choose Plugins > Installed apps to see all, or start again for the next apps.");
            done["choices"] = changes;
            // The numbers know the packages too, for other plugins. Few PCs stay few, whatever the setting is now.
            done["data"] = inventory.Describe(decisions, 0);
            return done;
        }
    }
}
