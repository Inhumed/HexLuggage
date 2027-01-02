using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Packaging.ImportPackages
{
    /// <summary>
    /// A part of an older package. It remembers which values were asked for, so the ones that nobody knows can be shown
    /// too.
    /// </summary>
    internal sealed class OldPart
    {
        private readonly JObject data;
        // Their paths, because two values that hold the same count as one in a set of values.
        private readonly HashSet<string> asked;

        public OldPart(JObject data) : this(data, new HashSet<string>()) { }

        private OldPart(JObject data, HashSet<string> asked)
        {
            this.data = data;
            this.asked = asked;
        }

        /// <summary>Where it is in the file, such as intune.assignments[0].</summary>
        public string Path => data.Path;

        /// <summary>
        /// A text, number or yes or no. Empty when it is not there, is null, or has parts of its own.
        /// </summary>
        public string Text(string path)
        {
            if (!(Find(path) is JValue value)) { return ""; }
            asked.Add(value.Path);
            return Write(value);
        }

        public bool IsOn(string path) => Text(path).Equals("true", StringComparison.OrdinalIgnoreCase);

        /// <summary>The objects in a list. Anything else in it stays for ListRest.</summary>
        public IReadOnlyList<OldPart> Parts(string path)
        {
            return (Find(path) as JArray ?? new JArray()).OfType<JObject>().Select(entry => new OldPart(entry, asked))
                .ToList();
        }

        /// <summary>The texts in a list, without empty ones.</summary>
        public IReadOnlyList<string> Texts(string path)
        {
            List<JValue> values = (Find(path) as JArray ?? new JArray()).OfType<JValue>().ToList();
            asked.UnionWith(values.Select(value => value.Path));
            return values.Select(Write).Where(text => text.Length > 0).ToList();
        }

        /// <summary>
        /// Names and values of everything in this part that nobody asked for and that holds something.
        /// </summary>
        public IReadOnlyList<KeyValuePair<string, string>> ListRest(string path = "")
        {
            JToken start = path.Length == 0 ? data : Find(path);
            if (start == null) { return new KeyValuePair<string, string>[0]; }
            return new[] { start }.Concat((start as JContainer)?.Descendants() ?? new JToken[0]).OfType<JValue>()
                .Where(value => asked.Add(value.Path) && Write(value).Length > 0)
                .Select(value => new KeyValuePair<string, string>(value.Path, Write(value))).ToList();
        }

        private JToken Find(string path)
        {
            JToken found = data;
            foreach (string name in path.Split('.'))
            {
                found = (found as JObject)?[name];
            }
            return found;
        }

        private static string Write(JValue value)
        {
            return (Convert.ToString(value.Value, CultureInfo.InvariantCulture) ?? "").Trim();
        }
    }
}
