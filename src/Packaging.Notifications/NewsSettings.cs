using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Packaging.SignIn;

namespace Packaging.Notifications
{
    /// <summary>What everybody agreed on in the settings of this plugin.</summary>
    internal sealed class NewsSettings
    {
        private const int MostPeople = 20;
        private const int UsualPcs = 5;

        private readonly JObject values;

        public NewsSettings(JObject values)
        {
            this.values = values;
            To = Get("to").Split(new[] { ';', ',', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(address => address.Trim()).Where(address => address.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public IReadOnlyList<string> To { get; }
        /// <summary>The number of this plugin's registration at Microsoft. It is no secret.</summary>
        public string ClientId => Get("clientId");
        public string Tenant => Get("tenant");
        public bool HasHoles => IsOn("holes");
        public bool HasNewer => IsOn("newer");
        public bool HasPublished => IsOn("published");
        public bool HasFailures => IsOn("failures");
        /// <summary>A failure on fewer PCs is no news.</summary>
        public int FewestPcs => int.TryParse(Get("pcs"), out int number) ? Math.Max(number, 1) : UsualPcs;

        private string Get(string key) => ((string)values[key] ?? "").Trim();
        private bool IsOn(string key) => Get(key) == "yes";

        /// <summary>What has to be entered first. Empty when nothing is missing.</summary>
        public string GetProblem()
        {
            string signIn = WorkAccount.GetProblem(ClientId, Tenant);
            if (signIn.Length > 0) { return signIn; }
            // Something, an @, and a name with a dot in it.
            string wrong = To.FirstOrDefault(address =>
                !Regex.IsMatch(address, @"^[^\s@<>""]+@[^\s@<>""]+\.[^\s@<>""]+\z"));
            return wrong != null ? "This is no email address: " + wrong
                : To.Count == 0 ? "Nobody is entered who gets the message."
                : To.Count > MostPeople ? "There are more than " + MostPeople + " addresses. Use a group or a channel."
                : "";
        }
    }
}
