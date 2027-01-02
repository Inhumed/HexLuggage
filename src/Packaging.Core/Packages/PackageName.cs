using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Packaging.Packages
{
    /// <summary>The one name of a package: publisher, dot, product, such as Google.Chrome.</summary>
    public static class PackageName
    {
        // Letters, digits and hyphens in at least two parts. The wrapper uses the same rule.
        private const string Rule = @"^[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$";

        // What companies add to their name in their files.
        private const string CompanyWords =
            @"[,.]?\s+(inc|llc|ltd|limited|corp|corporation|gmbh|ag|co|company|foundation|project|software|systems"
            + @"|incorporated|b\.?v|s\.?a|plc|pty|team|technologies|contributors)\.?$";

        public static bool IsValid(string name) => Regex.IsMatch(name ?? "", Rule);

        /// <summary>'Sample Software, Inc.' becomes 'Sample'.</summary>
        internal static string ShortenPublisher(string publisher)
        {
            string company = publisher ?? "";
            string shorter;
            while ((shorter = Regex.Replace(company, CompanyWords, "", RegexOptions.IgnoreCase).Trim()) != company)
            {
                company = shorter;
            }
            // Some add their website, such as "Sample - www.example.com".
            return Regex.Replace(company, @"\s+-\s+(https?://)?www\.\S+$", "", RegexOptions.IgnoreCase);
        }

        /// <summary>Makes a name from what the installer says, or an empty text when that can't be done well.</summary>
        public static string Suggest(string publisher, string product)
        {
            string company = ShortenPublisher(publisher);
            if (company.Length == 0) { return ""; }

            string app = RemoveVersion(product);
            // An address in the publisher means a person wrote it, not a company. Then the product stands for both.
            if (company.Contains("@")) { company = app; }
            if (app.StartsWith(company + " ", StringComparison.OrdinalIgnoreCase))
            {
                app = app.Substring(company.Length);
            }
            string name = Join(company) + "." + Join(app);
            return IsValid(name) ? name : "";
        }

        /// <summary>'Sample App 1.2.3 (x64)' becomes 'Sample App'.</summary>
        public static string RemoveVersion(string product)
        {
            // First what is in brackets at the end, then a word for the platform, then a version with a dot in it.
            string text = (product ?? "").Trim();
            string[] endings =
            {
                @"\s*\([^()]*\)$", @"\s+(x64|x86|arm64|64-bit|32-bit)$", @"\s+-?\s*v?\d+(\.\d+)+\S*$"
            };
            string before;
            do
            {
                before = text;
                text = endings.Aggregate(text, (current, ending) =>
                    Regex.Replace(current, ending, "", RegexOptions.IgnoreCase));
            }
            while (text != before);
            return text;
        }

        private static string Join(string text)
        {
            string[] words = Regex.Split(text.Replace("+", "Plus"), "[^A-Za-z0-9-]+");
            return string.Concat(words.Where(word => word.Length > 0)
                .Select(word => char.ToUpperInvariant(word[0]) + word.Substring(1)));
        }
    }
}
