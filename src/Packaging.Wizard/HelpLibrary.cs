using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Packaging.Wizard
{
    /// <summary>One page of the help, such as an exit code or how to publish. Public, because WPF reads it.</summary>
    public sealed class HelpTopic
    {
        internal HelpTopic(string group, string title, IReadOnlyList<string> lines)
        {
            Group = group;
            Title = title;
            Lines = lines;
        }

        /// <summary>The kind of page, such as Exit codes.</summary>
        public string Group { get; }
        public string Title { get; }
        /// <summary>The paragraphs, with ** around bold text and ` around code.</summary>
        internal IReadOnlyList<string> Lines { get; }

        /// <summary>What the list shows, and what a screen reader says.</summary>
        public override string ToString() => Title;
    }

    /// <summary>
    /// The help in the window. It is read from the documents in docs, which travel inside the program, so there is one
    /// text for both.
    /// </summary>
    internal static class HelpLibrary
    {
        public const string HowTo = "How to";
        public const string Messages = "Messages and fixes";
        public const string ExitCodes = "Exit codes";
        public const string Glossary = "Glossary";

        /// <summary>Stands for the part of a message that is different each time.</summary>
        private const string AnyText = "\u2026";

        private static readonly Lazy<IReadOnlyList<HelpTopic>> All = new Lazy<IReadOnlyList<HelpTopic>>(() =>
            ReadSections("wizard.md").Concat(ReadRows("messages.md", Messages, ""))
                .Concat(ReadRows("exit-codes.md", ExitCodes, ": ")).Concat(ReadRows("glossary.md", Glossary, ""))
                .ToList());

        public static IReadOnlyList<string> Groups => new[] { HowTo, Messages, ExitCodes, Glossary };

        /// <summary>The pages with all of the words. Pages with them in the title come first.</summary>
        /// <param name="text">Words, or an empty text for every page.</param>
        /// <param name="group">One of the groups, or an empty text for all.</param>
        public static IReadOnlyList<HelpTopic> Search(string text, string group)
        {
            string[] words = text.Split(new char[0], StringSplitOptions.RemoveEmptyEntries);
            return All.Value.Where(topic => (group.Length == 0 || topic.Group == group)
                && HasAll(topic.Title + " " + string.Join(" ", topic.Lines), words))
                .OrderByDescending(topic => HasAll(topic.Title, words)).ToList();
        }

        public static HelpTopic FindPage(string title)
        {
            return All.Value.FirstOrDefault(topic => topic.Group == HowTo && topic.Title == title);
        }

        /// <summary>The page about a message that is on the screen, or null.</summary>
        public static HelpTopic FindMessage(string message)
        {
            // The longest one, because a short one can be part of it.
            return All.Value.Where(topic => topic.Group == Messages && Regex.IsMatch(message, string.Join(".*",
                topic.Title.Split(new[] { AnyText }, StringSplitOptions.None).Select(Regex.Escape)),
                RegexOptions.Singleline)).OrderByDescending(topic => topic.Title.Length).FirstOrDefault();
        }

        private static bool HasAll(string text, IEnumerable<string> words)
        {
            return words.All(word => text.IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0);
        }

        private static IEnumerable<string> ReadLines(string file)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Help." + file))
            using (var reader = new StreamReader(stream))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    // A link has nothing to open here, so only its text stays.
                    yield return Regex.Replace(line, @"\[([^\]]+)\]\([^)]+\)", "$1").TrimEnd();
                }
            }
        }

        /// <summary>One page for each heading.</summary>
        private static IEnumerable<HelpTopic> ReadSections(string file)
        {
            string title = null;
            var lines = new List<string>();
            foreach (string line in ReadLines(file).Concat(new[] { "## " }))
            {
                if (!line.StartsWith("## ", StringComparison.Ordinal))
                {
                    AddLine(lines, line);
                    continue;
                }
                if (title != null) { yield return new HelpTopic(HowTo, title, lines); }
                title = line.Substring(3);
                lines = new List<string>();
            }
        }

        /// <summary>Joins the lines of a paragraph, because the documents break them at a fixed width.</summary>
        private static void AddLine(List<string> lines, string line)
        {
            if (line.StartsWith("|---", StringComparison.Ordinal)) { return; }
            string text = line.StartsWith("|", StringComparison.Ordinal) ? string.Join(": ", GetCells(line)) : line;
            bool startsNew = lines.Count == 0 || lines.Last().Length == 0 || text.Length == 0
                || text != line || Regex.IsMatch(line, @"^\s*([-*]|\d+\.) ");
            if (startsNew) { lines.Add(text); }
            else { lines[lines.Count - 1] += " " + text.Trim(); }
        }

        /// <summary>One page for each row of a table.</summary>
        /// <param name="file">The document.</param>
        /// <param name="group">The group of the pages.</param>
        /// <param name="joinTitle">What joins the first two cells to a title. Empty to use only the first.</param>
        private static IEnumerable<HelpTopic> ReadRows(string file, string group, string joinTitle)
        {
            bool isHeader = true;
            foreach (string line in ReadLines(file))
            {
                if (!line.StartsWith("|", StringComparison.Ordinal))
                {
                    isHeader = true;
                    continue;
                }
                string[] cells = GetCells(line);
                if (isHeader || line.StartsWith("|---", StringComparison.Ordinal))
                {
                    isHeader = false;
                    continue;
                }
                bool joins = joinTitle.Length > 0;
                yield return new HelpTopic(group, joins ? cells[0] + joinTitle + cells[1] : cells[0],
                    cells.Skip(joins ? 2 : 1).ToArray());
            }
        }

        private static string[] GetCells(string line)
        {
            return line.Trim('|').Split('|').Select(cell => cell.Trim()).ToArray();
        }
    }
}
