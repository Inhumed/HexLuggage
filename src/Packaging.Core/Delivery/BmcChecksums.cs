using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Delivery
{
    /// <summary>How far the checksum of a package is.</summary>
    public enum ChecksumState
    {
        /// <summary>It belongs to the live package.</summary>
        Current,
        /// <summary>It belongs to a package that was live before.</summary>
        Stale,
        /// <summary>Nobody looked for it yet.</summary>
        Missing,
        /// <summary>The script looked, but can't give it.</summary>
        Refused
    }

    /// <summary>What the script found out about the zip that BMC made of a package.</summary>
    public sealed class BmcChecksum
    {
        public ChecksumState State { get; internal set; }
        /// <summary>What it means, and what the script said about it.</summary>
        public string Text { get; internal set; }
        internal string Checksum { get; set; }
        internal string ZipName { get; set; }
        internal long SizeKb { get; set; }
        internal long CompressedKb { get; set; }
        internal long FileCount { get; set; }
    }

    /// <summary>
    /// Exchanges three files with the script that can read BMC's own package folder. The checksum is the MD5 of the
    /// zip that BMC makes, so nobody can work it out before the package is published there.
    /// </summary>
    public sealed class BmcChecksums
    {
        public const string RequestName = "BmcChecksumRequest.json";
        public const string AnswerName = "BmcPackageChecksums.json";
        public const string StatusName = "BmcChecksumWatcher.status.json";

        /// <summary>After this many missed checks, the script probably doesn't run.</summary>
        private const int MissedChecks = 3;
        private const string TimeFormat = "yyyy-MM-ddTHH:mm:ssZ";

        private readonly string folder;

        public BmcChecksums(BmcSettings settings)
        {
            folder = settings.ChecksumPath;
        }

        /// <summary>What BMC calls a package that was made from a folder.</summary>
        internal static string GetPackageName(string name) => name + ".cst";

        /// <param name="name">The package's name.</param>
        /// <param name="liveSince">When the live version went live.</param>
        public BmcChecksum Find(string name, DateTime liveSince)
        {
            JToken entry = Read(AnswerName)["packages"]?[GetPackageName(name)];
            if (entry == null) { return Describe(ChecksumState.Missing, "There is no checksum for this package yet."); }
            if (!IsSameTime(entry["publishedUtc"], liveSince))
            {
                return Describe(ChecksumState.Stale, "The checksum belongs to a package that was live before.");
            }
            string checksum = (string)entry["checksum"] ?? "";
            bool isGood = (string)entry["status"] == "Found" && (bool?)entry["hashVerified"] == true
                && Regex.IsMatch(checksum, "^[0-9a-fA-F]{32}$");
            if (!isGood)
            {
                return Describe(ChecksumState.Refused, "The script can't give the checksum yet. It says: "
                    + (string)entry["status"] + ". " + (string)entry["message"]);
            }
            return new BmcChecksum
            {
                State = ChecksumState.Current, Text = "The checksum belongs to the live package.", Checksum = checksum,
                ZipName = GetText(entry, "zipName"), SizeKb = GetNumber(entry, "sizeKb"),
                CompressedKb = GetNumber(entry, "compressedKb"), FileCount = GetNumber(entry, "fileCount")
            };
        }

        /// <summary>Asks the script for the checksum. What others asked for stays.</summary>
        public void Request(string name, DateTime liveSince)
        {
            string file = FileStore.Combine(folder, RequestName);
            FileStore.CreateFolder(folder);
            PackageLock.Wait(file, () =>
            {
                JObject request = Read(RequestName);
                string now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                var list = new JArray((request["packages"] as JArray ?? new JArray())
                    .Where(entry => (string)entry["name"] != GetPackageName(name)));
                list.Add(new JObject
                {
                    ["name"] = GetPackageName(name), ["publishedUtc"] = ToText(liveSince), ["requestedUtc"] = now
                });
                request["schemaVersion"] = request["schemaVersion"] ?? "1.0.0";
                request["status"] = "Refresh";
                request["requestedUtc"] = now;
                request["requestedBy"] = Environment.UserName;
                request["updatedUtc"] = now;
                request["packages"] = list;
                FileStore.WriteText(file, request.ToString());
            });
        }

        /// <summary>Warns when the script doesn't seem to run. Empty when it does.</summary>
        public string GetScriptProblem()
        {
            JObject status = Read(StatusName);
            if (!DateTime.TryParse((string)status["lastCheckUtc"], CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime last))
            {
                return "No script has looked for checksums in this folder yet: " + folder;
            }
            int seconds = Math.Max((int?)status["intervalSeconds"] ?? 0, 60);
            return DateTime.UtcNow - last <= TimeSpan.FromSeconds(MissedChecks * seconds) ? ""
                : "The script that looks for checksums doesn't seem to run. It last checked on "
                    + last.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) + ".";
        }

        private static BmcChecksum Describe(ChecksumState state, string text)
        {
            return new BmcChecksum { State = state, Text = text.Trim() };
        }

        private static string ToText(DateTime time)
        {
            return time.ToUniversalTime().ToString(TimeFormat, CultureInfo.InvariantCulture);
        }

        /// <summary>The script's own time has more digits, so only whole seconds count.</summary>
        private static bool IsSameTime(JToken text, DateTime time)
        {
            return DateTime.TryParse((string)text, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime other)
                && ToText(other) == ToText(time);
        }

        private static string GetText(JToken entry, string key)
        {
            string text = (string)entry[key];
            return string.IsNullOrEmpty(text) ? throw GetIncomplete(key) : text;
        }

        private static long GetNumber(JToken entry, string key)
        {
            return entry[key]?.Type == JTokenType.Integer ? (long)entry[key] : throw GetIncomplete(key);
        }

        private static PackageException GetIncomplete(string key)
        {
            return new PackageException("The answer in " + AnswerName + " has no " + key + ". Ask for it again.");
        }

        /// <summary>Reads one of the files. Empty when it isn't there.</summary>
        private JObject Read(string name)
        {
            string file = FileStore.Combine(folder, name);
            if (!FileStore.FileExists(file)) { return new JObject(); }
            try
            {
                // Dates stay texts, so the entries of others are written back as they were.
                using (var reader = new JsonTextReader(new StringReader(FileStore.ReadNewText(file))))
                {
                    reader.DateParseHandling = DateParseHandling.None;
                    return JObject.Load(reader);
                }
            }
            catch (JsonException error)
            {
                throw new PackageException("This file can't be read. Somebody may just be writing it, so try again: "
                    + file, error);
            }
        }
    }
}
