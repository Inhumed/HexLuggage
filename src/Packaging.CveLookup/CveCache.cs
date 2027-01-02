using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Files;

namespace Packaging.CveLookup
{
    /// <summary>
    /// Keeps the answers for half a day, in the plugin's own folder. So a lookup that was stopped goes on where it was,
    /// and the public list isn't asked twice for the same.
    /// </summary>
    internal sealed class CveCache
    {
        private static readonly TimeSpan Longest = TimeSpan.FromHours(12);
        private readonly string folder;

        /// <param name="ownFolder">The folder that the tool gave.</param>
        public CveCache(string ownFolder) => folder = FileStore.Combine(ownFolder, "Answers");

        /// <summary>The entries for these words. Null when nobody asked lately.</summary>
        public IReadOnlyList<JObject> Find(string words, DateTime now)
        {
            string path = GetPath(words);
            if (!FileStore.FileExists(path)) { return null; }
            try
            {
                var saved = JsonConvert.DeserializeObject<JObject>(FileStore.ReadText(path), Settings);
                DateTime at = DateTime.Parse((string)saved["at"], CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind);
                bool isFresh = at <= now && now - at < Longest && (string)saved["words"] == words;
                return isFresh ? ((JArray)saved["entries"]).Cast<JObject>().ToList() : null;
            }
            // A damaged file is the same as none: the list is asked again.
            catch (Exception error) when (error is JsonException || error is FormatException
                || error is ArgumentNullException || error is NullReferenceException || error is InvalidCastException)
            {
                return null;
            }
        }

        public void Keep(string words, IReadOnlyList<JObject> entries, DateTime now)
        {
            FileStore.CreateFolder(folder);
            foreach (string name in FileStore.ListFilesIn(folder))
            {
                string old = FileStore.Combine(folder, name);
                if (now - FileStore.GetTime(old).ToUniversalTime() > Longest) { FileStore.DeleteFile(old); }
            }
            FileStore.WriteText(GetPath(words), new JObject
            {
                ["words"] = words, ["at"] = now.ToString("o", CultureInfo.InvariantCulture),
                ["entries"] = new JArray(entries.Cast<object>().ToArray())
            }.ToString(Formatting.None));
        }

        // Without this, the reader turns a time into another kind of value.
        private static JsonSerializerSettings Settings { get; } = new JsonSerializerSettings
        {
            DateParseHandling = DateParseHandling.None
        };

        /// <summary>A name such as C++/CLI can't be the name of a file.</summary>
        private string GetPath(string words)
        {
            using (SHA256 hash = SHA256.Create())
            {
                byte[] sum = hash.ComputeHash(Encoding.UTF8.GetBytes(words.ToLowerInvariant()));
                return FileStore.Combine(folder, BitConverter.ToString(sum, 0, 12).Replace("-", "") + ".json");
            }
        }
    }
}
