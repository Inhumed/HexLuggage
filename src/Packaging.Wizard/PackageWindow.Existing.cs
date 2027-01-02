using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>A line in the box with existing packages on the first step. Public, because WPF reads it.</summary>
    public sealed class ExistingRow
    {
        internal ExistingRow(PackageSummary summary)
        {
            Summary = summary;
        }

        /// <summary>Null on the first line, which stands for a new package.</summary>
        internal PackageSummary Summary { get; }

        /// <summary>What the box and a screen reader show. Typing finds it by its first letters.</summary>
        public override string ToString() => Summary == null ? "None, make a new package"
            : Summary.Name + " " + Summary.Current.AppVersion + ", " + Summary.Status;
    }

    /// <summary>
    /// Lets the packager choose an existing package on the first step: to give it a newer installer, to change its
    /// choices, or only to look something up.
    /// </summary>
    internal sealed partial class PackageWindow
    {
        // What was opened on the first step. The same choice isn't opened again, so Back keeps every entry. Empty when
        // the package was opened somewhere else, or when it is a new one.
        private string existingKey = "";

        private PackageSummary Existing => (Find<ComboBox>("ExistingCombo").SelectedItem as ExistingRow)?.Summary;

        private void RegisterExisting()
        {
            ClearExisting();
            Find<ComboBox>("ExistingCombo").SelectionChanged += delegate { ShowExisting(); };
            Find<Button>("ExistingNewerButton").Click += delegate
            {
                SetText("Source", (string)Find<Button>("ExistingNewerButton").Tag);
                Find<TextBox>("SourceBox").Focus();
            };
        }

        private void ClearExisting()
        {
            var box = Find<ComboBox>("ExistingCombo");
            box.ItemsSource = new[] { new ExistingRow(null) };
            box.SelectedIndex = 0;
        }

        /// <summary>Lists the packages in the background, so a slow share doesn't hold up a new package.</summary>
        private async void FillExisting()
        {
            PackagesFolder folder = packages;
            if (folder == null) { return; }
            try
            {
                List<ExistingRow> rows = await Task.Run(() => PackageOverview.List(folder)
                    .Where(summary => summary.Current.Problem.Length == 0 && summary.Latest.Problem.Length == 0)
                    .Select(summary => new ExistingRow(summary)).ToList());
                var box = Find<ComboBox>("ExistingCombo");
                // The person may have gone on, chosen another folder, or come here again in the meantime.
                if (packages != folder || CurrentPage != "Source" || Existing != null) { return; }
                box.ItemsSource = new[] { new ExistingRow(null) }.Concat(rows).ToList();
                box.SelectedIndex = 0;
            }
            catch (Exception error) when (IsExpected(error))
            {
                SetOptionalText("ExistingText", "Your packages could not be listed: " + error.Message);
            }
        }

        private void ShowExisting()
        {
            PackageSummary existing = Existing;
            // The installer that was offered belongs to the package that was chosen before. One that the person chose
            // stays.
            var offer = Find<Button>("ExistingNewerButton");
            if (GetText("Source") == (string)offer.Tag) { SetText("Source", ""); }
            offer.Tag = null;
            SetVisible("ExistingNewerButton", false);
            SetVisible("SourceMainPanel", false);
            ShowFieldProblem("Source", "");
            bool isNew = existing == null;
            SetVisible("UsePanel", isNew);
            SetVisible("UseHint", isNew);
            ShowTemplateBox();
            SetUse(isNew ? PackageUse.Wrapper : existing.Latest.Use);
            SetOptionalText("ExistingText", isNew ? "" : string.Join(Environment.NewLine, Describe(existing)));
            ShowWhereFrom("Source", isNew ? null : existing.Current.Details);
            SetHint("Source", isNew ? "You can also drop it on this window. It is only read, never run."
                : "Choose a newer installer to update this package. The choices of " + existing.Latest.Origin
                    + " stay. Or leave this empty to open " + existing.Latest.AppVersion
                    + " with the installer it has.");
            if (!isNew) { FindNewerFor(existing); }
        }

        /// <summary>What somebody wants to look up about a package.</summary>
        private static IEnumerable<string> Describe(PackageSummary package)
        {
            if (package.Live != null)
            {
                PublishedVersion live = package.Live.Published;
                yield return "Built (live): " + live.Id + ", published "
                    + live.PublishedAt.ToString("g", CultureInfo.CurrentCulture) + " by " + live.PublishedBy;
            }
            if (package.Build != null && package.Build.Problem.Length == 0)
            {
                yield return "Generated: " + package.Build.AppVersion + ", made "
                    + package.Build.MadeAt.ToString("g", CultureInfo.CurrentCulture);
            }
            if (package.Latest.InstallerFile.Length > 0)
            {
                yield return "Installer: " + package.Latest.InstallerFile;
            }
            if (package.Latest.NotUsed.Length > 0) { yield return package.Latest.NotUsed; }
            if (package.Current.Details.Note.Length > 0) { yield return "Notes: " + package.Current.Details.Note; }
            foreach (string text in package.Attention) { yield return text; }
        }

        private async void FindNewerFor(PackageSummary existing)
        {
            PackagesFolder folder = packages;
            try
            {
                NewerInstaller found = await Task.Run(() => NewerInstaller.FindNewest(folder, existing.Latest));
                // Another package may have been chosen in the meantime.
                if (Existing != existing) { return; }
                existing.SetNewer(found);
                if (existing.Newer == null || existing.Newer.Problem.Length > 0) { return; }
                var button = Find<Button>("ExistingNewerButton");
                button.Tag = existing.Newer.Path;
                button.Content = "_Use " + (existing.Newer.Version.Length == 0 ? "the other installer"
                    : existing.Newer.Version) + " from Intake";
                button.Visibility = Visibility.Visible;
            }
            catch (Exception error) when (IsExpected(error))
            {
                // Only an offer. Choosing a file still works.
                Log.Write("Warning", "Intake could not be searched for " + existing.Name + ". " + error.Message);
            }
        }

        /// <summary>
        /// Goes on with the chosen package: with the newer installer, or with everything it has when none was chosen.
        /// </summary>
        private async Task<bool> UseExisting(string path)
        {
            SavedPackage package = Existing.Latest;
            string key = Existing.Key + "|" + GetVersionKey(package) + "|"
                + GetSourceKey(path, GetMainChoice("Source"));
            if (key == existingKey) { return ShowFieldProblem("Source", ""); }
            if (!await (path.Length > 0 ? GiveInstaller(package, "Source") : Open(package, "Source"))) { return false; }
            existingKey = key;
            return true;
        }
    }
}
