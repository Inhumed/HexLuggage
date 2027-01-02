using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Packages;

namespace Packaging.Plugins
{
    /// <summary>
    /// The answers to a plugin's own settings. Some are one packager's own, and some are the same for everybody who
    /// uses the Packages folder.
    /// </summary>
    public sealed class PluginSettings
    {
        private const string SharedKey = "plugins";

        private readonly PackagesFolder packages;
        private readonly UserSettings own;

        public PluginSettings(PackagesFolder packages, UserSettings own)
        {
            this.packages = packages;
            this.own = own;
        }

        /// <summary>Every setting of the plugin with its value. An answer that no longer fits is left out.</summary>
        public IReadOnlyDictionary<string, string> Read(Plugin plugin)
        {
            JObject shared = Find(packages.ReadSettings()[SharedKey], plugin.Id);
            JObject mine = Find(own.ReadPlugins()["settings"], plugin.Id);
            return plugin.Manifest.Settings.ToDictionary(field => field.Key, field =>
            {
                JToken saved = (field.IsForEveryone ? shared : mine)[field.Key];
                var value = saved?.Type == JTokenType.String ? (string)saved : null;
                return value != null && field.GetProblem(value).Length == 0 ? value : field.Value;
            });
        }

        /// <summary>Saves what was entered. A value that is the same as the plugin's own is not kept.</summary>
        public void Save(Plugin plugin, IReadOnlyDictionary<string, string> values)
        {
            foreach (PluginField field in plugin.Manifest.Settings.Where(field => values.ContainsKey(field.Key)))
            {
                string problem = field.GetProblem(values[field.Key]);
                if (problem.Length > 0) { throw new PackageException(field.Title + ": " + problem); }
            }
            if (plugin.Manifest.Settings.Any(field => field.IsForEveryone && values.ContainsKey(field.Key)))
            {
                packages.ChangeSettings(settings => Keep(settings, SharedKey, plugin, values, isForEveryone: true));
            }
            JObject mine = own.ReadPlugins();
            Keep(mine, "settings", plugin, values, isForEveryone: false);
            own.WritePlugins(mine);
        }

        private static void Keep(JObject holder, string name, Plugin plugin,
            IReadOnlyDictionary<string, string> values, bool isForEveryone)
        {
            JObject all = holder[name] as JObject ?? new JObject();
            JObject saved = Find(all, plugin.Id);
            foreach (PluginField field in plugin.Manifest.Settings.Where(field =>
                field.IsForEveryone == isForEveryone && values.ContainsKey(field.Key)))
            {
                saved.Remove(field.Key);
                if (values[field.Key] != field.Value) { saved[field.Key] = values[field.Key]; }
            }
            all.Remove(plugin.Id);
            if (saved.Count > 0) { all[plugin.Id] = saved; }
            holder.Remove(name);
            if (all.Count > 0) { holder[name] = all; }
        }

        private static JObject Find(JToken holder, string plugin) => (holder as JObject)?[plugin] as JObject
            ?? new JObject();

        /// <summary>True when this person wants to see the plugin. All are on at first.</summary>
        public static bool IsOn(UserSettings own, string plugin) => !ListOff(own).Contains(plugin);

        public static void TurnOn(UserSettings own, string plugin, bool isOn)
        {
            JObject saved = own.ReadPlugins();
            IEnumerable<string> off = ListOff(own).Where(entry => entry != plugin);
            saved["off"] = new JArray(off.Concat(isOn ? new string[0] : new[] { plugin }).Cast<object>().ToArray());
            own.WritePlugins(saved);
        }

        private static IReadOnlyList<string> ListOff(UserSettings own)
        {
            return (own.ReadPlugins()["off"] as JArray ?? new JArray()).Where(entry => entry.Type == JTokenType.String)
                .Select(entry => (string)entry).ToList();
        }
    }
}
