using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.VersionCheck
{
    /// <summary>
    /// Links packages to their apps in winget's list: a page with the words to search for, and then one with what was
    /// found. It suggests an app, and a person decides.
    /// </summary>
    internal sealed class LinkPages
    {
        private const int MostPackages = 10;
        private const int MostFound = 12;
        private const int LongestChoice = 100;
        private const string Unlisted = "winget doesn't have it, such as our own software";
        private const string Later = "Decide later";

        private readonly WingetSource source;
        private readonly Action<string> log;

        public LinkPages(WingetSource source, Action<string> log)
        {
            this.source = source;
            this.log = log;
        }

        public JObject Answer(IReadOnlyList<OurPackage> packages, bool isSelection, JObject state,
            IDictionary<string, string> answers, Action<string> progress)
        {
            if (state == null) { return AskForWords(packages, isSelection); }
            return state["found"] == null ? Search(state, answers, progress) : Save(state, answers);
        }

        private static JObject AskForWords(IReadOnlyList<OurPackage> packages, bool isSelection)
        {
            List<OurPackage> open = packages.Where(package =>
                isSelection || !package.IsLinked && !package.IsUnlisted).ToList();
            if (open.Count == 0)
            {
                bool isEmpty = packages.Count == 0;
                return PluginPages.Finish("info", isEmpty ? "There is no published package"
                    : "Every package is linked already", isEmpty ? "Only a published version can be linked."
                    : "To change a link, select the package and choose Package > Plugins > Link to winget.",
                    isEmpty ? "Publish a package first." : "Choose Plugins > Check for newer versions.");
            }
            List<OurPackage> now = open.Take(MostPackages).ToList();
            string more = open.Count > now.Count ? " These are the first " + now.Count + " of " + open.Count
                + " packages. Start again for the next ones." : "";
            return PluginPages.Show("Link packages to winget", "The words below are searched in winget, Microsoft's "
                + "public list of apps. Empty the words of a product that nobody outside should know about, or to decide "
                + "later."
                + more, "_Search", new JObject
                {
                    ["items"] = new JArray(now.Select(package => new JObject
                    {
                        ["type"] = package.Type, ["name"] = package.Name, ["id"] = package.Id, ["app"] = package.App
                    }).Cast<object>().ToArray())
                }, new JObject[0], now.Select((package, index) => new JObject
                {
                    ["key"] = "words" + index, ["title"] = Shorten(package.App),
                    ["value"] = ProductName.Shorten(package.App)
                }));
        }

        private JObject Search(JObject state, IDictionary<string, string> answers, Action<string> progress)
        {
            var asked = new List<JObject>();
            foreach (JObject item in state["items"].Cast<JObject>())
            {
                string key = "words" + asked.Count;
                answers.TryGetValue(key, out string words);
                words = (words ?? "").Trim();
                if (words.Length == 1 || words.Length > 100)
                {
                    return PluginPages.Refuse(key, "Enter 2 to 100 letters, or nothing.");
                }
                item["words"] = words;
                asked.Add(item);
            }
            asked.RemoveAll(item => ((string)item["words"]).Length == 0);
            if (asked.Count == 0)
            {
                return PluginPages.Finish("info", "Nothing was linked", "There were no words to search for.",
                    "Start again when you know more.");
            }
            // Our own names are made like winget's, so the same name often is there.
            IReadOnlyList<WingetAnswer> found = source.Search(asked.Select(item => new KeyValuePair<string, string>(
                (string)item["words"], (string)item["name"])).ToList(), progress);
            if (found.All(answer => answer.Problem.Length > 0))
            {
                log("Error: " + found[0].Problem);
                return PluginPages.Finish("error", "winget gave no answer", found[0].Problem + " Nothing was saved.",
                    "Check the internet connection, and that winget works in Terminal: winget search notepad. Then "
                    + "start again.");
            }
            return ShowFound(asked, found);
        }

        private JObject ShowFound(IReadOnlyList<JObject> asked, IReadOnlyList<WingetAnswer> found)
        {
            var fields = new List<JObject>();
            var ids = new JArray();
            for (int index = 0; index < asked.Count; index++)
            {
                string name = (string)asked[index]["name"], words = (string)asked[index]["words"];
                if (found[index].Problem.Length > 0) { log("Error: " + words + ": " + found[index].Problem); }
                List<WingetApp> apps = found[index].Apps.GroupBy(app => app.Id, StringComparer.OrdinalIgnoreCase)
                    .Select(group => group.First()).OrderByDescending(app => Rate(app, name, words))
                    .ThenBy(app => app.Name.Length).ThenBy(app => app.Id, StringComparer.OrdinalIgnoreCase)
                    .Take(MostFound).ToList();
                string[] choices = apps.Select((app, number) => Shorten((number + 1) + ". " + app.Id + ", "
                    + app.Name + " " + app.Version)).ToArray();
                ids.Add(new JArray(apps.Select(app => app.Id).Cast<object>().ToArray()));
                fields.Add(new JObject
                {
                    ["key"] = "app" + index, ["title"] = Shorten((string)asked[index]["app"]), ["kind"] = "choice",
                    ["choices"] = new JArray(choices.Concat(new[] { Later, Unlisted }).Cast<object>().ToArray()),
                    ["value"] = apps.Count > 0 && Rate(apps[0], name, words) >= 2 ? choices[0] : Later,
                    ["hint"] = found[index].Problem.Length > 0 ? "winget gave no answer for this one. Try again later."
                        : apps.Count == 0 ? "winget found nothing for \"" + words + "\"." : ""
                });
            }
            return PluginPages.Show("Which app is meant?", "Choose the app of each package. A choice that is there "
                + "already is a suggestion, so check it. The list can have more than one for the same app, such as one "
                + "for each user.", "_Save the links", new JObject
                {
                    ["items"] = new JArray(asked.Cast<object>().ToArray()), ["found"] = ids
                }, new JObject[0], fields);
        }

        /// <summary>2 or more is a suggestion: the same name as our package, or the same maker and app.</summary>
        private static int Rate(WingetApp app, string ourName, string words)
        {
            if (app.Id.Equals(ourName, StringComparison.OrdinalIgnoreCase)) { return 3; }
            bool isSameApp = ProductName.Simplify(ProductName.Shorten(app.Name)) == ProductName.Simplify(words);
            bool isSameMaker = ProductName.Simplify(app.Id.Split('.')[0])
                == ProductName.Simplify(ourName.Split('.')[0]);
            return isSameApp && isSameMaker ? 2 : isSameApp ? 1 : 0;
        }

        private static JObject Save(JObject state, IDictionary<string, string> answers)
        {
            List<JObject> items = state["items"].Cast<JObject>().ToList();
            var saves = new JArray();
            int linked = 0;
            for (int index = 0; index < items.Count; index++)
            {
                answers.TryGetValue("app" + index, out string choice);
                if (string.IsNullOrEmpty(choice) || choice == Later) { continue; }
                string id = "";
                if (choice != Unlisted)
                {
                    // Each choice starts with its number.
                    id = (string)state["found"][index][int.Parse(choice.Substring(0, choice.IndexOf('.'))) - 1];
                    linked++;
                }
                saves.Add(OurPackage.Save(items[index], id));
            }
            JObject done = PluginPages.Finish(saves.Count > 0 ? "success" : "info", saves.Count > 0
                ? "The links are saved" : "Nothing was linked", "Linked: " + linked + ". Not in winget: "
                + (saves.Count - linked) + ". Left for later: " + (items.Count - saves.Count) + ".", linked > 0
                ? "Choose Plugins > Check for newer versions." : "Start again when you know more.");
            done["save"] = saves;
            return done;
        }

        private static string Shorten(string text)
        {
            return text.Length <= LongestChoice ? text : text.Substring(0, LongestChoice - 3) + "...";
        }
    }
}
