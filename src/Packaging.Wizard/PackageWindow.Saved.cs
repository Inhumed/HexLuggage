using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Controls;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>One published version in the list of versions. Public, because WPF reads it.</summary>
    public sealed class VersionRow
    {
        internal VersionRow(SavedPackage package) => Package = package;

        internal SavedPackage Package { get; }

        /// <summary>What the list shows, and what a screen reader says.</summary>
        public override string ToString()
        {
            PublishedVersion version = Package.Published;
            return version.Id + (version.IsLive ? " (live)" : "") + ", " + version.PublishedAt.ToString("g",
                CultureInfo.CurrentCulture) + " by " + version.PublishedBy;
        }
    }

    /// <summary>Opens a package that was made earlier, to change it and build it again.</summary>
    internal sealed partial class PackageWindow
    {
        // The package that was opened, or null for a new one.
        private SavedPackage opened;
        private PackageOptions openedOptions;
        private IReadOnlyList<string> openedChanges = Array.Empty<string>();

        private void KeepOpened(SavedPackage package, IReadOnlyList<string> changes, PackageUpdate newUpdate = null)
        {
            opened = package;
            existingKey = "";
            update = newUpdate;
            openedOptions = newUpdate?.Options ?? package?.ReadOptions();
            openedChanges = changes;
            FillWhereFrom(package?.Details);
        }

        /// <summary>Puts the saved names in the fields of step 2.</summary>
        private void ShowOpenedNames()
        {
            if (opened == null) { return; }
            if (source?.InnerMain != null)
            {
                Find<RadioButton>(opened.RunsExe ? "RunExeRadio" : "RunMsiRadio").IsChecked = true;
            }
            foreach (KeyValuePair<string, string> field in new Dictionary<string, string>
            {
                ["AppName"] = openedOptions.AppName, ["AppVersion"] = openedOptions.AppVersion,
                ["Name"] = openedOptions.Name
            })
            {
                // In an update, empty means that the new installer decides.
                if (field.Value.Length == 0) { continue; }
                SetText(field.Key, field.Value);
                SetHint(field.Key, "From the package that you opened.");
            }
            if (update != null) { ShowOldNames(); }
            SetHint("Name", "From the package that you opened. With another name you make a second package.");
            Find<ComboBox>("TypeCombo").SelectedItem = openedOptions.Type;
        }

        private void ShowOpenedCopy(PackageOptions saved)
        {
            if (PackageEntries.RunsMsi(source)) { return; }
            Find<RadioButton>(opened.CopiesProgram ? "CopyRadio" : "InstallerRadio").IsChecked = true;
            if (!opened.CopiesProgram) { return; }
            if (saved.CopyTo.Length > 0 && saved.CopyTo != PackageOptions.SuggestedFolder)
            {
                SetText("CopyTo", saved.CopyTo);
            }
            Find<CheckBox>("AddToPathCheck").IsChecked = saved.AddToPath;
            Find<CheckBox>("AcceptLicenseCheck").IsChecked = saved.AcceptLicense;
        }

        /// <summary>Puts the saved choices in the fields of steps 3 and 4.</summary>
        private void ShowOpenedChoices()
        {
            if (opened == null) { return; }
            PackageOptions saved = openedOptions;
            // What runs may have been changed on step 2.
            if (opened.RunsExe != PackageEntries.RunsMsi(source))
            {
                // Null and empty mean that nobody entered them, so the suggestions for this installer stay.
                if (saved.InstallArguments != null) { SetText("Install", saved.InstallArguments); }
                Find<CheckBox>("NoArgumentsCheck").IsChecked = saved.InstallArguments == "";
                MsiLicense license = PackageEntries.RunsMsi(source) ? MsiLicense.Find(source) : null;
                bool isAccepted = license != null && saved.Properties.TryGetValue(license.Property, out string answer)
                    && answer == license.Value;
                Find<CheckBox>("AcceptMsiLicenseCheck").IsChecked = isAccepted;
                SetText("Properties", string.Join(Environment.NewLine,
                    saved.Properties.Where(property => !isAccepted || property.Key != license.Property)
                        .Select(property => property.Key + "=" + property.Value)));
                if (update == null || saved.UninstallName.Length > 0) { SetText("UninstallName", saved.UninstallName); }
                SetText("UninstallArguments", saved.UninstallArguments);
            }
            ShowOpenedCopy(saved);
            if (saved.Transforms != null) { ShowTransforms(saved.Transforms); }
            SetText("DetectFile", saved.DetectFile);
            SetText("MinimumVersion", saved.MinimumVersion);
            SetText("AlsoDetect", string.Join(Environment.NewLine, saved.AlsoDetect));
            Find<CheckBox>("AsUserBox").IsChecked = saved.InstallAsUser;
            SetText("OpenPrograms", saved.RefuseWhenOpen);
            ShowOpenedStart(saved);
            ShowOpenedUpdater(saved);
            SetText("SecretFiles", string.Join(Environment.NewLine, saved.RemoveAfterRun));
            SetText("Firewall", string.Join(Environment.NewLine, saved.FirewallRules));
            Find<CheckBox>("FirewallBeforeCheck").IsChecked = saved.FirewallBeforeInstall;
            Find<CheckBox>("FirewallReplaceCheck").IsChecked = saved.ReplaceFirewallRules;
            ShowSharedChoices(saved);
        }

        /// <summary>The choices that a template can hold too.</summary>
        private void ShowSharedChoices(PackageOptions saved)
        {
            Find<CheckBox>("SkipInstalledCheck").IsChecked = saved.SkipInstalled;
            Find<CheckBox>("RepairCheck").IsChecked = saved.AllowRepair;
            Find<CheckBox>("RemoveOlderCheck").IsChecked = saved.RemoveOlder.Length > 0;
            SetText("RemoveOlder", saved.RemoveOlder == PackageOptions.OwnName ? "" : saved.RemoveOlder);
            SetText("Scripts", string.Join(Environment.NewLine, saved.Scripts));
            SetText("Timeout", saved.TimeoutMinutes.ToString());

            bool hasShortcut = saved.ShortcutTarget.Length > 0;
            Find<CheckBox>("ShortcutCheck").IsChecked = hasShortcut;
            if (!hasShortcut) { return; }
            bool findsProgram = saved.ShortcutTarget == PackageOptions.FindProgram;
            if (saved.ShortcutName.Length > 0) { SetText("ShortcutName", saved.ShortcutName); }
            SetText("Shortcut", findsProgram ? "" : saved.ShortcutTarget);
            Find<RadioButton>(findsProgram ? "FindProgramRadio" : "EnterProgramRadio").IsChecked = true;
            Find<RadioButton>(saved.ShortcutForEveryone ? "PublicDesktopRadio" : "OwnDesktopRadio").IsChecked = true;
            string when = saved.ShortcutOnRequest ? "ShortcutRequestRadio" : "ShortcutAlwaysRadio";
            Find<RadioButton>(when).IsChecked = true;
            Find<CheckBox>("RemoveInstallerShortcutCheck").IsChecked = !saved.KeepInstallerShortcut;
        }
    }
}
