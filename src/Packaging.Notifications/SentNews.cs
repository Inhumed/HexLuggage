using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Plugins;

namespace Packaging.Notifications
{
    /// <summary>
    /// What this person's messages already said, for one Packages folder. It is in the folder that the tool gives the
    /// plugin, and holds no address and no name of a person.
    /// </summary>
    internal sealed class SentNews
    {
        private readonly string file;
        private HashSet<string> sent = new HashSet<string>();

        private SentNews(string file) => this.file = file;

        /// <summary>The live versions of the last time. Null when nobody looked before.</summary>
        public IReadOnlyDictionary<string, LiveVersion> Live { get; private set; }
        private IReadOnlyDictionary<string, LiveVersion> unsureLive;
        /// <summary>Goes up with each message, so that a page can tell whether it is still right.</summary>
        public int Turn { get; private set; }
        /// <summary>What a message said that may have arrived, or not. Usually empty.</summary>
        public IReadOnlyList<string> Unsure { get; private set; } = new string[0];
        public DateTime? UnsureSince { get; private set; }

        /// <exception cref="IOException">The file is damaged. Starting new would send everything again.</exception>
        public static SentNews Read(string ownFolder, string packagesFolder)
        {
            var news = new SentNews(FileStore.Combine(ownFolder, "Sent " + PluginFiles.GetShortName(packagesFolder) + ".json"));
            if (!FileStore.FileExists(news.file)) { return news; }
            try
            {
                var saved = JsonConvert.DeserializeObject<JObject>(FileStore.ReadText(news.file),
                    new JsonSerializerSettings { DateParseHandling = DateParseHandling.None });
                news.sent = new HashSet<string>(saved["sent"].Select(key => (string)key));
                news.Unsure = saved["unsure"].Select(key => (string)key).ToList();
                news.UnsureSince = saved["unsureSince"].Type == JTokenType.Null ? (DateTime?)null
                    : DateTime.Parse((string)saved["unsureSince"], CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind);
                news.Turn = (int)saved["turn"];
                news.Live = ReadLive(saved["live"]);
                news.unsureLive = ReadLive(saved["unsureLive"]);
                return news;
            }
            catch (Exception error) when (error is JsonException || error is FormatException
                || error is ArgumentNullException || error is NullReferenceException || error is InvalidCastException)
            {
                throw new IOException("The list of what was sent is damaged. Delete it to start new, and then "
                    + "everything is sent once more: " + news.file, error);
            }
        }

        /// <summary>A package can go back and forth between two versions, so that is always news.</summary>
        public bool IsNew(NewsItem item)
        {
            return item.Kind == NewsKind.Published || item.Keys.Any(key => !sent.Contains(key));
        }

        /// <summary>Lets go of what isn't the case any more, so it is news when it comes back.</summary>
        /// <param name="kind">Only this kind. Call it only when its source was asked.</param>
        /// <param name="keys">Everything of this kind that is the case now.</param>
        public void Forget(NewsKind kind, IEnumerable<string> keys)
        {
            var now = new HashSet<string>(keys);
            int removed = sent.RemoveWhere(key => key.StartsWith(kind + "|", StringComparison.Ordinal)
                && !now.Contains(key));
            if (removed > 0) { Save(); }
        }

        /// <summary>Call it right before sending. What goes wrong from then on may have arrived.</summary>
        public void StartSending(IEnumerable<string> keys, IReadOnlyDictionary<string, LiveVersion> live, DateTime now)
        {
            Turn++;
            Unsure = keys.ToList();
            unsureLive = live;
            UnsureSince = now;
            Save();
        }

        /// <param name="isSent">False when the server refused the message.</param>
        public void EndSending(bool isSent)
        {
            if (isSent)
            {
                sent.UnionWith(Unsure);
                Live = unsureLive;
            }
            Turn++;
            unsureLive = null;
            Unsure = new string[0];
            UnsureSince = null;
            Save();
        }

        public void SetLive(IReadOnlyDictionary<string, LiveVersion> live)
        {
            Live = live;
            Save();
        }

        private void Save()
        {
            FileStore.WriteText(file, new JObject
            {
                ["schemaVersion"] = 1, ["sent"] = new JArray(sent.OrderBy(key => key, StringComparer.Ordinal)),
                ["unsure"] = new JArray(Unsure),
                ["unsureSince"] = UnsureSince?.ToString("o", CultureInfo.InvariantCulture),
                ["turn"] = Turn, ["live"] = WriteLive(Live), ["unsureLive"] = WriteLive(unsureLive)
            }.ToString());
        }

        public static JObject WriteLive(IReadOnlyDictionary<string, LiveVersion> live)
        {
            return live == null ? null : new JObject(live.Select(entry => new JProperty(entry.Key, new JObject
            {
                ["id"] = entry.Value.Id, ["version"] = entry.Value.Version, ["madeAt"] = entry.Value.MadeAt
            })));
        }

        public static IReadOnlyDictionary<string, LiveVersion> ReadLive(JToken saved)
        {
            return (saved as JObject)?.Properties().ToDictionary(entry => entry.Name, entry => new LiveVersion(
                (string)entry.Value["id"], (string)entry.Value["version"], (string)entry.Value["madeAt"]));
        }
    }
}
