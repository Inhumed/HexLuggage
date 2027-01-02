using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Packaging.CveLookup
{
    /// <summary>
    /// Some versions of a product, as a list of security holes names them. Makers write them in many ways, so one that
    /// can't be read for certain is unclear. It is never guessed.
    /// </summary>
    internal sealed class VersionRange
    {
        // Up to four numbers, perhaps after a "v" and before something like "(x64)".
        private const string Number = @"v?(\d+(?:\.\d+){0,3})(?:\s*\([^)]*\))?";

        private static readonly Regex Exact = new Regex("^" + Number + "$", RegexOptions.IgnoreCase);
        private static readonly Regex Compared = new Regex("^(<=|<|>=|>|=)\\s*(" + Number + ")$",
            RegexOptions.IgnoreCase);
        private static readonly Regex Before = new Regex("^(?:prior to|before)\\s+(" + Number + ")$",
            RegexOptions.IgnoreCase);
        private static readonly Regex AndEarlier = new Regex("^(" + Number
            + ")\\s+(?:and|or)\\s+(?:earlier|prior|below|older)(?:\\s+versions?)?$", RegexOptions.IgnoreCase);
        // 2.2.* or 2.2.x
        private static readonly Regex Family = new Regex(@"^v?(\d+(?:\.\d+){0,2})\.[*x]$", RegexOptions.IgnoreCase);

        private static readonly string[] Nothing = { "", "0", "*", "-", "n/a", "unspecified" };

        private Version from, to;
        private bool isFromIncluded = true, isToIncluded;
        private string toText = "";

        private VersionRange() { }

        /// <summary>The text didn't say for certain which versions it means.</summary>
        public bool IsUnclear { get; private set; }

        /// <summary>The first version after the range, when the range says so.</summary>
        public string FixedIn => to != null && !isToIncluded ? toText : "";

        public static VersionRange Unclear { get; } = new VersionRange { IsUnclear = true };

        /// <summary>A version with nothing around it. Null for anything else.</summary>
        public static Version ReadVersion(string text)
        {
            Match match = Exact.Match((text ?? "").Trim());
            if (!match.Success) { return null; }
            // Adobe writes 2018.011.20058 in some places and 18.011.20058 in others.
            string number = Regex.Replace(match.Groups[1].Value, @"^20(\d\d)(?=\.\d{3}\.\d{5}$)", "$1");
            string[] parts = number.Split('.').Concat(new[] { "0", "0", "0" }).Take(4).ToArray();
            return Version.TryParse(string.Join(".", parts), out Version version) ? version : null;
        }

        /// <summary>Reads two ends. An end without a number, such as "unspecified", is open.</summary>
        public static VersionRange Between(string from, bool isFromIncluded, string to, bool isToIncluded)
        {
            var range = new VersionRange { isFromIncluded = isFromIncluded, isToIncluded = isToIncluded };
            if (!Nothing.Contains((from ?? "").Trim().ToLowerInvariant()))
            {
                range.from = ReadVersion(from);
                if (range.from == null) { return Unclear; }
            }
            if (string.IsNullOrWhiteSpace(to) || to == "*") { return range; }
            Match family = Family.Match(to.Trim());
            if (family.Success)
            {
                range.to = GetNext(family.Groups[1].Value);
                range.isToIncluded = false;
            }
            else { range.to = ReadVersion(to); }
            if (range.to == null) { return Unclear; }
            range.toText = family.Success ? range.to.ToString() : Clean(to);
            return range;
        }

        public static VersionRange Only(string version) => Between(version, true, version, true);

        /// <summary>Reads what a maker wrote as one text. Several versions in it give several ranges.</summary>
        public static IReadOnlyList<VersionRange> ReadText(string text)
        {
            // Some texts hold spaces that only look like one.
            text = Regex.Replace(text ?? "", @"[\s\u00a0\u202f]+", " ").Trim();
            string[] parts = text.Split(',').Select(part => part.Trim()).Where(part => part.Length > 0).ToArray();
            if (parts.Length == 2 && parts[0].StartsWith(">", StringComparison.Ordinal)
                && parts[1].StartsWith("<", StringComparison.Ordinal))
            {
                Match low = Compared.Match(parts[0]), high = Compared.Match(parts[1]);
                return new[] { !low.Success || !high.Success ? Unclear : Between(low.Groups[2].Value,
                    low.Groups[1].Value == ">=", high.Groups[2].Value, high.Groups[1].Value == "<=") };
            }
            if (parts.Length > 1 && parts.All(part => Exact.IsMatch(part))) { return parts.Select(Only).ToList(); }
            return new[] { ReadOne(text) };
        }

        private static VersionRange ReadOne(string text)
        {
            if (Exact.IsMatch(text)) { return Only(text); }
            Match found = Compared.Match(text);
            if (found.Success)
            {
                string version = found.Groups[2].Value;
                switch (found.Groups[1].Value)
                {
                    case "<": return Between("", true, version, false);
                    case "<=": return Between("", true, version, true);
                    case ">": return Between(version, false, "", false);
                    case ">=": return Between(version, true, "", false);
                    default: return Only(version);
                }
            }
            found = Before.Match(text);
            if (found.Success) { return Between("", true, found.Groups[1].Value, false); }
            found = AndEarlier.Match(text);
            if (found.Success) { return Between("", true, found.Groups[1].Value, true); }
            found = Family.Match(text);
            return found.Success ? Between(found.Groups[1].Value, true, text, false) : Unclear;
        }

        /// <summary>Says whether a version is in the range. Null when that can't be said.</summary>
        public bool? Holds(Version version)
        {
            if (IsUnclear || IsOtherStyle(from, version) || IsOtherStyle(to, version)) { return null; }
            bool isAfterStart = from == null || version > from || isFromIncluded && version == from;
            bool isBeforeEnd = to == null || version < to || isToIncluded && version == to;
            return isAfterStart && isBeforeEnd;
        }

        public bool StartsAfter(Version version) => from != null && version < from;

        /// <summary>The start of the range, for when that is the first version without the fault.</summary>
        public string Start => from == null ? "" : Regex.Replace(from.ToString(), @"(\.0)+$", "");

        /// <summary>A name such as 2019 and a version such as 16.0 can't be compared.</summary>
        private static bool IsOtherStyle(Version end, Version version)
        {
            bool IsYear(Version number) => number.Major >= 1990 && number.Major < 2100;
            // Nothing that matters here has a version below 1, and 0 often only means "the first one".
            return end != null && end.Major > 0 && IsYear(end) != IsYear(version);
        }

        private static string Clean(string text) => Exact.Match(text.Trim()).Groups[1].Value;

        private static Version GetNext(string family)
        {
            int[] numbers = family.Split('.').Select(int.Parse).Concat(new[] { 0, 0, 0 }).ToArray();
            numbers[family.Count(sign => sign == '.')]++;
            return new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
        }
    }
}
