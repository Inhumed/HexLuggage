using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Installers;

namespace Packaging.Packages
{
    /// <summary>
    /// When a package may begin: how long it waits for a better moment, what the PC needs first, and when to try again.
    /// </summary>
    public sealed class StartConditions
    {
        /// <summary>The longest wait. With an hour for the install, Intune's limit of a day is reached.</summary>
        public const int MostWaitMinutes = 1380;
        /// <summary>What a person can be busy with, as the wrapper calls it.</summary>
        public const string Presentation = "Presentation";
        public const string Microphone = "Microphone";
        public const string Battery = "Battery";
        public static readonly IReadOnlyList<string> BusyChecks = new[] { Presentation, Microphone, Battery };

        private const int LeastSpaceMB = 500;

        /// <summary>Any program in the app's own folder counts as open, so nobody has to list their names.</summary>
        public bool WhenAppOpen { get; set; }
        /// <summary>Minutes to wait until nothing is open and nobody is busy. 0 gives up at once.</summary>
        public int WaitMinutes { get; set; }
        /// <summary>After the wait, install anyway. The installer may then close the app.</summary>
        public bool GoOnAfterWait { get; set; }
        /// <summary>Which of BusyChecks count.</summary>
        public IReadOnlyList<string> Busy { get; set; } = new string[0];
        /// <summary>Null means the suggested amount, and 0 means no check.</summary>
        public int? FreeSpaceMB { get; set; }
        /// <summary>Change nothing while Windows waits for a restart. Otherwise the log only warns.</summary>
        public bool StopForRestart { get; set; }
        /// <summary>For BMC's schedule: hours between two tries. 0 means one try.</summary>
        public int RetryHours { get; set; } = 4;
        /// <summary>For BMC's schedule: the days after which it stops trying.</summary>
        public int RetryDays { get; set; } = 7;

        /// <summary>What BMC's schedule needs, because a package can't start itself again.</summary>
        public string Schedule => RetryHours == 0 ? "Run it once"
            : "Run it while the execution fails, every " + Count(RetryHours, "hour") + ", with an end date "
                + Count(RetryDays, "day") + " after the start";

        /// <summary>
        /// Room for the files, for what the installer unpacks and for the app itself. A guess, so the packager can
        /// change it.
        /// </summary>
        public static int SuggestSpace(Source source)
        {
            long needed = source.GetSize() * 3 / (1024 * 1024);
            return (int)Math.Min(Math.Max((needed + 99) / 100 * 100, LeastSpaceMB), int.MaxValue);
        }

        /// <summary>Says how to fix the choices, or returns an empty text.</summary>
        public string GetProblem()
        {
            return new[]
            {
                GetWaitProblem(WaitMinutes), GetSpaceProblem(FreeSpaceMB ?? 0),
                GetRetryProblem(RetryHours, RetryDays, WaitMinutes),
                Busy.All(BusyChecks.Contains) ? "" : "Choose from " + string.Join(", ", BusyChecks) + "."
            }.FirstOrDefault(problem => problem.Length > 0) ?? "";
        }

        public static string GetWaitProblem(int minutes)
        {
            return minutes >= 0 && minutes <= MostWaitMinutes ? ""
                : "Enter the minutes to wait, from 0 to " + MostWaitMinutes + ".";
        }

        public static string GetSpaceProblem(int megabytes)
        {
            return megabytes >= 0 ? "" : "Enter the free space in MB, or 0 for no check.";
        }

        public static string GetRetryProblem(int hours, int days, int waitMinutes)
        {
            if (hours == 0) { return ""; }
            if (hours < 0 || hours > 24) { return "Enter the hours between two tries, from 1 to 24."; }
            if (days < 1 || days > 365) { return "Enter the days to keep trying, from 1 to 365."; }
            return hours * 60 > waitMinutes ? "" : "The package itself waits " + waitMinutes
                + " minutes, so leave more hours between two tries.";
        }

        /// <summary>Adds the choices to Package.json, and to the findings in plain words.</summary>
        /// <param name="settings">The contents of Package.json so far.</param>
        /// <param name="findings">How each choice was made.</param>
        /// <param name="source">The installer, for the suggested space.</param>
        /// <param name="names">The programs that must be closed.</param>
        /// <param name="appPattern">Finds the app in Windows' list. Empty when nobody asked for it.</param>
        /// <param name="isCopied">True for a program without an installer: its own folder always counts.</param>
        internal void AddTo(JObject settings, IDictionary<string, Finding> findings, Source source,
            IReadOnlyList<string> names, string appPattern, bool isCopied)
        {
            string problem = GetProblem();
            if (problem.Length > 0) { throw new PackageException("When the package may start: " + problem); }
            if (names.Count > 0) { settings["refuseWhenOpen"] = new JArray(names); }
            if (appPattern.Length > 0) { settings["refuseWhenAppOpen"] = appPattern; }
            string[] open = (appPattern.Length > 0 || isCopied ? new[] { "a program in the app's own folder" }
                : new string[0]).Concat(names).ToArray();
            bool waits = WaitMinutes > 0 && (open.Length > 0 || Busy.Count > 0);
            if (waits || Busy.Count > 0)
            {
                var wait = new JObject { ["minutes"] = WaitMinutes };
                if (waits && GoOnAfterWait) { wait["thenGoOn"] = true; }
                if (Busy.Count > 0) { wait["busy"] = new JArray(BusyChecks.Where(Busy.Contains)); }
                settings["wait"] = wait;
            }
            string before = waits ? "Waits up to " + Count(WaitMinutes, "minute") : "Changes nothing";
            string after = !waits ? "" : GoOnAfterWait ? ". Then it installs anyway" : ". Then it changes nothing";
            if (open.Length > 0)
            {
                findings["when open"] = Chosen(before + " while this runs: " + string.Join(", ", open) + after);
            }
            if (Busy.Count > 0)
            {
                findings["busy"] = Chosen(before + " "
                    + string.Join(" or ", BusyChecks.Where(Busy.Contains).Select(DescribeBusy)) + after);
            }
            AddChecks(settings, findings, source);
        }

        private void AddChecks(JObject settings, IDictionary<string, Finding> findings, Source source)
        {
            int space = FreeSpaceMB ?? SuggestSpace(source);
            var checks = new JObject { ["pendingRestart"] = StopForRestart ? "Stop" : "Warn" };
            if (space > 0) { checks["freeSpaceMB"] = space; }
            settings["checks"] = checks;
            string text = space == 0 ? "Not checked" : space + " MB";
            findings["free space"] = FreeSpaceMB.HasValue ? Chosen(text)
                : new Finding(text, Certainty.Suggested, "the size of the files");
            findings["pending restart"] = Chosen(StopForRestart ? "Changes nothing while Windows waits for a restart"
                : "Only a warning in the log");
        }

        private static string DescribeBusy(string check)
        {
            return check == Presentation ? "during a presentation or a full-screen program"
                : check == Microphone ? "while the microphone is in use" : "with a battery below 30% and no charger";
        }

        private static string Count(int number, string unit) => number + " " + unit + (number == 1 ? "" : "s");

        private static Finding Chosen(string value) => new Finding(value, Certainty.Recognized, "you");

        /// <summary>The part of Definition.json that only the deployment tool needs, not the package.</summary>
        internal JObject GetRetry() => new JObject { ["hours"] = RetryHours, ["days"] = RetryDays };

        /// <param name="settings">The contents of Package.json.</param>
        /// <param name="retry">What GetRetry returned. Null for a package from before it existed.</param>
        /// <param name="isSpaceChosen">False when the tool suggested the space, so it suggests it again.</param>
        internal static StartConditions Read(JObject settings, JToken retry, bool isSpaceChosen)
        {
            JToken wait = settings["wait"];
            JToken checks = settings["checks"];
            var conditions = new StartConditions
            {
                WhenAppOpen = settings["refuseWhenAppOpen"] != null,
                WaitMinutes = (int?)wait?["minutes"] ?? 0,
                GoOnAfterWait = (bool?)wait?["thenGoOn"] == true,
                Busy = (wait?["busy"] ?? new JArray()).Values<string>().ToArray(),
                // A package from before this check keeps working as it did.
                FreeSpaceMB = checks == null || isSpaceChosen ? (int?)checks?["freeSpaceMB"] ?? 0 : (int?)null,
                StopForRestart = (string)checks?["pendingRestart"] == "Stop"
            };
            conditions.RetryHours = (int?)retry?["hours"] ?? conditions.RetryHours;
            conditions.RetryDays = (int?)retry?["days"] ?? conditions.RetryDays;
            return conditions;
        }
    }
}
