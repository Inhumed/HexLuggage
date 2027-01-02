using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Files;

namespace Packaging.Packages
{
    /// <summary>One published version of a package.</summary>
    public sealed class PublishedVersion
    {
        private readonly JObject data;

        internal PublishedVersion(JObject data, bool isLive)
        {
            this.data = data;
            IsLive = isLive;
        }

        /// <summary>The name of its folder in Archive, such as 1.2.3-b2.</summary>
        public string Id => (string)data["id"];
        public string AppName => (string)data["app"] ?? "";
        public string AppVersion => (string)data["version"] ?? "";
        public int Build => (int)data["build"];
        public string Status => (string)data["status"] ?? "";
        public string Note => (string)data["note"] ?? "";
        public DateTime PublishedAt => ((DateTime)data["publishedAt"]).ToLocalTime();
        public string PublishedBy => (string)data["publishedBy"] ?? "";
        public bool IsLive { get; }

        public PackageUse Use => FileHashes.ReadUse(data["use"]);

        /// <summary>One hash that proves that no file in the package changed. See FileHashes.</summary>
        internal string Fingerprint => (string)data["packageSha256"];

        /// <summary>What a plugin keeps with this version. A copy, so nobody changes the record through it.</summary>
        internal JObject GetPluginValues(string plugin)
        {
            return (JObject)((data["plugins"] as JObject)?[plugin] as JObject)?.DeepClone() ?? new JObject();
        }
    }

    /// <summary>One thing that somebody did with a published package.</summary>
    public sealed class HistoryEntry
    {
        internal HistoryEntry(DateTime at, string by, string action, string version, string note)
        {
            At = at;
            By = by;
            Action = action;
            Version = version;
            Note = note;
        }

        public DateTime At { get; }
        public string By { get; }
        public string Action { get; }
        public string Version { get; }
        public string Note { get; }
    }

    /// <summary>Record.json: every published version of one package, which one is live, and who did what.</summary>
    public sealed class PackageRecord
    {
        public const string FileName = "Record.json";
        public const string Published = "Published";
        internal const string RolledBack = "Rolled back";
        private static readonly string[] LiveActions = { Published, RolledBack };

        /// <summary>Each status, and the ones that may follow it.</summary>
        private static readonly Dictionary<string, string[]> Following = new Dictionary<string, string[]>
        {
            [Published] = new[] { "Validated", "Legacy" },
            ["Validated"] = new[] { "Deployed", "Legacy", Published },
            ["Deployed"] = new[] { "Legacy", Published },
            ["Legacy"] = new[] { Published }
        };

        private readonly string path;
        private readonly JObject data;

        private PackageRecord(string path, JObject data)
        {
            this.path = path;
            this.data = data;
        }

        /// <summary>Every version, the newest first.</summary>
        public IReadOnlyList<PublishedVersion> Versions => Entries
            .Select(entry => new PublishedVersion(entry, (string)entry["id"] == (string)data["live"])).Reverse()
            .ToList();

        public PublishedVersion Live => Versions.FirstOrDefault(version => version.IsLive);

        /// <summary>When the live version went live. That is later than its publish time after a rollback.</summary>
        public DateTime LiveSince
        {
            get
            {
                JToken change = (data["history"] as JArray ?? new JArray()).LastOrDefault(entry =>
                    (string)entry["version"] == Live.Id && LiveActions.Contains((string)entry["action"]));
                return change?["at"]?.Type == JTokenType.Date ? ((DateTime)change["at"]).ToLocalTime()
                    : Live.PublishedAt;
            }
        }

        /// <summary>What happened to the package, the newest first.</summary>
        public IReadOnlyList<HistoryEntry> History => (data["history"] as JArray ?? new JArray()).OfType<JObject>()
            .Where(entry => entry["at"]?.Type == JTokenType.Date)
            .Select(entry => new HistoryEntry(((DateTime)entry["at"]).ToLocalTime(), (string)entry["by"] ?? "",
                (string)entry["action"] ?? "", (string)entry["version"] ?? "", (string)entry["note"] ?? ""))
            .Reverse().ToList();

        private IEnumerable<JObject> Entries => ((JArray)data["versions"]).Cast<JObject>();

        /// <summary>Reads the record in the package's folder in Built. Null when nothing was published yet.</summary>
        public static PackageRecord Open(string home)
        {
            string path = FileStore.Combine(home, FileName);
            if (!FileStore.FileExists(path)) { return null; }
            try
            {
                JObject data = JObject.Parse(FileStore.ReadText(path));
                if (IsComplete(data)) { return new PackageRecord(path, data); }
            }
            catch (JsonException error)
            {
                throw new PackageException("The record of this package is damaged: " + path, error);
            }
            throw new PackageException("The record of this package is not complete: " + path);
        }

        private static bool IsComplete(JObject data)
        {
            return data["versions"] is JArray list && list.Count > 0
                && list.All(entry => entry is JObject && (string)entry["id"] != null
                    && (string)entry["packageSha256"] != null && entry["build"]?.Type == JTokenType.Integer
                    && entry["publishedAt"]?.Type == JTokenType.Date);
        }

        /// <summary>
        /// Before 2027-01-01 the tool removed the old record before it put the new one in place. When it was cut off
        /// in between, the new one is complete but has the wrong name.
        /// </summary>
        internal static void FinishWrite(string home)
        {
            string path = FileStore.Combine(home, FileName);
            string partial = path + ".new";
            if (FileStore.FileExists(path) || !FileStore.FileExists(partial)) { return; }
            try { if (!IsComplete(JObject.Parse(FileStore.ReadText(partial)))) { return; } }
            catch (JsonException) { return; }
            FileStore.MoveFile(partial, path);
        }

        internal static PackageRecord Create(string home, string type, string name)
        {
            return new PackageRecord(FileStore.Combine(home, FileName), new JObject
            {
                ["schemaVersion"] = 1, ["type"] = type, ["name"] = name, ["live"] = "",
                ["versions"] = new JArray(), ["history"] = new JArray()
            });
        }

        /// <summary>The app's version, in a form that can be the name of a folder.</summary>
        internal static string GetFolderName(string version, int build)
        {
            string safe = Regex.Replace(version, "[^A-Za-z0-9.-]+", "-").Trim('.', '-');
            return (safe.Length == 0 ? "0" : safe) + "-b" + build;
        }

        /// <summary>Finds the version with exactly these files. Null when there is none.</summary>
        internal PublishedVersion FindSame(string fingerprint)
        {
            return Versions.FirstOrDefault(version => version.Fingerprint == fingerprint);
        }

        /// <summary>Finds a version by its folder name, or by the app's version when that has only one build.</summary>
        public PublishedVersion Find(string text)
        {
            PublishedVersion exact = Versions.FirstOrDefault(version =>
                version.Id.Equals(text, StringComparison.OrdinalIgnoreCase));
            if (exact != null) { return exact; }
            PublishedVersion[] same = Versions.Where(version => version.AppVersion == text).ToArray();
            if (same.Length == 1) { return same[0]; }
            throw new PackageException((same.Length == 0 ? "There is no version " + text + ". "
                : "Version " + text + " has more than one build. ") + "Choose one of: "
                + string.Join(", ", (same.Length == 0 ? Versions : same).Select(version => version.Id)));
        }

        internal void Add(JObject version)
        {
            ((JArray)data["versions"]).Add(version);
            SetLive((string)version["id"], Published, (string)version["note"]);
        }

        internal void SetLive(string id, string action, string note)
        {
            data["live"] = id;
            AddHistory(id, action, note);
        }

        /// <summary>The statuses that a live version can get next.</summary>
        public static IReadOnlyList<string> GetNextStatuses(PublishedVersion live)
        {
            string[] allowed = Following.TryGetValue(live.Status, out string[] next) ? next : new[] { Published };
            // Packagers use a tool themselves, so it is never deployed.
            return live.Use == PackageUse.Tool ? allowed.Where(entry => entry != "Deployed").ToArray() : allowed;
        }

        /// <summary>Changes the status of the live version.</summary>
        internal void SetStatus(string status, string note)
        {
            string known = Following.Keys.FirstOrDefault(entry =>
                entry.Equals(status, StringComparison.OrdinalIgnoreCase));
            string now = Live.Status;
            IReadOnlyList<string> allowed = GetNextStatuses(Live);
            if (known == null || !allowed.Contains(known))
            {
                throw new PackageException("This package is " + now + ". It can become: "
                    + string.Join(", ", allowed));
            }
            Entries.First(entry => (string)entry["id"] == Live.Id)["status"] = known;
            AddHistory(Live.Id, known, note);
        }

        /// <summary>Keeps what a plugin did with a version, beside the version itself.</summary>
        /// <param name="id">The version.</param>
        /// <param name="plugin">The plugin's id. It only ever sees and changes its own values.</param>
        /// <param name="title">The plugin's name, for the history.</param>
        /// <param name="values">What to keep. An empty value removes the old one.</param>
        internal void SetPluginValues(string id, string plugin, string title,
            IReadOnlyDictionary<string, string> values)
        {
            const int most = 50;
            JObject version = Entries.FirstOrDefault(entry => (string)entry["id"] == id)
                ?? throw new PackageException("There is no version " + id + " any more.");
            JObject all = version["plugins"] as JObject ?? new JObject();
            JObject own = all[plugin] as JObject ?? new JObject();
            foreach (KeyValuePair<string, string> pair in values)
            {
                own.Remove(pair.Key);
                if (pair.Value.Length > 0) { own[pair.Key] = pair.Value; }
            }
            if (own.Count > most) { throw new PackageException("A plugin can keep " + most + " values at most."); }
            all[plugin] = own;
            version["plugins"] = all;
            AddHistory(id, "Plugin", title + " saved: " + string.Join(", ", values.Keys));
        }

        internal void Save() => FileStore.WriteText(path, data.ToString());

        internal void AddHistory(string id, string action, string note)
        {
            if (!(data["history"] is JArray)) { data["history"] = new JArray(); }
            ((JArray)data["history"]).Add(new JObject
            {
                ["at"] = DateTime.UtcNow, ["by"] = Environment.UserName, ["action"] = action, ["version"] = id,
                ["note"] = note
            });
        }
    }
}
