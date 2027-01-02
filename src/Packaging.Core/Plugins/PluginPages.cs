using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Packaging.Plugins
{
    /// <summary>
    /// For a plugin that is a C# program: the answers that the tool knows. See "Question and answers" in docs/plugins.md.
    /// </summary>
    public static class PluginPages
    {
        public static JObject Row(string name, string value) => new JObject { ["name"] = name, ["value"] = value };

        public static JObject Show(string title, string intro, string button, JObject state, IEnumerable<JObject> rows,
            IEnumerable<JObject> fields)
        {
            return new JObject
            {
                ["type"] = "page", ["title"] = title, ["intro"] = intro, ["button"] = button, ["state"] = state,
                ["rows"] = new JArray(rows.Cast<object>().ToArray()),
                ["fields"] = new JArray(fields.Cast<object>().ToArray())
            };
        }

        public static JObject Finish(string result, string heading, string text, string next)
        {
            return new JObject
            {
                ["type"] = "done", ["result"] = result, ["heading"] = heading, ["text"] = text, ["next"] = next
            };
        }

        public static JObject Refuse(string field, string problem)
        {
            return new JObject { ["type"] = "problems", ["problems"] = new JObject { [field] = problem } };
        }
    }
}
