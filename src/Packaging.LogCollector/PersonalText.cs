using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Packaging.LogCollector
{
    /// <summary>
    /// Cleans a text once more, before it goes into the file for an AI assistant. The script on the PC has already
    /// replaced the names that only that PC knows.
    /// </summary>
    internal sealed class PersonalText
    {
        private const string Number = @"(?:25[0-5]|2[0-4]\d|1?\d?\d)";

        private static readonly KeyValuePair<Regex, string>[] Rules =
        {
            // The folder of a user, up to the next backslash or the end of a word
            Make(@"(\\(?:Users|Documents and Settings)\\)(?!Public\b|Default\b|\(user\))(?:[^\\/:*?""<>|]+(?=\\)"
                + @"|[^\\/:*?""<>|\s]+)", "$1(user)"),
            // \\server\share, but not \\?\ which Windows uses for its own paths
            Make(@"(?<![\w\\])\\\\(?![?.]\\|\(server\))[^\\\s""]+\\[^\\\s""]+", @"\\(server)\(share)"),
            Make(@"(?<=\b(?:https?|ftp)://)(?!\(server\))[^/\s""]+", "(server)"),
            Make(@"[\w.+-]+@[\w-]+(?:\.[\w-]+)+", "(email)"),
            Make(@"\bS-1-(?:5-21|12-1)(?:-\d+)+", "(account number)"),
            Make(@"(?<![\w:-])[0-9a-f]{2}(?:[:-][0-9a-f]{2}){5}(?![\w:-])", "(network address)"),
            Make(@"(?<=\b(?:ip|address|host|server)\b[^\d]{0,12})(?:" + Number + @"\.){3}" + Number + @"\b",
                "(network address)")
        };

        // What can still be a name or an address. A person decides. Our own words in brackets are left out.
        private static readonly Regex Doubtful = new Regex(@"(?<![\w.\\(])(?:"
            // Four numbers can be a version or an address.
            + @"(?:" + Number + @"\.){3}" + Number + @"(?![\w.])"
            // DOMAIN\user
            + @"|(?!NT AUTHORITY)[A-Z][A-Z0-9-]{1,14}\\[\w.$-]+"
            // Names of PCs often look like this: ABC-12345 or LAPTOP01
            + @"|[A-Z]{2,}[A-Z0-9]*-[A-Z0-9-]*\d[A-Z0-9-]*|[A-Z]{3,}\d{2,}\b"
            // john.sample
            + @"|[a-z]{2,}\.(?!exe\b|msi\b|dll\b|log\b|json\b|ini\b|cab\b|xml\b|ps1\b|com\b|lnk\b|msp\b)[a-z]{3,}\b)");

        private readonly Dictionary<string, string> pcs = new Dictionary<string, string>(
            StringComparer.OrdinalIgnoreCase);
        private readonly Regex names;
        private readonly HashSet<string> fine;

        /// <param name="pcNames">Every PC in the shared folder, in any order. They get a number each.</param>
        /// <param name="knownWords">Names of packages, which look like names of people to the last check.</param>
        /// <param name="random">Mixes the PCs, so that a number says nothing about a name.</param>
        public PersonalText(IEnumerable<string> pcNames, IEnumerable<string> knownWords, Random random)
        {
            foreach (string pc in pcNames.OrderBy(pc => random.Next())) { pcs[pc] = "PC " + (pcs.Count + 1); }
            fine = new HashSet<string>(knownWords, StringComparer.OrdinalIgnoreCase);
            string all = string.Join("|", pcs.Keys.OrderByDescending(pc => pc.Length).Select(Regex.Escape));
            names = new Regex(all.Length == 0 ? "(?!)" : @"(?<![\p{L}\p{N}])(?:" + all + @")(?![\p{L}\p{N}])",
                RegexOptions.IgnoreCase);
        }

        private static KeyValuePair<Regex, string> Make(string pattern, string text)
        {
            return new KeyValuePair<Regex, string>(new Regex(pattern, RegexOptions.IgnoreCase), text);
        }

        /// <summary>The number of a PC in this file, such as PC 3.</summary>
        public string GetPc(string name) => pcs[name];

        public string Clean(string text)
        {
            foreach (KeyValuePair<Regex, string> rule in Rules) { text = rule.Key.Replace(text, rule.Value); }
            return names.Replace(text, match => pcs[match.Value]);
        }

        /// <summary>What still looks like a name or an address.</summary>
        public IReadOnlyList<string> FindDoubtful(string text)
        {
            return Doubtful.Matches(text).Cast<Match>().Select(match => match.Value).Where(value =>
                !fine.Contains(value)).Distinct().OrderBy(value => value, StringComparer.Ordinal).ToList();
        }
    }
}
