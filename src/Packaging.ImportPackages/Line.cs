using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Packaging.ImportPackages
{
    /// <summary>What happened to one value of the older package.</summary>
    internal enum Fate
    {
        /// <summary>The new package has the same choice.</summary>
        Taken,
        /// <summary>The new package has it, but it may not mean the same.</summary>
        Look,
        /// <summary>The new package doesn't have it. Somebody has to do it by hand, or go without.</summary>
        Left,
        /// <summary>A new package works it out again, or has its own.</summary>
        NotNeeded
    }

    /// <summary>One value of the older package, and what happened to it.</summary>
    internal sealed class Line
    {
        private const int LongestCell = 500;
        private const int LongestDetail = 4000;
        private const string Hidden = "$1(hidden)";

        // What SecretText doesn't look for, because a log never has them: PIDKEY=..., -SerialNumber ...
        private static readonly Regex Key = new Regex(@"(\w*(?:pidkey|product[_-]?key|password|passwd|pwd"
            + @"|(?:serial|licen[sc]e|activation)[_-]?(?:key|number|code|no))\w*""?(?:\s*[=:]\s*|(?<=[-/]\w*)\s+))"
            + @"(?:""[^""]*""|'[^']*'|[^\s;,""']+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Five groups of five, as many product keys look.
        private static readonly Regex FiveGroups = new Regex(@"()\b[A-Z0-9]{5}(?:-[A-Z0-9]{5}){4}\b");

        private static readonly Dictionary<Fate, string> Texts = new Dictionary<Fate, string>
        {
            [Fate.Taken] = "Taken over", [Fate.Look] = "Look at it", [Fate.Left] = "Not taken over",
            [Fate.NotNeeded] = "Not needed"
        };

        public Line(Fate fate, string title, string value, string note, string path, string detail = "")
        {
            Fate = fate;
            Title = title;
            Value = Hide(value);
            Note = note;
            Path = path;
            Detail = Hide(detail);
        }

        public Fate Fate { get; }
        public string Title { get; }
        public string Value { get; }
        public string Note { get; }
        /// <summary>Its name in the older file.</summary>
        public string Path { get; }
        public string Detail { get; }

        /// <summary>The text without what looks like a password or a product key.</summary>
        public static string Hide(string text)
        {
            return FiveGroups.Replace(Key.Replace(SecretText.Hide(text), Hidden), Hidden);
        }

        public static bool HasSecret(string text) => Hide(text) != text;

        public static string GetText(Fate fate) => Texts[fate];
        public static string GetTag(Fate fate) => fate.ToString().ToLowerInvariant();

        public JObject ToRow()
        {
            string detail = Title + "\n" + Value + (Note.Length > 0 ? "\n\n" + Note : "")
                + (Detail.Length > 0 ? "\n\n" + Detail : "");
            return new JObject
            {
                ["cells"] = new JObject
                {
                    ["result"] = GetText(Fate), ["title"] = Title, ["value"] = Cut(Value, LongestCell),
                    ["note"] = Cut(Note, LongestCell), ["path"] = Cut(Path, LongestCell)
                },
                ["state"] = Fate == Fate.Taken ? "success" : Fate == Fate.NotNeeded ? "info" : "warning",
                ["tags"] = new JArray(GetTag(Fate)), ["detail"] = Cut(detail, LongestDetail)
            };
        }

        internal static string Cut(string text, int longest)
        {
            return text.Length <= longest ? text : text.Substring(0, longest - 3) + "...";
        }
    }
}
