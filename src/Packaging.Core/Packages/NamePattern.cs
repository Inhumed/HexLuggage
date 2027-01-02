using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Packaging.Packages
{
    /// <summary>Which names a pattern should find.</summary>
    public enum NameMatch
    {
        /// <summary>Only this name.</summary>
        Exact,
        /// <summary>This name, also with a version or something in brackets after it.</summary>
        AnyVersion,
        /// <summary>Every name that starts with these whole words.</summary>
        StartsWith
    }

    /// <summary>
    /// Writes and tries the regular expressions that find an app in Windows' list of installed apps, so a packager
    /// does not have to know them.
    /// </summary>
    public static class NamePattern
    {
        // Any number of: a dash, one of three words, a version or platform such as 1.2.3, v2 or x64, or something in
        // brackets.
        private const string VersionPart = @"( (-|version|release|arm64|[vx]?\d[\w.-]*|\([^()]*\)))*$";

        // A pattern that takes longer than this on one short name would also hold up the package.
        private static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(1);

        /// <param name="name">The app's name as Windows shows it. A version at the end is only kept for Exact.</param>
        /// <param name="match">Which names to find.</param>
        /// <returns>The pattern, or an empty text when there is no name.</returns>
        public static string Create(string name, NameMatch match)
        {
            string text = match == NameMatch.Exact ? (name ?? "").Trim() : PackageName.RemoveVersion(name);
            if (text.Length == 0) { return ""; }
            string start = "^" + Escape(text);
            switch (match)
            {
                case NameMatch.Exact: return start + "$";
                case NameMatch.AnyVersion: return start + VersionPart;
                default: return start + "( |$)";
            }
        }

        /// <summary>
        /// The pattern to start with for an app. Some installers leave out the maker's name that Windows then lists, such
        /// as "Microsoft Visual Studio Code" for "Visual Studio Code", so the pattern finds both. Only a version or
        /// something in brackets may follow. Otherwise "Git" would also find the other app "Git LFS".
        /// </summary>
        /// <param name="name">The app's name in the installer.</param>
        /// <param name="publisher">The app's maker in the installer, or an empty text.</param>
        public static string Suggest(string name, string publisher)
        {
            string pattern = Create(name, NameMatch.AnyVersion);
            string maker = FindMissingMaker(name, publisher);
            return maker.Length == 0 ? pattern : "^(" + Escape(maker) + " )?" + pattern.Substring(1);
        }

        /// <summary>
        /// What the tool suggested before. It also fits other apps that start with the same word, so this is only for
        /// recognizing it in packages that have it.
        /// </summary>
        internal static IEnumerable<string> ListEarlierSuggestions(string name, string publisher)
        {
            // Without Escape, because a double space stayed as it was.
            string Write(string text) => Regex.Escape(text).Replace(@"\ ", " ");
            string app = PackageName.RemoveVersion(name);
            if (app.Length == 0) { yield break; }
            yield return "^" + Write(app) + "( |$)";
            string maker = FindMissingMaker(name, publisher);
            if (maker.Length == 0) { yield break; }
            yield return "^(" + Write(app) + "( |$)|" + Write(maker + " " + app) + @"( [\d(]|$))";
        }

        /// <summary>The maker's name, when the app's name doesn't start with it. Otherwise an empty text.</summary>
        private static string FindMissingMaker(string name, string publisher)
        {
            string app = PackageName.RemoveVersion(name);
            string maker = PackageName.ShortenPublisher(publisher);
            bool isMissing = app.Length > 0 && maker.Length > 0 && !maker.Contains("@")
                && !app.StartsWith(maker, StringComparison.OrdinalIgnoreCase);
            return isMissing ? maker : "";
        }

        private static string Escape(string text)
        {
            // A space needs no backslash here, and the pattern is easier to read without it. Some installers have two
            // spaces in the name where Windows lists one.
            return Regex.Replace(Regex.Escape(text).Replace(@"\ ", " "), " {2,}", " +");
        }

        /// <summary>Says how to fix the pattern, or returns an empty text. The wrapper refuses the same ones.</summary>
        public static string GetProblem(string pattern)
        {
            try
            {
                bool matchesAll = new[] { "", "zq no such app 0 zq" }.Any(name => Finds(pattern, name));
                return matchesAll ? "This would match every app. Enter more of the name." : "";
            }
            catch (RegexMatchTimeoutException)
            {
                return "This pattern is too slow to use. Make it simpler.";
            }
            catch (ArgumentException)
            {
                return "This is not a valid regular expression. Put a \\ before ( ) [ ] + * ? and .";
            }
        }

        /// <summary>
        /// True when the pattern finds the name. Like the wrapper, it treats upper and lower case as the same.
        /// </summary>
        /// <exception cref="ArgumentException">The pattern is not a valid regular expression.</exception>
        /// <exception cref="RegexMatchTimeoutException">The pattern is too slow to use.</exception>
        public static bool Finds(string pattern, string name)
        {
            return Regex.IsMatch(name, pattern, RegexOptions.IgnoreCase, TimeLimit);
        }
    }
}
