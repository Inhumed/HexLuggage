using System;
using Newtonsoft.Json.Linq;

namespace Packaging.HexHerald
{
    /// <summary>One Win32 app in Intune, the kind that a package of ours becomes.</summary>
    internal sealed class IntuneApp
    {
        private const int LongestName = 300;
        private const int LongestVersion = 100;

        private IntuneApp() { }

        /// <summary>Intune's own ID. It stays the same when somebody renames the app.</summary>
        public string Id { get; private set; }
        public string Name { get; private set; }
        /// <summary>What somebody typed at the upload. Empty when nobody did.</summary>
        public string Version { get; private set; }
        /// <summary>Whether a group gets it. Null when Intune doesn't say.</summary>
        public bool? IsAssigned { get; private set; }
        /// <summary>False while its files are not there completely. Then no PC can install it.</summary>
        public bool IsFinished { get; private set; }
        /// <summary>The package that it belonged to when it was read, as Type/Name. Empty for none.</summary>
        public string Package { get; private set; } = "";

        /// <summary>From an answer of Microsoft Graph.</summary>
        public static IntuneApp Read(JObject app)
        {
            var name = ((string)app["displayName"] ?? "").Trim();
            return new IntuneApp
            {
                Id = ((string)app["id"]).ToLowerInvariant(),
                Name = name.Length == 0 ? "(no name)" : Cut(name, LongestName),
                Version = Cut(((string)app["displayVersion"] ?? "").Trim(), LongestVersion),
                IsAssigned = (bool?)app["isAssigned"],
                // An entry that is missing is no reason to call an app broken.
                IsFinished = ((string)app["publishingState"] ?? "published") == "published"
            };
        }

        /// <summary>From the numbers that this plugin supplied before.</summary>
        public static IntuneApp ReadRow(JToken row)
        {
            return new IntuneApp
            {
                Id = (string)row["externalId"], Name = (string)row["externalName"],
                Version = (string)row["version"] ?? "", IsAssigned = (bool?)row["assigned"], IsFinished = true,
                Package = (string)row["package"]
            };
        }

        /// <summary>One row of the format deployment.</summary>
        /// <param name="package">Our package as Type/Name, or empty.</param>
        public JObject ToRow(string package)
        {
            var row = new JObject { ["package"] = package, ["externalId"] = Id, ["externalName"] = Name };
            if (Version.Length > 0) { row["version"] = Version; }
            if (IsAssigned != null) { row["assigned"] = IsAssigned; }
            return row;
        }

        /// <summary>The app in words, such as: Sample App, version 1.0, assigned.</summary>
        public string Describe()
        {
            return Name + (Version.Length > 0 ? ", version " + Version : ", no version entered")
                + (IsAssigned == null ? "" : IsAssigned == true ? ", assigned" : ", not assigned");
        }

        private static string Cut(string text, int longest)
        {
            return text.Length <= longest ? text : text.Substring(0, longest);
        }
    }
}
