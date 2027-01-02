using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Controls;
using Packaging.Installers;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>Helps with the uninstall name, for packagers who don't know regular expressions.</summary>
    internal sealed partial class PackageWindow
    {
        // Null until the help was opened for the first time.
        private IReadOnlyList<string> installedNames;

        private void RegisterNameHelp()
        {
            Find<Button>("NameHelpButton").Click += async delegate { await OpenNameHelp(); };
            Find<Button>("UsePatternButton").Click += delegate { UsePattern(); };
            Find<ComboBox>("InstalledCombo").SelectionChanged += delegate { PickInstalledApp(); };
            Find<TextBox>("HelpNameBox").TextChanged += delegate { ShowPattern(); };
            foreach (string choice in new[] { "MatchVersionRadio", "MatchExactRadio", "MatchStartRadio" })
            {
                Find<RadioButton>(choice).Checked += delegate { ShowPattern(); };
            }
            Find<TextBox>("UninstallNameBox").TextChanged += delegate { TryPattern(); };
            Find<TextBox>("TestNameBox").TextChanged += delegate { TryPattern(); };
        }

        private void CloseNameHelp()
        {
            SetVisible("NameHelpPanel", false);
            SetVisible("NameHelpButton", true);
            Find<ComboBox>("InstalledCombo").SelectedItem = null;
            Find<RadioButton>("MatchVersionRadio").IsChecked = true;
            SetText("HelpName", PackageName.RemoveVersion(GetText("AppName")));
            SetText("TestName", "");
        }

        private async Task OpenNameHelp()
        {
            SetVisible("NameHelpPanel", true);
            SetVisible("NameHelpButton", false);
            Find<TextBox>("HelpNameBox").Focus();
            ShowPattern();
            if (installedNames != null) { return; }
            try
            {
                installedNames = await Task.Run(() => InstalledApps.GetNames());
                Find<ComboBox>("InstalledCombo").ItemsSource = installedNames;
            }
            catch (Exception error) when (error is IOException || error is SecurityException
                || error is UnauthorizedAccessException)
            {
                Log.Write("Warning", "The installed apps could not be read: " + error.Message);
                SetHint("Installed", "The apps on this PC could not be read. Type the name instead.");
            }
            TryPattern();
        }

        private void PickInstalledApp()
        {
            if (!(Find<ComboBox>("InstalledCombo").SelectedItem is string name)) { return; }
            SetText("HelpName", name);
            SetText("TestName", name);
        }

        private string GetHelpPattern()
        {
            NameMatch match = IsChecked("MatchExactRadio") ? NameMatch.Exact
                : IsChecked("MatchStartRadio") ? NameMatch.StartsWith : NameMatch.AnyVersion;
            return NamePattern.Create(GetText("HelpName"), match);
        }

        private void ShowPattern()
        {
            string pattern = GetHelpPattern();
            Find<Button>("UsePatternButton").IsEnabled = pattern.Length > 0;
            Find<TextBlock>("PatternText").Text = pattern.Length > 0 ? pattern : "Enter a name first.";
        }

        private void UsePattern()
        {
            SetText("UninstallName", GetHelpPattern());
            ShowFieldProblem("UninstallName", "");
        }

        /// <summary>Says what the pattern in the uninstall field finds.</summary>
        private void TryPattern()
        {
            string pattern = GetText("UninstallName");
            string name = GetText("TestName");
            if (pattern.Length == 0)
            {
                SetHint("TestName", "The uninstall field above is still empty. Press Use this pattern first.");
                SetHint("Match", "");
                return;
            }
            string problem = EntryChecks.GetPatternProblem(pattern, isRequired: true);
            if (problem.Length > 0)
            {
                SetHint("TestName", problem);
                SetHint("Match", "");
                return;
            }
            SetHint("TestName", name.Length == 0 ? "Type a name to see if the uninstall field above finds it."
                : NamePattern.Finds(pattern, name) ? "Yes, the uninstall finds this name."
                : "No, the uninstall doesn't find this name.");
            SetHint("Match", installedNames == null ? ""
                : DescribeMatches(installedNames.Where(app => NamePattern.Finds(pattern, app)).ToList()));
        }

        private static string DescribeMatches(IReadOnlyList<string> found)
        {
            if (found.Count == 0) { return "On this PC it finds no app."; }
            string names = string.Join(", ", found.Take(5)) + (found.Count > 5 ? " and more" : "");
            return found.Count == 1 ? "On this PC it finds one app: " + names + "."
                : "On this PC it finds " + found.Count + " apps: " + names
                    + ". A package that finds more than one removes nothing.";
        }
    }
}
