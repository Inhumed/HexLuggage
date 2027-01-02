using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>What to do about the app's own updater: the tab Updates.</summary>
    internal sealed partial class PackageWindow
    {
        private static readonly Dictionary<string, UpdaterAnswer> UpdaterRadios =
            new Dictionary<string, UpdaterAnswer>
            {
                ["UpdaterOffRadio"] = UpdaterAnswer.TurnOff, ["UpdaterNoneRadio"] = UpdaterAnswer.None,
                ["UpdaterPolicyRadio"] = UpdaterAnswer.Policy, ["UpdaterOnRadio"] = UpdaterAnswer.LeaveOn
            };

        private UpdaterRule updaterRule;

        private void RegisterUpdater()
        {
            WhenChanged("UpdaterOnRadio", isChecked => SetVisible("UpdaterReasonPanel", isChecked));
            WhenChanged("UpdaterOffRadio", isChecked => SetVisible("UpdaterWarning", isChecked));
        }

        private void FindUpdaterRule()
        {
            UpdaterRules rules = UpdaterRules.Load(toolFolder, packages.Path);
            updaterRule = rules.Find(source, GetText("AppName"));
            SetHint("UpdaterProblems", string.Join("\n", rules.Problems.Select(problem =>
                "A rule was left out. " + problem)));
        }

        private void ShowOpenedUpdater(PackageOptions saved)
        {
            // The values of today count more than the ones that the package was built with.
            updaterRule = updaterRule ?? saved.Updater.Rule;
            ShowUpdater(saved.Updater);
        }

        private void ShowUpdater(UpdaterChoice choice)
        {
            foreach (KeyValuePair<string, UpdaterAnswer> radio in UpdaterRadios)
            {
                Find<RadioButton>(radio.Key).IsChecked = radio.Value == choice.Answer;
            }
            SetText("UpdaterReason", choice.Reason);
            ShowFieldProblem("UpdaterReason", "");
            Find<RadioButton>("UpdaterOffRadio").IsEnabled = updaterRule != null;
            SetHint("UpdaterOff", updaterRule == null
                ? "The tool doesn't know how to do that for this app. You can add a rule for it to the folder "
                    + UpdaterRules.FolderName + " in your Packages folder."
                : "The package sets " + updaterRule.Describe() + ". The uninstall takes that back."
                    + (updaterRule.Note.Length > 0 ? " " + updaterRule.Note : ""));
            SetHint("UpdaterPolicy", updaterRule == null
                ? "The package changes nothing, and can't look whether the policy is there."
                : "The package changes nothing. Its log says whether the policy is there.");
        }

        private UpdaterChoice ReadUpdater()
        {
            var choice = new UpdaterChoice
            {
                Answer = UpdaterRadios.Where(radio => IsChecked(radio.Key)).Select(radio => radio.Value)
                    .FirstOrDefault(),
                Rule = updaterRule
            };
            if (choice.Answer == UpdaterAnswer.LeaveOn) { choice.Reason = GetText("UpdaterReason"); }
            return choice;
        }
    }
}
