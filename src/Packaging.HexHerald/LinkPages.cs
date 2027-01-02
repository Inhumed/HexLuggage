using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.HexHerald
{
    /// <summary>
    /// Lets a person say which app in Intune is which package. It works with the apps that were read last, so it signs
    /// in nowhere. It never chooses by itself, because two apps can have almost the same name.
    /// </summary>
    internal sealed class LinkPages
    {
        private const int MostPackages = 10;
        private const int MostFound = 30;
        private const int LongestChoice = 100;
        private const string Later = "Decide later";
        private const string Others = "None of these is our package";
        private const string Unlink = "Remove the links of this package";

        private readonly IReadOnlyList<OurPackage> packages;
        private readonly IReadOnlyList<IntuneApp> apps;
        private readonly string tenant;

        /// <param name="packages">The packages that can be linked now: all of them, or the selected ones.</param>
        /// <param name="apps">What was read from Intune last.</param>
        /// <param name="tenant">Whose Intune it is.</param>
        public LinkPages(IReadOnlyList<OurPackage> packages, IReadOnlyList<IntuneApp> apps, string tenant)
        {
            this.packages = packages;
            this.apps = apps;
            this.tenant = tenant;
        }

        public JObject Answer(bool isSelection, JObject state, IReadOnlyDictionary<string, string> answers)
        {
            return state == null ? isSelection ? AskForWords() : Suggest()
                : state["found"] == null ? Search(state, answers) : Save(state, answers);
        }

        /// <summary>Every package with an app of a similar name that nobody decided about.</summary>
        private JObject Suggest()
        {
            List<Comparison> open = Comparison.Make(packages, apps).Where(result => result.Similar.Count > 0).ToList();
            if (open.Count == 0)
            {
                return PluginPages.Finish("info", "There is nothing to link", "No app in Intune has a name like one "
                    + "of your packages, except those that somebody decided about.", "If an app has another name in "
                    + "Intune, select the package and choose Package > Plugins > Link to Intune.");
            }
            return ShowFound(open.Select(result => result.Package).Take(MostPackages).ToList(),
                open.Select(result => result.Similar).Take(MostPackages).ToList(), open.Count, canUnlink: false);
        }

        private JObject AskForWords()
        {
            if (packages.Count == 0)
            {
                return PluginPages.Finish("info", "No published package is selected", "Only a published version in use "
                    + "can be linked.", "Publish the package first.");
            }
            List<OurPackage> now = packages.Take(MostPackages).ToList();
            return PluginPages.Show("Link to Intune", "Enter words of the name that the app has in Intune." + More(
                packages.Count, now.Count), "_Search", new JObject { ["keys"] = Keep(now) }, new JObject[0],
                now.Select((package, index) => new JObject
                {
                    ["key"] = "words" + index, ["title"] = Shorten(package.App),
                    ["value"] = ProductName.Shorten(package.App),
                    ["hint"] = package.Linked.Count == 0 ? "Not linked yet."
                        : "Linked to " + ReadPages.Count(package.Linked.Count, "app") + "."
                }));
        }

        private JObject Search(JObject state, IReadOnlyDictionary<string, string> answers)
        {
            List<OurPackage> chosen = Recall(state);
            IReadOnlyList<IntuneApp> free = Matches.GetFree(packages, apps);
            return ShowFound(chosen, chosen.Select((package, index) => Matches.Find(package,
                answers.TryGetValue("words" + index, out string words) ? words : "", free)).ToList(), chosen.Count,
                canUnlink: true);
        }

        private JObject ShowFound(IReadOnlyList<OurPackage> chosen, IReadOnlyList<IReadOnlyList<IntuneApp>> found,
            int all, bool canUnlink)
        {
            var fields = new List<JObject>();
            var ids = new JArray();
            for (int index = 0; index < chosen.Count; index++)
            {
                List<IntuneApp> shown = found[index].Take(MostFound).ToList();
                ids.Add(new JArray(shown.Select(app => app.Id).Cast<object>().ToArray()));
                var choices = new List<string> { Later };
                choices.AddRange(shown.Select((app, number) => Shorten(number + 1 + ". " + app.Describe())));
                if (shown.Count > 0) { choices.Add(Others); }
                if (canUnlink && chosen[index].Linked.Count > 0) { choices.Add(Unlink); }
                fields.Add(new JObject
                {
                    ["key"] = "app" + index, ["title"] = Shorten(chosen[index].App + " " + chosen[index].Version),
                    ["kind"] = "choice", ["choices"] = new JArray(choices.Cast<object>().ToArray()), ["value"] = Later,
                    ["hint"] = shown.Count == 0 ? "No app that is free has these words in its name."
                        : found[index].Count > shown.Count ? "These are the first " + shown.Count + " of "
                            + found[index].Count + "." : ""
                });
            }
            return PluginPages.Show("Which app is this package?", "Choose the app in Intune that was made from the "
                + "package. A similar name alone proves nothing. If a package has several apps there, such as one for "
                + "each version, start again after saving and choose the next one." + More(all, chosen.Count),
                "_Save the links", new JObject { ["keys"] = Keep(chosen), ["found"] = ids }, new JObject[0], fields);
        }

        private JObject Save(JObject state, IReadOnlyDictionary<string, string> answers)
        {
            List<OurPackage> chosen = Recall(state);
            var saves = new JArray();
            var taken = new HashSet<string>();
            int linked = 0, declined = 0, unlinked = 0;
            for (int index = 0; index < chosen.Count; index++)
            {
                OurPackage package = chosen[index];
                string[] shown = state["found"][index].Select(id => (string)id).ToArray();
                if (!answers.TryGetValue("app" + index, out string choice) || choice == Later) { continue; }
                if (choice == Others)
                {
                    saves.Add(package.Save(tenant, package.Linked, package.Declined.Concat(shown)));
                    declined++;
                }
                else if (choice == Unlink)
                {
                    saves.Add(package.Save(tenant, new string[0], package.Declined));
                    unlinked++;
                }
                else
                {
                    // Each choice starts with its number.
                    string id = shown[int.Parse(choice.Substring(0, choice.IndexOf('.'))) - 1];
                    if (!taken.Add(id))
                    {
                        return PluginPages.Refuse("app" + index, "You chose this app for another package already.");
                    }
                    saves.Add(package.Save(tenant, package.Linked.Concat(new[] { id }), package.Declined));
                    linked++;
                }
            }
            JObject done = PluginPages.Finish(saves.Count > 0 ? "success" : "info", saves.Count > 0
                ? "Your choices are saved" : "Nothing was changed", "Linked: " + linked + ". None of the apps is ours: "
                + declined + ". Links removed: " + unlinked + ". Left for later: " + (chosen.Count - saves.Count) + ".",
                saves.Count > 0 ? "Choose Plugins > Our packages in Intune. Metrics shows it after you read the apps "
                    + "again."
                : "Start again when you know more.");
            done["save"] = saves;
            return done;
        }

        private static JArray Keep(IEnumerable<OurPackage> chosen)
        {
            return new JArray(chosen.Select(package => package.Key).Cast<object>().ToArray());
        }

        private List<OurPackage> Recall(JObject state)
        {
            return state["keys"].Select(key => packages.First(package => package.Key == (string)key)).ToList();
        }

        private static string More(int all, int now)
        {
            return all > now ? " These are the first " + now + " of " + all + " packages. Start again for the next "
                + "ones."
                : "";
        }

        private static string Shorten(string text)
        {
            return text.Length <= LongestChoice ? text : text.Substring(0, LongestChoice - 3) + "...";
        }
    }
}
