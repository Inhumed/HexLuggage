using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Packaging.Installers
{
    /// <summary>One argument that an installer accepts, or may accept.</summary>
    public sealed class ArgumentEntry
    {
        public ArgumentEntry(string text, string meaning, string source, bool isCertain)
        {
            Text = text;
            Meaning = meaning;
            Source = source;
            IsCertain = isCertain;
        }

        public string Text { get; }
        public string Meaning { get; }
        /// <summary>Where it was found, as a heading for the list.</summary>
        public string Source { get; }
        public bool IsCertain { get; }
    }

    /// <summary>Lists the arguments an installer accepts, without running it.</summary>
    public static class ArgumentFinder
    {
        private const string Standard = "Standard for this kind of installer";
        private const string InText = "Text inside the EXE";
        private const string FromMaker = "Made by the app's maker. Change one only if the maker's instructions say so";
        private const string AlreadySet = "Already set in the MSI. You don't need to enter these";

        public static IReadOnlyList<ArgumentEntry> Find(InstallerInfo info)
        {
            if (info.Kind == InstallerKind.Msi) { return FindInMsi(info.Path); }
            var entries = new List<ArgumentEntry>(GetStandard(info.Kind));
            using (ProgramFile program = ProgramFile.TryOpen(info.Path))
            {
                if (program == null) { return entries; }
                entries.AddRange(FindInText(program.GetProgramPart())
                    .Where(text => !entries.Any(
                        entry => entry.Text.StartsWith(text, StringComparison.OrdinalIgnoreCase)))
                    .Select(text => new ArgumentEntry(text, "", InText, isCertain: false)));
            }
            return entries;
        }

        private static IReadOnlyList<ArgumentEntry> FindInMsi(string path)
        {
            using (MsiFile msi = MsiFile.Open(path))
            {
                // Only a name in capitals can be set from outside.
                List<ArgumentEntry> entries = msi.GetProperties()
                    .Where(pair => Regex.IsMatch(pair.Key, "^[A-Z_][A-Z0-9_.]*$"))
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => new ArgumentEntry(pair.Key + "=" + pair.Value,
                        MsiPropertyGuide.GetMeaning(pair.Key),
                        MsiPropertyGuide.IsStandard(pair.Key) ? AlreadySet : FromMaker, isCertain: true)).ToList();
                List<string> parts = msi.Query("Feature", "Feature").Select(row => row[0]).ToList();
                if (parts.Count > 1)
                {
                    entries.Add(new ArgumentEntry("ADDLOCAL=" + string.Join(",", parts),
                        "the app's parts; to install only some, enter this with just those names", FromMaker,
                        isCertain: true));
                }
                // What a packager may want to change comes first.
                return entries.OrderBy(entry => entry.Source == AlreadySet).ToList();
            }
        }

        private static IEnumerable<ArgumentEntry> GetStandard(InstallerKind kind)
        {
            ArgumentEntry Entry(string text, string meaning) => new ArgumentEntry(text, meaning, Standard, true);
            switch (kind)
            {
                case InstallerKind.WixBundle:
                    return new[]
                    {
                        Entry("/quiet", "no window"), Entry("/norestart", "never restarts the PC"),
                        Entry("/log <file>", "writes a log"), Entry("/uninstall", "removes the app"),
                        Entry("/repair", "repairs the app")
                    };
                case InstallerKind.InnoSetup:
                    return new[]
                    {
                        Entry("/VERYSILENT", "no window"), Entry("/SUPPRESSMSGBOXES", "no questions"),
                        Entry("/NORESTART", "never restarts the PC"), Entry("/SP-", "no question at the start"),
                        Entry("/DIR=\"<folder>\"", "install folder"), Entry("/LOG=\"<file>\"", "writes a log"),
                        Entry("/TASKS=\"<names>\"", "extra tasks, such as a desktop icon"),
                        Entry("/MERGETASKS=\"!<name>\"", "turns one task off"),
                        Entry("/COMPONENTS=\"<names>\"", "parts to install"), Entry("/LANG=<name>", "language"),
                        Entry("/ALLUSERS", "for every user, when the installer supports it"),
                        Entry("/LOADINF=\"<file>\"", "answers from a file")
                    };
                case InstallerKind.Nsis:
                    return new[]
                    {
                        Entry("/S", "no window"), Entry("/D=<folder>", "install folder; last, without quotes"),
                        Entry("/NCRC", "skips the check of the file")
                    };
                default:
                    return Enumerable.Empty<ArgumentEntry>();
            }
        }

        /// <summary>Finds words such as /silent. They are only possible arguments, never proven ones.</summary>
        internal static IReadOnlyList<string> FindInText(byte[] data)
        {
            // A slash or one or two dashes, then a word, with nothing else around it.
            const string word = @"(?<=\0)(?:/|--?)[A-Za-z][A-Za-z-]{2,24}=?(?=\0)";
            string plain = Encoding.ASCII.GetString(data);
            var found = Regex.Matches(plain, word).Cast<Match>().Select(match => match.Value);
            foreach (int start in new[] { 0, 1 })
            {
                string wide = Encoding.Unicode.GetString(data, start, (data.Length - start) & ~1);
                found = found.Concat(Regex.Matches(wide, word).Cast<Match>().Select(match => match.Value));
            }
            return found.Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(text => text, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
