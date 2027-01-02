using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.HexHerald
{
    /// <summary>The live version of one package, and the apps in Intune that a person linked it to.</summary>
    internal sealed class OurPackage
    {
        // The tool keeps 1,000 signs for each value, and one app takes 74. So a list goes into several values.
        private const int AppsInOneValue = 13;
        private static readonly string[] LinkedKeys = MakeKeys("apps", 3);
        private static readonly string[] DeclinedKeys = MakeKeys("declined", 7);
        // Without a word for it, the links of an older version would come back.
        private const string Nothing = "none";

        private OurPackage() { }

        /// <summary>Type/Name, as the tool and other plugins use it.</summary>
        public string Key { get; private set; }
        public string Type { get; private set; }
        /// <summary>Maker.Name</summary>
        public string Name { get; private set; }
        public string App { get; private set; }
        public string Version { get; private set; }
        /// <summary>The published version, by the name of its folder.</summary>
        public string Id { get; private set; }
        /// <summary>The IDs of its apps in this tenant. Each version can be an app of its own.</summary>
        public IReadOnlyList<string> Linked { get; private set; }
        /// <summary>Apps with a similar name that a person said are others.</summary>
        public IReadOnlyList<string> Declined { get; private set; }
        /// <summary>What is saved about other tenants, such as one for tests. It stays as it is.</summary>
        private IReadOnlyList<string> LinkedElsewhere { get; set; }
        private IReadOnlyList<string> DeclinedElsewhere { get; set; }

        /// <summary>Every package in use. Metrics leaves out the status Legacy too.</summary>
        public static IReadOnlyList<OurPackage> List(JArray packages, string tenant)
        {
            return PluginPackages.ListLive(packages).Where(versions => (string)versions[0]["status"] != "Legacy")
                .Select(versions => Read(versions, tenant)).ToList();
        }

        private static OurPackage Read(IReadOnlyList<JObject> versions, string tenant)
        {
            JObject live = versions[0];
            JObject saved = PluginPackages.GetSaved(versions, LinkedKeys[0]);
            IEnumerable<string> Split(string[] keys) => keys.SelectMany(key => ((string)saved[key] ?? "").Split(
                new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)).Where(entry => entry != Nothing);
            string here = tenant + "/";
            List<string> TakeHere(string[] keys) => Split(keys).Where(entry => entry.StartsWith(here,
                StringComparison.Ordinal)).Select(entry => entry.Substring(here.Length)).ToList();
            List<string> TakeElsewhere(string[] keys) => Split(keys).Where(entry => !entry.StartsWith(here,
                StringComparison.Ordinal)).ToList();
            return new OurPackage
            {
                Key = PluginPackages.GetKey(live), Type = (string)live["type"], Name = (string)live["name"],
                App = (string)live["app"], Version = (string)live["version"] ?? "", Id = (string)live["id"],
                Linked = TakeHere(LinkedKeys), LinkedElsewhere = TakeElsewhere(LinkedKeys),
                Declined = TakeHere(DeclinedKeys), DeclinedElsewhere = TakeElsewhere(DeclinedKeys)
            };
        }

        /// <summary>What the tool has to keep with the live version.</summary>
        public JObject Save(string tenant, IEnumerable<string> linked, IEnumerable<string> declined)
        {
            var values = new JObject();
            void Add(string[] keys, IEnumerable<string> elsewhere, IEnumerable<string> here)
            {
                List<string> all = elsewhere.Concat(here.Distinct().Select(app => tenant + "/" + app)).ToList();
                // When there are too many, the oldest ones go.
                List<string> kept = all.Skip(all.Count - keys.Length * AppsInOneValue).ToList();
                for (int part = 0; part < keys.Length; part++)
                {
                    // An empty value removes what was there.
                    values[keys[part]] = string.Join(" ", kept.Skip(part * AppsInOneValue).Take(AppsInOneValue));
                }
                if (kept.Count == 0) { values[keys[0]] = Nothing; }
            }
            Add(LinkedKeys, LinkedElsewhere, linked);
            Add(DeclinedKeys, DeclinedElsewhere, declined);
            return new JObject { ["type"] = Type, ["name"] = Name, ["id"] = Id, ["values"] = values };
        }

        private static string[] MakeKeys(string name, int count)
        {
            return Enumerable.Range(1, count).Select(number => name + number).ToArray();
        }
    }
}
