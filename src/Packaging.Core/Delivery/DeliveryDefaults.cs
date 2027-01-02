using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Packages;

namespace Packaging.Delivery
{
    /// <summary>
    /// What this organization uses when nothing was entered for a package, such as the owner. Saved in the Packages
    /// folder, so all packagers use the same.
    /// </summary>
    public sealed class DeliveryDefaults
    {
        private const string Section = "intuneDefaults";

        private readonly Dictionary<string, string> values = new Dictionary<string, string>();
        // Only these are saved, so two packagers can each change another one.
        private readonly HashSet<string> changed = new HashSet<string>();

        /// <summary>The fields that can have such a default.</summary>
        public static IReadOnlyList<DeliveryField> Fields { get; } =
            DeliveryField.All.Where(field => field.IsForOrganization).ToList();

        /// <summary>What was set, or null when nothing was.</summary>
        public string Find(string key) => values.TryGetValue(key, out string value) ? value : null;

        /// <summary>Sets one. An empty value removes it.</summary>
        public void Set(string key, string value)
        {
            DeliveryField field = DeliveryField.Find(key);
            if (!field.IsForOrganization)
            {
                throw new PackageException(field.Key + " is different for each package. These can be set for all: "
                    + string.Join(", ", Fields.Select(entry => entry.Key)));
            }
            string clean = string.IsNullOrWhiteSpace(value) ? null : field.Clean(value);
            string problem = clean == null ? "" : field.GetProblem(value);
            if (problem.Length > 0) { throw new PackageException(field.Key + ": " + problem); }
            if (clean == Find(field.Key)) { return; }
            if (clean == null) { values.Remove(field.Key); }
            else { values[field.Key] = clean; }
            changed.Add(field.Key);
        }

        public static DeliveryDefaults Read(PackagesFolder packages)
        {
            var defaults = new DeliveryDefaults();
            JToken saved = packages.ReadSettings()[Section];
            if (saved == null) { return defaults; }
            try
            {
                foreach (JProperty entry in ((JObject)saved).Properties())
                {
                    defaults.Set(entry.Name, (string)entry.Value);
                }
            }
            catch (Exception error) when (error is InvalidCastException || error is ArgumentException)
            {
                throw new PackageException("The values for all packages in Packages.json can't be read.", error);
            }
            defaults.changed.Clear();
            return defaults;
        }

        public void Save(PackagesFolder packages)
        {
            if (changed.Count == 0) { return; }
            packages.ChangeSettings(all =>
            {
                JObject section = all[Section] as JObject ?? new JObject();
                foreach (string key in changed)
                {
                    section.Remove(key);
                    if (Find(key) != null) { section[key] = Find(key); }
                }
                all[Section] = section;
            });
            changed.Clear();
        }
    }
}
