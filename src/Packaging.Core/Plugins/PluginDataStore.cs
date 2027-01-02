using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Plugins
{
    /// <summary>
    /// The last numbers that each plugin supplied, in this person's own Windows profile. They belong to one Packages
    /// folder, because another one has other packages.
    /// </summary>
    public sealed class PluginDataStore
    {
        private readonly string root;

        /// <param name="root">Where they are. The caller decides, so tests never touch the real one.</param>
        public PluginDataStore(string root) => this.root = root;

        /// <summary>Keeps these numbers, and lets go of the plugin's older ones about the same place.</summary>
        internal void Save(PackagesFolder packages, PluginManifest supplier, PluginRows rows, DateTime takenAt)
        {
            var saved = new JObject
            {
                ["schemaVersion"] = 1, ["packagesFolder"] = packages.Path, ["supplier"] = supplier.Id,
                ["supplierName"] = supplier.Name, ["supplierVersion"] = supplier.Version,
                ["takenAt"] = takenAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                ["format"] = rows.Format, ["place"] = rows.Place, ["rows"] = rows.Rows
            };
            string folder = FileStore.Combine(root, supplier.Id);
            FileStore.CreateFolder(folder);
            string old = List(packages, new[] { rows.Format }, null).Where(entry =>
                (string)entry["supplier"] == supplier.Id && (string)entry["place"] == rows.Place)
                .Select(entry => (string)entry["file"]).FirstOrDefault();
            FileStore.WriteText(old ?? FileStore.Combine(folder, Guid.NewGuid().ToString("N") + ".json"),
                saved.ToString(Formatting.None));
        }

        /// <summary>What was supplied for this Packages folder, in these formats.</summary>
        /// <param name="packages">The Packages folder.</param>
        /// <param name="formats">The formats that the reader says it reads.</param>
        /// <param name="log">Gets a line for each file that can't be read. Null for none.</param>
        private IEnumerable<JObject> List(PackagesFolder packages, IReadOnlyList<string> formats, Action<string> log)
        {
            if (!FileStore.FolderExists(root)) { yield break; }
            foreach (string name in FileStore.ListFiles(root).Where(name =>
                name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).OrderBy(name => name))
            {
                string file = FileStore.Combine(root, name);
                JObject saved = null;
                try
                {
                    saved = PluginJson.Parse(FileStore.ReadText(file), file);
                    // Somebody could have changed the file, so it is checked like a new answer.
                    PluginRows.Read(new JObject
                    {
                        ["format"] = saved["format"], ["place"] = saved["place"], ["rows"] = saved["rows"]
                    }, file);
                }
                catch (Exception error) when (error is PackageException || error is IOException
                    || error is UnauthorizedAccessException)
                {
                    log?.Invoke("Numbers of a plugin can't be read, so they count as not known: " + error.Message);
                    continue;
                }
                bool isSame = string.Equals((string)saved["packagesFolder"], packages.Path,
                    StringComparison.OrdinalIgnoreCase);
                if (!isSame || !formats.Contains((string)saved["format"])) { continue; }
                saved["file"] = file;
                yield return saved;
            }
        }

        /// <summary>The same for a question to a plugin.</summary>
        internal JArray Describe(PackagesFolder packages, IReadOnlyList<string> formats, Action<string> log)
        {
            var all = new JArray();
            if (formats.Count == 0) { return all; }
            foreach (JObject saved in List(packages, formats, log))
            {
                foreach (string own in new[] { "file", "packagesFolder", "schemaVersion" }) { saved.Remove(own); }
                all.Add(saved);
            }
            return all;
        }
    }
}
