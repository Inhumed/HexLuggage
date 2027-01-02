using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.CveLookup
{
    /// <summary>The live version of one package, and the names of its product on the lists.</summary>
    internal sealed class LinkedPackage
    {
        public const string WordsKey = "words";
        public const string NamesKey = "names";
        public const string UnlistedKey = "notListed";
        private const char Between = '\n';

        private LinkedPackage() { }

        public string Type { get; private set; }
        public string Name { get; private set; }
        public string App { get; private set; }
        public string Version { get; private set; }
        /// <summary>The published version, by the name of its folder.</summary>
        public string Id { get; private set; }
        /// <summary>What to search for.</summary>
        public string Words { get; private set; } = "";
        /// <summary>The keys of the claims about this product.</summary>
        public IReadOnlyList<string> Names { get; private set; } = new string[0];
        /// <summary>Somebody said that the product is on no public list, such as the company's own software.</summary>
        public bool IsUnlisted { get; private set; }

        public bool IsLinked => Names.Count > 0;

        /// <summary>Type/Name, as the tool and other plugins use it.</summary>
        public string Key => Type + "/" + Name;

        /// <summary>The live packages. A new version has no link yet, so it gets that of the last one.</summary>
        public static IReadOnlyList<LinkedPackage> List(JArray packages)
        {
            return PluginPackages.ListLive(packages).Select(Read).ToList();
        }

        private static LinkedPackage Read(IReadOnlyList<JObject> versions)
        {
            JObject live = versions[0];
            JObject saved = PluginPackages.GetSaved(versions, NamesKey, UnlistedKey);
            return new LinkedPackage
            {
                Type = (string)live["type"], Name = (string)live["name"], App = (string)live["app"],
                Version = (string)live["version"], Id = (string)live["id"], Words = (string)saved[WordsKey] ?? "",
                Names = ((string)saved[NamesKey] ?? "").Split(new[] { Between }, StringSplitOptions.RemoveEmptyEntries),
                IsUnlisted = saved[UnlistedKey] != null
            };
        }

        /// <summary>What the tool has to keep with the package. An empty value removes what was there.</summary>
        public static JObject Save(string type, string name, string id, string words, IEnumerable<string> names,
            bool isUnlisted)
        {
            return new JObject
            {
                ["type"] = type, ["name"] = name, ["id"] = id, ["values"] = new JObject
                {
                    [WordsKey] = words, [NamesKey] = string.Join(Between.ToString(), names),
                    [UnlistedKey] = isUnlisted ? "yes" : ""
                }
            };
        }
    }
}
