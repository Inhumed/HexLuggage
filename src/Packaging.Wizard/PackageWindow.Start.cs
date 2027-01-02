using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using Packaging.Installers;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>When the package may begin: the tabs Open app and repair, and Limits and checks.</summary>
    internal sealed partial class PackageWindow
    {
        /// <summary>The wait for a new package.</summary>
        private const int UsualWait = 60;

        private static readonly Dictionary<string, string> BusyBoxes = new Dictionary<string, string>
        {
            ["PresentationCheck"] = StartConditions.Presentation, ["MicrophoneCheck"] = StartConditions.Microphone,
            ["BatteryCheck"] = StartConditions.Battery
        };

        private void ShowStart(StartConditions start)
        {
            Find<CheckBox>("OpenAppCheck").IsChecked = start.WhenAppOpen;
            SetText("Wait", start.WaitMinutes.ToString());
            Find<CheckBox>("GoOnCheck").IsChecked = start.GoOnAfterWait;
            foreach (KeyValuePair<string, string> box in BusyBoxes)
            {
                Find<CheckBox>(box.Key).IsChecked = start.Busy.Contains(box.Value);
            }
            var usual = new StartConditions();
            bool triesAgain = start.RetryHours > 0;
            Find<CheckBox>("TryAgainCheck").IsChecked = triesAgain;
            SetText("RetryHours", (triesAgain ? start.RetryHours : usual.RetryHours).ToString());
            SetText("RetryDays", start.RetryDays.ToString());
            SetText("FreeSpace", (start.FreeSpaceMB ?? StartConditions.SuggestSpace(source)).ToString());
            Find<CheckBox>("RestartCheck").IsChecked = start.StopForRestart;
            foreach (string field in new[] { "Wait", "RetryHours", "RetryDays", "FreeSpace" })
            {
                ShowFieldProblem(field, "");
            }
        }

        private void ShowOpenedStart(PackageOptions saved)
        {
            StartConditions start = saved.Start;
            bool canWait = opened.CopiesProgram || start.WhenAppOpen || start.Busy.Count > 0
                || saved.RefuseWhenOpen.Length > 0;
            // Without a reason to wait, the package has no minutes, and a reason that is added now needs some.
            if (!canWait) { start.WaitMinutes = UsualWait; }
            ShowStart(start);
        }

        private bool CheckStart()
        {
            bool isGood = CheckOnTab("TimeTab", "FreeSpace", EntryChecks.GetSpaceProblem(GetText("FreeSpace")));
            isGood &= CheckOnTab("OpenTab", "Wait", EntryChecks.GetWaitProblem(GetText("Wait")));
            // Nobody can mend what is hidden. ReadStart makes the hours fit then.
            bool triesAgain = systems.UsesBmc && IsChecked("TryAgainCheck");
            isGood &= CheckOnTab("OpenTab", "RetryHours",
                triesAgain ? EntryChecks.GetHoursProblem(GetText("RetryHours"), GetText("Wait")) : "");
            isGood &= CheckOnTab("OpenTab", "RetryDays",
                triesAgain ? EntryChecks.GetDaysProblem(GetText("RetryDays")) : "");
            return isGood;
        }

        private void ReadStart(PackageEntries entries)
        {
            entries.RefuseWhenAppOpen = !Copies && IsChecked("OpenAppCheck");
            entries.Wait = GetText("Wait");
            entries.GoOnAfterWait = IsChecked("GoOnCheck");
            entries.Busy = BusyBoxes.Where(box => IsChecked(box.Key)).Select(box => box.Value).ToArray();
            entries.TriesAgain = IsChecked("TryAgainCheck");
            entries.RetryHours = systems.UsesBmc ? GetText("RetryHours")
                : EntryChecks.FitHours(GetText("RetryHours"), entries.Wait);
            entries.RetryDays = GetText("RetryDays");
            entries.FreeSpace = GetText("FreeSpace");
            entries.StopForRestart = IsChecked("RestartCheck");
        }

        private IEnumerable<Row> GetStartRows()
        {
            yield return new Row("When the app is open", plan.Findings.TryGetValue("when open", out Finding open)
                ? open.Value : "Goes on. The installer may close it");
            yield return new Row("Somebody is busy", plan.Findings.TryGetValue("busy", out Finding busy)
                ? busy.Value : "Goes on");
            if (systems.UsesBmc) { yield return new Row("BMC's schedule", options.Start.Schedule); }
            yield return new Row("Free disk space", GetChoice("free space"));
            yield return new Row("Restart is pending", plan.Findings["pending restart"].Value);
        }
    }
}
