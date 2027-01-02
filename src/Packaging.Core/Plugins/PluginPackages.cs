using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Packaging.Plugins
{
    /// <summary>For a plugin that is a C# program: the packages in a question.</summary>
    public static class PluginPackages
    {
        /// <summary>Type/Name, as the tool and every plugin use it.</summary>
        public static string GetKey(JToken package) => (string)package["type"] + "/" + (string)package["name"];

        /// <summary>
        /// The published versions of each package that is live. The live one is the first, and then come the newest.
        /// </summary>
        public static IEnumerable<IReadOnlyList<JObject>> ListLive(JArray packages)
        {
            return packages.Cast<JObject>().Where(package => ((string)package["id"]).Length > 0).GroupBy(GetKey)
                .Where(group => group.Any(package => (bool)package["isLive"]))
                .OrderBy(group => (string)group.First()["app"], StringComparer.CurrentCultureIgnoreCase)
                .Select(group => group.OrderByDescending(package => (bool)package["isLive"])
                    .ThenByDescending(package => (string)package["madeAt"], StringComparer.Ordinal).ToList());
        }

        /// <summary>
        /// What the plugin saved with a package. A new version has nothing yet, so it gets what the last one has.
        /// </summary>
        public static JObject GetSaved(IReadOnlyList<JObject> versions, params string[] keys)
        {
            return versions.Select(package => package["saved"] as JObject).FirstOrDefault(values =>
                values != null && keys.Any(key => values[key] != null)) ?? new JObject();
        }
    }
}
