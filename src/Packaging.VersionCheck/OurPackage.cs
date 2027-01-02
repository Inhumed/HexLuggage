using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Installers;
using Packaging.Plugins;

namespace Packaging.VersionCheck
{
    /// <summary>The live version of one package, and its app in winget's list.</summary>
    internal sealed class OurPackage
    {
        private const string WingetKey = "wingetId";
        private const string UnlistedKey = "notListed";

        private OurPackage() { }

        /// <summary>Type/Name, as the tool and other plugins use it.</summary>
        public string Key { get; private set; }
        public string Type { get; private set; }
        /// <summary>Maker.Name</summary>
        public string Name { get; private set; }
        public string App { get; private set; }
        public string VersionText { get; private set; }
        /// <summary>Null when it holds no number.</summary>
        public Version Version { get; private set; }
        /// <summary>The published version, by the name of its folder.</summary>
        public string Id { get; private set; }
        /// <summary>The download address that somebody saved with the package.</summary>
        public string Address { get; private set; }
        /// <summary>Nothing but a new package updates this app.</summary>
        public bool DependsOnUs { get; private set; }
        /// <summary>The name of the app in winget's list, such as Google.Chrome. Empty without a link.</summary>
        public string WingetId { get; private set; }
        /// <summary>Somebody said that winget doesn't have it, such as the company's own software.</summary>
        public bool IsUnlisted { get; private set; }
        public bool IsLinked => WingetId.Length > 0;

        public static IReadOnlyList<OurPackage> List(JArray packages)
        {
            return PluginPackages.ListLive(packages).Select(versions =>
            {
                JObject live = versions[0];
                JObject saved = PluginPackages.GetSaved(versions, WingetKey, UnlistedKey);
                var version = (string)live["version"];
                return new OurPackage
                {
                    Key = PluginPackages.GetKey(live), Type = (string)live["type"], Name = (string)live["name"],
                    App = (string)live["app"], VersionText = version, Version = Installers.VersionText.Parse(version),
                    Id = (string)live["id"], Address = (string)live["downloadAddress"] ?? "",
                    DependsOnUs = (string)live["updatesItself"] == "no",
                    WingetId = (string)saved[WingetKey] ?? "", IsUnlisted = saved[UnlistedKey] != null
                };
            }).ToList();
        }

        /// <summary>What the tool has to keep with the package. An empty value removes what was there.</summary>
        public static JObject Save(JToken package, string wingetId)
        {
            return new JObject
            {
                ["type"] = package["type"], ["name"] = package["name"], ["id"] = package["id"],
                ["values"] = new JObject
                {
                    [WingetKey] = wingetId, [UnlistedKey] = wingetId.Length == 0 ? "yes" : ""
                }
            };
        }
    }
}
