using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Packages;

namespace Packaging.Delivery
{
    /// <summary>Writes the groups of an app and their settings with the names of Microsoft Graph.</summary>
    internal sealed class IntuneAssignments
    {
        // Graph ends its times with Z. useLocalTime says whether the PC reads them as its own time.
        private const string GraphTime = "yyyy-MM-ddTHH:mm:ssZ";

        private static readonly Dictionary<string, string> intents = new Dictionary<string, string>
        {
            ["assignRequired"] = "required", ["assignAvailable"] = "available", ["assignUninstall"] = "uninstall"
        };

        private readonly DeliveryAnswers answers;
        private readonly List<string> warnings;

        public IntuneAssignments(DeliveryAnswers answers, List<string> warnings)
        {
            this.answers = answers;
            this.warnings = warnings;
        }

        public JArray Create()
        {
            var list = new JArray();
            foreach (KeyValuePair<string, string> intent in intents)
            {
                string problem = IntuneAssignment.GetMismatch(answers[intent.Key], key => answers[key]);
                if (problem.Length > 0) { throw new PackageException(intent.Key + ": " + problem); }
                foreach (IntuneAssignment one in IntuneAssignment.Read(answers[intent.Key]))
                {
                    WarnAboutThePast(one);
                    list.Add(new JObject
                    {
                        ["intent"] = intent.Value, ["group"] = one.Group, ["isExcluded"] = one.IsExcluded,
                        ["filter"] = GetFilter(one), ["settings"] = one.IsExcluded ? null : GetSettings(one)
                    });
                }
            }
            return list;
        }

        /// <summary>The next version keeps the answers, so these times can be those of an earlier one.</summary>
        private void WarnAboutThePast(IntuneAssignment one)
        {
            DateTime? last = one.Deadline ?? one.Start;
            DateTime now = one.IsUtc ? DateTime.UtcNow : DateTime.Now;
            if (last == null || last > now) { return; }
            warnings.Add("The time for " + one.Group + " has passed: " + last.Value.ToString(
                IntuneAssignment.TimeFormat, CultureInfo.InvariantCulture) + ". Intune won't wait for it. Was it meant "
                + "for an earlier version?");
        }

        private static JObject GetFilter(IntuneAssignment one)
        {
            string type = one["only"].Length > 0 ? "include" : one["except"].Length > 0 ? "exclude" : "";
            return type.Length == 0 ? null : new JObject
            {
                ["name"] = type == "include" ? one["only"] : one["except"], ["type"] = type
            };
        }

        private static JObject GetSettings(IntuneAssignment one)
        {
            string notify = one["notify"].ToLowerInvariant();
            bool isForeground = one["priority"].Equals("foreground", StringComparison.OrdinalIgnoreCase);
            return new JObject
            {
                ["notifications"] = notify == "none" ? "hideAll" : notify == "restarts" ? "showReboot" : "showAll",
                ["deliveryOptimizationPriority"] = isForeground ? "foreground" : "notConfigured",
                ["installTimeSettings"] = one.Start == null && one.Deadline == null ? null : new JObject
                {
                    ["useLocalTime"] = !one.IsUtc, ["startDateTime"] = Format(one.Start),
                    ["deadlineDateTime"] = Format(one.Deadline)
                },
                ["restartSettings"] = one.Grace == null ? null : new JObject
                {
                    ["gracePeriodInMinutes"] = one.Grace,
                    ["countdownDisplayBeforeRestartInMinutes"] = one.Countdown
                        ?? Math.Min(IntuneAssignment.UsualCountdown, one.Grace.Value),
                    ["restartNotificationSnoozeDurationInMinutes"] = GetSnooze(one)
                },
                // Graph has two names for it, one in each of its versions.
                ["autoUpdateSupersededApps"] = one.UpdatesReplaced
            };
        }

        /// <summary>Null when people can't put the restart off.</summary>
        private static int? GetSnooze(IntuneAssignment one)
        {
            int minutes = one.Snooze ?? Math.Min(IntuneAssignment.UsualSnooze, one.Grace.Value);
            return minutes == 0 ? (int?)null : minutes;
        }

        private static string Format(DateTime? time)
        {
            return time?.ToString(GraphTime, CultureInfo.InvariantCulture);
        }
    }
}
