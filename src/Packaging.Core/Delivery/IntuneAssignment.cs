using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Packaging.Delivery
{
    /// <summary>
    /// One group that gets the app or is left out, with the settings that Intune keeps for each group. Written as
    /// "Testers=only:Laptops,notify:restarts", so the settings go away with their group.
    /// </summary>
    public sealed class IntuneAssignment
    {
        public const string Exclude = "exclude";
        public const string TimeFormat = "yyyy-MM-dd HH:mm";
        public const int UsualGrace = 1440;
        public const int UsualCountdown = 15;
        public const int UsualSnooze = 240;
        private const int MostGrace = 20160;

        // Each setting, with what it accepts.
        private static readonly Dictionary<string, string> settings = new Dictionary<string, string>
        {
            ["only"] = "the name of a filter", ["except"] = "the name of a filter",
            ["notify"] = "all, restarts or none", ["priority"] = "background or foreground",
            ["start"] = "a time such as 2027-01-31 18:00", ["deadline"] = "a time such as 2027-01-31 18:00",
            ["time"] = "pc or utc", ["grace"] = "minutes from 1 to 20160", ["countdown"] = "minutes from 1 to 20160",
            ["snooze"] = "minutes from 0 to 20160", ["update"] = "yes or no"
        };
        // A comma only ends a setting when another one follows, because the name of a filter can have a comma.
        private static readonly Regex separator = new Regex(@",\s*(?=(?:" + string.Join("|", settings.Keys) + "):)",
            RegexOptions.IgnoreCase);

        private readonly Dictionary<string, string> values;

        private IntuneAssignment(string group, string text)
        {
            Group = group;
            IsExcluded = text.Equals(Exclude, StringComparison.OrdinalIgnoreCase);
            values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (IsExcluded || text.Length == 0) { return; }
            foreach (string part in separator.Split(text))
            {
                int colon = part.IndexOf(':');
                string key = colon < 0 ? "" : part.Substring(0, colon).Trim().ToLowerInvariant();
                string value = part.Substring(colon + 1).Trim();
                if (Problem.Length > 0) { continue; }
                Problem = GetPartProblem(key, value);
                values[key] = value;
            }
            if (Problem.Length == 0) { Problem = GetTimesProblem(); }
        }

        public string Group { get; }
        /// <summary>True for a group that is left out. It has no settings.</summary>
        public bool IsExcluded { get; }
        /// <summary>How to fix the settings, or an empty text.</summary>
        private string Problem { get; set; } = "";

        /// <summary>The setting as it was entered, or an empty text.</summary>
        public string this[string key] => values.TryGetValue(key, out string value) ? value : "";

        public DateTime? Start => ReadTime(this["start"]);
        public DateTime? Deadline => ReadTime(this["deadline"]);
        public bool IsUtc => this["time"].Equals("utc", StringComparison.OrdinalIgnoreCase);
        /// <summary>Minutes before a restart, or null when the PC can restart without a warning.</summary>
        public int? Grace => ReadNumber("grace");
        public int? Countdown => ReadNumber("countdown");
        public int? Snooze => ReadNumber("snooze");
        /// <summary>True when people who chose the older app get this one by themselves.</summary>
        public bool UpdatesReplaced => this["update"].Equals("yes", StringComparison.OrdinalIgnoreCase);

        /// <summary>Reads what was entered for one kind of assignment.</summary>
        public static IReadOnlyList<IntuneAssignment> Read(string value)
        {
            return DeliveryField.Split(value).Select(entry => new IntuneAssignment(entry.Key, entry.Value)).ToList();
        }

        /// <summary>Says how to fix the groups of one kind, or returns an empty text.</summary>
        internal static string GetProblem(string key, string value)
        {
            IReadOnlyList<IntuneAssignment> all = Read(value);
            string twice = all.GroupBy(one => one.Group, StringComparer.OrdinalIgnoreCase)
                .Where(same => same.Count() > 1).Select(same => same.Key).FirstOrDefault();
            if (twice != null) { return "The group " + twice + " is there twice."; }
            foreach (IntuneAssignment one in all)
            {
                string problem = one.GetProblem(key);
                if (problem.Length > 0) { return one.Group + ": " + problem; }
            }
            return "";
        }

        private string GetProblem(string key)
        {
            // Intune can only leave out real groups.
            if (IsExcluded && Regex.IsMatch(Group, "^All (users|devices)$", RegexOptions.IgnoreCase))
            {
                return "All users and All devices can't be left out.";
            }
            if (Problem.Length > 0) { return Problem; }
            bool isAvailable = key == "assignAvailable";
            if (isAvailable && Deadline != null)
            {
                return "An app that people install themselves has no deadline.";
            }
            return !isAvailable && UpdatesReplaced
                ? "Intune only updates an older app by itself for groups that the app is offered to." : "";
        }

        /// <summary>
        /// Says which setting of a group doesn't go with the rest of the answers, or returns an empty text.
        /// </summary>
        /// <param name="value">The groups of one kind.</param>
        /// <param name="getAnswer">Returns another answer.</param>
        public static string GetMismatch(string value, Func<string, string> getAnswer)
        {
            IReadOnlyList<IntuneAssignment> all = Read(value);
            string restart = getAnswer("restart");
            IntuneAssignment warned = all.FirstOrDefault(one => one.Grace != null);
            if (warned != null && restart != "codes" && restart != "force")
            {
                return warned.Group + ": Time before a restart only works when Restart is set to \"When the package's "
                    + "code asks for it\" or \"Always\".";
            }
            IntuneAssignment updating = all.FirstOrDefault(one => one.UpdatesReplaced);
            bool replaces = getAnswer("replaces").Trim().Length > 0 || getAnswer("replacesOlder") != "no";
            return updating == null || replaces ? "" : updating.Group + ": Updating the older app by itself only works "
                + "when this app replaces one.";
        }

        /// <summary>The same settings as they are written in an answer. Leaves out what Intune does anyway.</summary>
        public static string Write(string group, IEnumerable<KeyValuePair<string, string>> settings)
        {
            string text = string.Join(",", settings.Where(entry => entry.Value.Trim().Length > 0)
                .Select(entry => entry.Key + ":" + entry.Value.Trim()));
            return group.Trim() + (text.Length > 0 ? "=" + text : "");
        }

        private static string GetPartProblem(string key, string value)
        {
            if (!settings.ContainsKey(key))
            {
                return "Use nothing, exclude, or settings such as only:Laptops,notify:restarts behind the group. There "
                    + "are: " + string.Join(", ", settings.Keys) + ".";
            }
            return IsFine(key, value) ? "" : key + " takes " + settings[key] + ".";
        }

        private static bool IsFine(string key, string value)
        {
            switch (key)
            {
                case "only":
                case "except": return value.Length > 0;
                case "notify": return IsOneOf(value, "all", "restarts", "none");
                case "priority": return IsOneOf(value, "background", "foreground");
                case "time": return IsOneOf(value, "pc", "utc");
                case "update": return IsOneOf(value, "yes", "no");
                case "start":
                case "deadline": return ReadTime(value) != null;
                default:
                    return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int minutes)
                        && minutes >= (key == "snooze" ? 0 : 1) && minutes <= MostGrace;
            }
        }

        /// <summary>The checks that need more than one setting.</summary>
        private string GetTimesProblem()
        {
            if (this["only"].Length > 0 && this["except"].Length > 0)
            {
                return "Use only or except. Intune takes one filter for a group.";
            }
            if (Start != null && Deadline != null && Deadline <= Start)
            {
                return "The deadline must be later than the start.";
            }
            if (Grace == null)
            {
                return Countdown == null && Snooze == null ? "" : "countdown and snooze need grace, the minutes before "
                    + "the restart.";
            }
            return Countdown > Grace || Snooze > Grace
                ? "The countdown and the snooze can't be longer than the time before the restart." : "";
        }

        private static bool IsOneOf(string value, params string[] allowed)
        {
            return allowed.Contains(value, StringComparer.OrdinalIgnoreCase);
        }

        private int? ReadNumber(string key)
        {
            return int.TryParse(this[key], NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number
                : (int?)null;
        }

        private static DateTime? ReadTime(string value)
        {
            return DateTime.TryParseExact(value, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None,
                out DateTime time) ? time : (DateTime?)null;
        }
    }
}
