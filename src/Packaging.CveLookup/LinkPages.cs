using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.CveLookup
{
    /// <summary>
    /// Links packages to the names of their products on the lists. First it shows the words to search for, and then
    /// a page with what was found for each package.
    /// </summary>
    internal sealed class LinkPages
    {
        private const int MostPackages = 10;
        // What the tool keeps as one value.
        private const int LongestNames = 1000;
        private const string DecisionKey = "decision";
        private const string Link = "Link it to the names that are ticked";
        private const string Unlisted = "It is on no public list, such as our own software";
        private const string Later = "Decide later";

        private readonly CveLibrary library;
        private readonly Action<string> log;

        public LinkPages(CveLibrary library, Action<string> log)
        {
            this.library = library;
            this.log = log;
        }

        public JObject Answer(JArray packages, bool isSelection, JObject state, IDictionary<string, string> answers,
            Action<string> progress)
        {
            if (state == null) { return AskForWords(LinkedPackage.List(packages), isSelection); }
            bool isStart = state["found"] == null;
            JObject refusal = isStart ? TakeWords(state, answers) : TakeDecision(state, answers);
            return refusal ?? ShowNext(state, progress);
        }

        private static JObject AskForWords(IReadOnlyList<LinkedPackage> packages, bool isSelection)
        {
            List<LinkedPackage> open = packages.Where(package =>
                isSelection || !package.IsLinked && !package.IsUnlisted).ToList();
            if (open.Count == 0)
            {
                return PluginPages.Finish("info", packages.Count == 0 ? "There is no published package"
                    : "Every package is linked already", packages.Count == 0 ? "Only a published version can be linked."
                    : "To change a link, select the package and choose Package > Plugins > Link to the CVE list.",
                    packages.Count == 0 ? "Publish a package first."
                    : "Choose Plugins > Look up known security holes.");
            }
            List<LinkedPackage> now = open.Take(MostPackages).ToList();
            string more = open.Count > now.Count ? " These are the first " + now.Count + " of " + open.Count
                + " packages. Start again for the next ones." : "";
            return PluginPages.Show("Link packages to the CVE list", "The words below are sent to services.nvd.nist.gov, a "
                + "public list of the US government, to find each product there. Nothing else is sent. Empty the words "
                + "of a product that nobody outside should know about, or to decide later." + more,
                "_Search for these words",
                new JObject
                {
                    ["items"] = new JArray(now.Select(package => new JObject
                    {
                        ["type"] = package.Type, ["name"] = package.Name, ["id"] = package.Id, ["app"] = package.App
                    }).Cast<object>().ToArray()),
                    ["at"] = 0, ["done"] = new JArray()
                }, new JObject[0], now.Select((package, index) => new JObject
                {
                    ["key"] = "words" + index, ["title"] = Shorten(package.App, 100),
                    ["value"] = package.Words.Length > 0 ? package.Words : ProductName.Shorten(package.App)
                }));
        }

        private static JObject TakeWords(JObject state, IDictionary<string, string> answers)
        {
            List<JObject> items = state["items"].Cast<JObject>().ToList();
            for (int index = 0; index < items.Count; index++)
            {
                answers.TryGetValue("words" + index, out string words);
                words = (words ?? "").Trim();
                if (words.Length > 0 && ProductName.Simplify(words).Length < 2 || words.Length > 100)
                {
                    return PluginPages.Refuse("words" + index, "Enter 2 to 100 letters, or nothing.");
                }
                items[index]["words"] = words;
            }
            return null;
        }

        private JObject ShowNext(JObject state, Action<string> progress)
        {
            List<JObject> items = state["items"].Cast<JObject>().ToList();
            for (int at = (int)state["at"]; at < items.Count; at++)
            {
                string words = (string)items[at]["words"], app = (string)items[at]["app"];
                if (words.Length == 0) { continue; }
                IReadOnlyList<Candidate> found;
                try
                {
                    found = Candidate.List(library.Get(words, progress), words, app, (string)items[at]["name"]);
                }
                // What the person has decided already must not get lost.
                catch (IOException error) when (((JArray)state["done"]).Count > 0)
                {
                    log("Error: " + error);
                    return Finish(state, items, error.Message);
                }
                state["at"] = at;
                state["found"] = new JArray(found.Select(candidate =>
                    new JArray(candidate.Keys.Cast<object>().ToArray())).Cast<object>().ToArray());
                return ShowFound(state, items.Count, found, words, app);
            }
            return Finish(state, items);
        }

        private static JObject ShowFound(JObject state, int count, IReadOnlyList<Candidate> found, string words,
            string app)
        {
            bool isAny = found.Count > 0;
            var decision = new JObject
            {
                ["key"] = DecisionKey, ["title"] = "What to do", ["kind"] = "choice",
                ["choices"] = isAny ? new JArray(Link, Unlisted, Later) : new JArray(Later, Unlisted),
                ["value"] = found.Any(candidate => candidate.IsLikely) ? Link : Later
            };
            return PluginPages.Show("Package " + ((int)state["at"] + 1) + " of " + count, isAny
                ? "Tick every name that means " + app + ". The list often has several for one product, and also other "
                    + "products with a similar name. So check the maker, also of those that are ticked already. The "
                    + "number says how many holes name it."
                : "The list has no product for \"" + words + "\". Start again with other words, such as only the name "
                    + "without the maker.", "_Next", state, new JObject[0],
                new[] { decision }.Concat(found.Select((candidate, index) => new JObject
                {
                    ["key"] = "name" + index, ["title"] = candidate.Title + " (" + candidate.Count + ")",
                    ["kind"] = "yesno", ["value"] = candidate.IsLikely ? "yes" : "no"
                })));
        }

        private static JObject TakeDecision(JObject state, IDictionary<string, string> answers)
        {
            answers.TryGetValue(DecisionKey, out string decision);
            int at = (int)state["at"];
            JToken item = state["items"][at];
            if (decision != Later)
            {
                string[] names = decision == Unlisted ? new string[0] : ((JArray)state["found"]).Where((keys, index) =>
                    answers.TryGetValue("name" + index, out string tick) && tick == "yes")
                    .SelectMany(keys => keys.Select(key => (string)key)).ToArray();
                if (decision == Link && names.Length == 0)
                {
                    return PluginPages.Refuse(DecisionKey, "Tick at least one name, or choose something else here.");
                }
                if (names.Sum(name => name.Length + 1) > LongestNames)
                {
                    return PluginPages.Refuse(DecisionKey, "These are too many names. Leave out those with a small number.");
                }
                ((JArray)state["done"]).Add(LinkedPackage.Save((string)item["type"], (string)item["name"],
                    (string)item["id"], decision == Unlisted ? "" : (string)item["words"], names,
                    decision == Unlisted));
            }
            state["at"] = at + 1;
            return null;
        }

        private static JObject Finish(JObject state, IReadOnlyCollection<JObject> items, string problem = "")
        {
            var saved = (JArray)state["done"];
            int linked = saved.Count(entry => ((string)entry["values"][LinkedPackage.NamesKey]).Length > 0);
            int open = items.Count - saved.Count;
            JObject done = PluginPages.Finish(saved.Count > 0 ? "success" : "info", saved.Count > 0 ? "The links are saved"
                : "Nothing was linked", "Linked: " + linked + ". On no public list: " + (saved.Count - linked)
                + ". Left for later: " + open + ".", linked > 0 ? "Choose Plugins > Look up known security holes."
                : "Start again when you know more.");
            done["save"] = saved;
            if (problem.Length > 0)
            {
                done["result"] = "warning";
                done["partly"] = true;
                done["heading"] = "Part of the links are saved";
                done["text"] = (string)done["text"] + " " + problem;
                done["next"] = "Check the internet connection, and start again for the rest.";
            }
            return done;
        }

        private static string Shorten(string text, int longest)
        {
            return text.Length <= longest ? text : text.Substring(0, longest - 3) + "...";
        }
    }
}
