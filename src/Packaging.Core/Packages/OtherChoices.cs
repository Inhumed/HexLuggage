using System;
using System.Collections.Generic;
using System.Linq;

namespace Packaging.Packages
{
    /// <summary>
    /// Compares what the packager chose for two builds of one package. An update takes the choices of only one of them,
    /// so the packager has to know what the other one has.
    /// </summary>
    internal static class OtherChoices
    {
        /// <summary>Names the choices that are different. What was read from the installer doesn't count.</summary>
        internal static IReadOnlyList<string> Find(SavedPackage one, SavedPackage other)
        {
            if (one.Use != other.Use) { return new[] { "how the package is used" }; }
            Dictionary<string, string> first = Describe(one);
            Dictionary<string, string> second = Describe(other);
            return first.Keys.Where(name => first[name] != second[name]).ToList();
        }

        private static Dictionary<string, string> Describe(SavedPackage saved)
        {
            PackageOptions options = PackageUpdate.KeepChoices(saved);
            var choices = new Dictionary<string, string> { ["app name"] = saved.WasChosen("app") ? saved.AppName : "" };
            if (saved.Use != PackageUse.Wrapper) { return choices; }
            choices["what runs"] = saved.CopiesProgram ? "copy" : saved.RunsExe ? "exe" : "msi";
            choices["install arguments"] = options.InstallArguments ?? "suggested";
            choices["MSI properties"] = Join(options.Properties.Select(pair => pair.Key + "=" + pair.Value)
                .OrderBy(text => text, StringComparer.Ordinal));
            choices["transforms"] = options.Transforms == null ? "suggested" : Join(options.Transforms);
            choices["folder and license"] = Join(options.CopyTo, options.AddToPath, options.AcceptLicense);
            choices["uninstall"] = Join(options.UninstallName, options.UninstallArguments);
            choices["detection"] = Join(options.DetectFile, options.MinimumVersion, Join(options.AlsoDetect));
            choices["who installs it"] = options.InstallAsUser.ToString();
            choices["already installed"] = options.SkipInstalled.ToString();
            choices["repair"] = options.AllowRepair.ToString();
            choices["programs that must be closed"] = options.RefuseWhenOpen;
            StartConditions start = options.Start;
            choices["waiting for a better moment"] = Join(start.WhenAppOpen, start.WaitMinutes, start.GoOnAfterWait,
                Join(start.Busy));
            choices["checks before the install"] = Join(start.FreeSpaceMB, start.StopForRestart);
            choices["trying again"] = start.Schedule;
            choices["the app's own updates"] = Join(options.Updater.Answer, options.Updater.Reason,
                options.Updater.Rule?.Describe() ?? "");
            choices["desktop shortcut"] = Join(options.ShortcutTarget, options.ShortcutName,
                options.ShortcutForEveryone, options.KeepInstallerShortcut, options.ShortcutOnRequest);
            choices["older versions"] = options.RemoveOlder;
            choices["scripts"] = Join(options.Scripts.Select(PackageScript.GetIdentity));
            choices["firewall rules"] = Join(Join(options.FirewallRules), options.FirewallBeforeInstall,
                options.ReplaceFirewallRules);
            choices["secret files"] = Join(options.RemoveAfterRun);
            choices["time limit"] = options.TimeoutMinutes.ToString();
            return choices;
        }

        private static string Join(params object[] values) => string.Join("\n", values);

        private static string Join(IEnumerable<string> values) => string.Join("\n", values);
    }
}
