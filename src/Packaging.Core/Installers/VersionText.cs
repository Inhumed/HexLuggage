using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Packaging.Installers
{
    /// <summary>Reads versions the same way as the wrapper: up to four numbers, and 1.2 equals 1.2.0.0.</summary>
    public static class VersionText
    {
        /// <summary>Returns the version, or null when the text holds no number.</summary>
        public static Version Parse(string text)
        {
            string numbers = Clean(text);
            if (numbers.Length == 0) { return null; }
            string[] parts = numbers.Split('.').Concat(new[] { "0", "0", "0" }).Take(4).ToArray();
            return Version.TryParse(string.Join(".", parts), out Version version) ? version : null;
        }

        /// <summary>Keeps only the numbers and dots at the start: 'v1.2 (build 3)' becomes 1.2.</summary>
        public static string Clean(string text)
        {
            // Up to four numbers with dots between them, after any leading words such as 'v'.
            Match match = Regex.Match(text ?? "", @"^\D*(\d+(?:\.\d+){0,3})");
            return match.Success ? match.Groups[1].Value : "";
        }

        /// <summary>
        /// Picks the version that Windows is most likely to list, from the two that a program file has. That is the
        /// product version: the file version often has a build number that Windows doesn't list.
        /// </summary>
        public static string Choose(string productVersion, string fileVersion)
        {
            string product = Clean(WithDots(productVersion));
            string file = Clean(WithDots(fileVersion));
            if (product.Length == 0) { return file; }
            // Windows lists 8.7.1 where the file version is filled up to 8.7.1.0.
            string[] fileParts = Regex.Replace(file, @"(\.0)+$", "").Split('.');
            return LeavesOutDots(product.Split('.'), fileParts) ? string.Join(".", fileParts) : product;
        }

        /// <summary>Some program files say 3,7,1,0 or 3, 7, 1, 0.</summary>
        private static string WithDots(string text)
        {
            // Up to four numbers with commas between them, and nothing else.
            bool usesCommas = Regex.IsMatch(text ?? "", @"^\s*\d+(?:\s*,\s*\d+){1,3}\s*$");
            return usesCommas ? Regex.Replace(text, @"\s*,\s*", ".") : text;
        }

        /// <summary>Notepad++ 8.9.9.1 has 8.991 as its product version, but Windows lists 8.9.9.1.</summary>
        private static bool LeavesOutDots(string[] productParts, string[] fileParts)
        {
            return productParts.Length > 1 && fileParts.Length > productParts.Length
                && productParts[0] == fileParts[0] && string.Concat(productParts) == string.Concat(fileParts);
        }
    }
}
