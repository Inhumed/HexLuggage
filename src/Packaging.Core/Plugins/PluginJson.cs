using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Packages;

namespace Packaging.Plugins
{
    /// <summary>
    /// Reads what a plugin wrote. Anything unknown or of the wrong kind is refused, so that a mistake shows at once and
    /// an older tool never does half of what a newer plugin asks.
    /// </summary>
    internal sealed class PluginJson
    {
        private const int MostNested = 32;

        private readonly JObject data;
        private readonly string place;

        private PluginJson(JObject data, string place, string[] known)
        {
            this.data = data;
            this.place = place;
            string unknown = data.Properties().Select(entry => entry.Name).FirstOrDefault(name =>
                !known.Contains(name));
            if (unknown != null) { throw Refuse(place + " has the unknown entry " + unknown); }
        }

        /// <summary>Reads one object. Dates stay the text they are.</summary>
        public static JObject Parse(string text, string place)
        {
            try
            {
                using (var reader = new JsonTextReader(new StringReader(text))
                {
                    DateParseHandling = DateParseHandling.None, MaxDepth = MostNested
                })
                {
                    JObject data = JObject.Load(reader, new JsonLoadSettings
                    {
                        DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
                    });
                    // Load stops at the end of the object, so anything behind it would go unseen.
                    if (reader.Read()) { throw Refuse(place + " has text behind its end"); }
                    return data;
                }
            }
            catch (JsonException error)
            {
                throw new PackageException(place + " can't be read: " + error.Message, error);
            }
        }

        /// <param name="data">The object.</param>
        /// <param name="place">What it is, for messages.</param>
        /// <param name="known">Every entry it may have.</param>
        public static PluginJson Read(JObject data, string place, params string[] known)
        {
            return new PluginJson(data, place, known);
        }

        public JToken this[string name] => data[name];

        public string GetText(string name, int longest, bool isRequired = false)
        {
            JToken value = data[name];
            if (value != null && value.Type != JTokenType.String)
            {
                throw Refuse(place + ": " + name + " must be text");
            }
            string text = ((string)value ?? "").Trim();
            if (isRequired && text.Length == 0) { throw Refuse(place + " needs " + name); }
            if (text.Length > longest)
            {
                throw Refuse(place + ": " + name + " is longer than " + longest + " characters");
            }
            return text;
        }

        public bool GetFlag(string name)
        {
            JToken value = data[name];
            if (value == null) { return false; }
            if (value.Type != JTokenType.Boolean) { throw Refuse(place + ": " + name + " must be true or false"); }
            return (bool)value;
        }

        /// <summary>A whole number, 0 or more. 0 when it is missing.</summary>
        public int GetCount(string name)
        {
            JToken value = data[name];
            if (value == null) { return 0; }
            if (value.Type != JTokenType.Integer || (decimal)value < 0 || (decimal)value > int.MaxValue)
            {
                throw Refuse(place + ": " + name + " must be a whole number, 0 or more");
            }
            return (int)value;
        }

        /// <summary>Like GetCount, but null when the entry is missing or null, because then nobody knows it.</summary>
        public int? GetKnownCount(string name)
        {
            JToken value = data[name];
            return value == null || value.Type == JTokenType.Null ? (int?)null : GetCount(name);
        }

        /// <summary>One of a few words. The first one when it is missing.</summary>
        public string GetChoice(string name, params string[] allowed)
        {
            string text = GetText(name, 100);
            if (text.Length == 0) { return allowed[0]; }
            if (allowed.Contains(text)) { return text; }
            throw Refuse(place + ": " + name + " must be one of " + string.Join(", ", allowed));
        }

        public IReadOnlyList<string> GetTexts(string name, int longest)
        {
            return GetList(name).Select(entry => entry.Type == JTokenType.String && ((string)entry).Trim().Length > 0
                && ((string)entry).Length <= longest ? ((string)entry).Trim()
                    : throw Refuse(place + ": " + name + " may only hold text of 1 to " + longest + " characters"))
                .ToList();
        }

        public IReadOnlyList<T> GetObjects<T>(string name, Func<JObject, T> read)
        {
            return GetList(name).Select(entry => read(entry as JObject
                ?? throw Refuse(place + ": " + name + " may only hold objects"))).ToList();
        }

        /// <summary>An object with nothing but texts, such as the values to save.</summary>
        public IReadOnlyDictionary<string, string> GetValues(string name, int most, int longest)
        {
            JToken value = data[name];
            if (value == null) { return new Dictionary<string, string>(); }
            if (!(value is JObject holder)) { throw Refuse(place + ": " + name + " must be an object"); }
            PluginJson inner = Read(holder, place + ", " + name, holder.Properties().Select(entry => entry.Name)
                .ToArray());
            if (holder.Count > most) { throw Refuse(place + ": " + name + " has more than " + most + " entries"); }
            return holder.Properties().ToDictionary(entry => entry.Name, entry => inner.GetText(entry.Name, longest));
        }

        private JArray GetList(string name)
        {
            JToken value = data[name];
            if (value == null) { return new JArray(); }
            return value as JArray ?? throw Refuse(place + ": " + name + " must be a list");
        }

        public static PackageException Refuse(string problem) => new PackageException(problem + ".");
    }
}
