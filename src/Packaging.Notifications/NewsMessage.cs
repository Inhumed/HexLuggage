using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.Notifications
{
    /// <summary>One email in plain text.</summary>
    internal sealed class NewsMessage
    {
        private const int MostLines = 15;
        private const int LongestLine = 250;

        private static readonly Dictionary<NewsKind, string[]> Titles = new Dictionary<NewsKind, string[]>
        {
            [NewsKind.Holes] = new[] { "Security holes in our versions", "package with security holes",
                "packages with security holes", "Plugins > Metrics" },
            [NewsKind.Failures] = new[] { "The same failure on many PCs", "failure on many PCs",
                "failures on many PCs", "Plugins > Package results" },
            [NewsKind.Newer] = new[] { "Newer versions", "newer version", "newer versions",
                "Plugins > Newest versions" },
            [NewsKind.Published] = new[] { "Published or rolled back", "published package", "published packages",
                "the list of packages" }
        };

        private NewsMessage() { }

        public IReadOnlyList<string> To { get; private set; }
        public string Subject { get; private set; }
        /// <summary>Each part with its heading and its lines.</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Parts { get; private set; }

        public string Text => string.Join("\r\n\r\n", Parts.Select(part => part.Key + "\r\n" + part.Value));

        public static NewsMessage Write(IReadOnlyList<string> to, IReadOnlyList<NewsItem> items,
            IEnumerable<string> sources)
        {
            var parts = new List<KeyValuePair<string, string>>();
            var counts = new List<string>();
            foreach (KeyValuePair<NewsKind, string[]> title in Titles)
            {
                string[] lines = items.Where(item => item.Kind == title.Key).Select(item => "- " + Shorten(item.Text))
                    .ToArray();
                if (lines.Length == 0) { continue; }
                counts.Add(lines.Length + " " + title.Value[lines.Length == 1 ? 1 : 2]);
                IEnumerable<string> shown = lines.Take(MostLines);
                if (lines.Length > MostLines)
                {
                    shown = shown.Concat(new[] { "- and " + (lines.Length - MostLines) + " more, see "
                        + title.Value[3] + " in the packaging tool" });
                }
                parts.Add(new KeyValuePair<string, string>(title.Value[0], string.Join("\r\n", shown)));
            }
            parts.Add(new KeyValuePair<string, string>("Where this comes from", string.Join("\r\n", sources.Select(
                source => "- " + source)) + "\r\nEach line is sent once. What is not listed here is not proof that all "
                + "is well."));
            return new NewsMessage { To = to, Subject = "Packages: " + string.Join(", ", counts), Parts = parts };
        }

        public static NewsMessage WriteTest(IReadOnlyList<string> to)
        {
            return new NewsMessage
            {
                To = to, Subject = "Packages: a test message",
                Parts = new[]
                {
                    new KeyValuePair<string, string>("This is a test",
                        "The packaging tool can send news about packages to this address. Nothing needs to be done.")
                }
            };
        }

        /// <summary>What Microsoft Graph gets.</summary>
        public JObject ToJson()
        {
            return new JObject
            {
                ["message"] = new JObject
                {
                    ["subject"] = Subject,
                    // As text, so nothing in the name of an app can become a part of a web page.
                    ["body"] = new JObject { ["contentType"] = "Text", ["content"] = Text },
                    ["toRecipients"] = new JArray(To.Select(address => new JObject
                    {
                        ["emailAddress"] = new JObject { ["address"] = address }
                    }).Cast<object>().ToArray())
                }
            };
        }

        /// <summary>The whole message, for the page before it is sent.</summary>
        public IEnumerable<JObject> Describe()
        {
            yield return PluginPages.Row("To", string.Join("; ", To));
            yield return PluginPages.Row("Subject", Subject);
            foreach (KeyValuePair<string, string> part in Parts)
            {
                yield return PluginPages.Row(part.Key, part.Value.Replace("\r\n", "\n"));
            }
        }

        /// <summary>For the page's state, to send exactly what was shown.</summary>
        public JObject Keep()
        {
            return new JObject
            {
                ["to"] = new JArray(To), ["subject"] = Subject,
                ["parts"] = new JArray(Parts.Select(part => PluginPages.Row(part.Key, part.Value))
                    .Cast<object>().ToArray())
            };
        }

        public static NewsMessage Read(JToken kept)
        {
            return new NewsMessage
            {
                To = kept["to"].Select(address => (string)address).ToList(), Subject = (string)kept["subject"],
                Parts = kept["parts"].Select(part => new KeyValuePair<string, string>((string)part["name"],
                    (string)part["value"])).ToList()
            };
        }

        /// <summary>One line per item, whatever a name holds.</summary>
        private static string Shorten(string text)
        {
            var line = new StringBuilder();
            foreach (char sign in text) { line.Append(char.IsControl(sign) ? ' ' : sign); }
            return line.Length <= LongestLine ? line.ToString()
                : line.ToString(0, LongestLine - 3).TrimEnd() + "...";
        }
    }
}
