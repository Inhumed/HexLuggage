using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Delivery;

namespace Packaging.Packages
{
    /// <summary>
    /// One choice that a template can hold: how to take it from a package, give it to another one and say it in words.
    /// What is not listed here, such as names, files, detection rules and secrets, never gets into a template.
    /// </summary>
    internal sealed class TemplatePart
    {
        private TemplatePart(string key, string title, Func<PackageOptions, JToken> read,
            Action<PackageOptions, JToken> apply, Func<JToken, string> describe)
        {
            Key = key;
            Title = title;
            Read = read;
            Apply = apply;
            Describe = describe;
        }

        internal string Key { get; }
        internal string Title { get; }
        /// <summary>Null when the package's choice only fits that one app.</summary>
        internal Func<PackageOptions, JToken> Read { get; }
        internal Action<PackageOptions, JToken> Apply { get; }
        internal Func<JToken, string> Describe { get; }

        /// <summary>The answers for Intune and BMC that fit other apps too.</summary>
        internal static readonly IReadOnlyList<string> Answers = new[]
        {
            "owner", "featured", "categories", "allowUninstall", "restart", "returnCodes", "minimumWindows", "scopeTags",
            "assignRequired", "assignAvailable", "assignUninstall"
        };

        internal static readonly IReadOnlyList<TemplatePart> All = new[]
        {
            new TemplatePart("type", "Type", options => options.Type, (options, value) =>
            {
                string type = (string)value;
                if (!PackagesFolder.Types.Contains(type)) { throw new PackageException("The type is not known."); }
                options.Type = type;
            }, value => (string)value),
            new TemplatePart("when-open", "When the app is open", options => options.Start.WhenAppOpen,
                (options, value) => options.Start.WhenAppOpen = (bool)value,
                value => (bool)value ? "Changes nothing while it is open" : "Goes on"),
            new TemplatePart("wait", "Wait for a better moment", options => new JObject
            {
                ["minutes"] = options.Start.WaitMinutes, ["thenGoOn"] = options.Start.GoOnAfterWait
            }, (options, value) =>
            {
                options.Start.WaitMinutes = (int)value["minutes"];
                options.Start.GoOnAfterWait = (bool)value["thenGoOn"];
            }, value => (int)value["minutes"] == 0 ? "No" : value["minutes"] + " minutes"
                + ((bool)value["thenGoOn"] ? ", then install anyway" : "")),
            new TemplatePart("busy", "Somebody is busy", options => new JArray(options.Start.Busy),
                (options, value) => options.Start.Busy = value.Values<string>().ToArray(),
                value => value.Any() ? string.Join(", ", value.Values<string>()) : "Goes on"),
            new TemplatePart("try-again", "Trying again, for BMC", options => options.Start.GetRetry(),
                (options, value) =>
                {
                    options.Start.RetryHours = (int)value["hours"];
                    options.Start.RetryDays = (int)value["days"];
                }, value => (int)value["hours"] == 0 ? "No"
                    : "Every " + value["hours"] + " hours, for " + value["days"] + " days"),
            new TemplatePart("space", "Free disk space", options => options.Start.FreeSpaceMB?.ToString() ?? "suggested",
                (options, value) => options.Start.FreeSpaceMB = (string)value == "suggested" ? (int?)null
                    : int.Parse((string)value),
                value => (string)value == "suggested" ? "Three times the size of the files"
                    : (string)value == "0" ? "Not checked" : value + " MB"),
            new TemplatePart("pending-restart", "Windows waits for a restart", options => options.Start.StopForRestart,
                (options, value) => options.Start.StopForRestart = (bool)value,
                value => (bool)value ? "Changes nothing" : "Only a warning in the log"),
            new TemplatePart("updater", "The app's own updates",
                options => options.Updater.Answer == UpdaterAnswer.Unknown ? null : options.Updater.Save(),
                (options, value) =>
                {
                    options.Updater = UpdaterChoice.Read(value, null);
                    if (options.Updater.Answer == UpdaterAnswer.Unknown)
                    {
                        throw new PackageException("Its answer about the app's own updates is not known.");
                    }
                }, DescribeUpdater),
            new TemplatePart("shortcut", "Desktop shortcut", options => new JObject
            {
                ["wanted"] = options.ShortcutTarget.Length > 0, ["forEveryone"] = options.ShortcutForEveryone,
                ["keepInstallers"] = options.KeepInstallerShortcut, ["onRequest"] = options.ShortcutOnRequest
            }, (options, value) =>
            {
                options.ShortcutTarget = (bool)value["wanted"] ? PackageOptions.FindProgram : "";
                options.ShortcutForEveryone = (bool)value["forEveryone"];
                options.KeepInstallerShortcut = (bool)value["keepInstallers"];
                options.ShortcutOnRequest = (bool)value["onRequest"];
            }, value => !(bool)value["wanted"] ? "None" : ((bool)value["forEveryone"] ? "On the public desktop"
                : "On each user's own desktop") + ((bool)value["onRequest"] ? ", when asked for" : "")),
            new TemplatePart("repair", "Repair, for an MSI", options => options.AllowRepair,
                (options, value) => options.AllowRepair = (bool)value, value => (bool)value ? "Allowed" : "Not allowed"),
            new TemplatePart("already-installed", "The app is there already", options => options.SkipInstalled,
                (options, value) => options.SkipInstalled = (bool)value,
                value => (bool)value ? "Changes nothing" : "Installs again"),
            new TemplatePart("older-versions", "Older versions", options =>
                options.RemoveOlder.Length == 0 ? false : options.RemoveOlder == PackageOptions.OwnName ? true
                    : (JToken)null,
                (options, value) => options.RemoveOlder = (bool)value ? PackageOptions.OwnName : "",
                value => (bool)value ? "Removed first" : "Left to the installer"),
            new TemplatePart("time-limit", "Time limit", options => options.TimeoutMinutes, (options, value) =>
            {
                int minutes = (int)value;
                if (minutes < 1 || minutes > 1440) { throw new PackageException("The time limit is not right."); }
                options.TimeoutMinutes = minutes;
            }, value => value + " minutes"),
            new TemplatePart("scripts", "Your own scripts", options => options.Scripts.Count == 0 ? null
                    : new JArray(options.Scripts.Select(PackageScript.RemoveFolder)),
                (options, value) => options.Scripts = value.Values<string>().ToArray(),
                value => string.Join("; ", value.Values<string>()))
        };

        private static string DescribeUpdater(JToken value)
        {
            UpdaterChoice choice = UpdaterChoice.Read(value, null);
            switch (choice.Answer)
            {
                case UpdaterAnswer.TurnOff: return "Turned off, when the tool knows how";
                case UpdaterAnswer.Policy: return "Group Policy turns them off";
                case UpdaterAnswer.None: return "The app has no updater";
                default: return "Stay on. Reason: " + choice.Reason;
            }
        }

        /// <summary>Tries the choices of a template file, so a mistake shows before anybody uses it.</summary>
        internal static void Check(JObject choices, JObject answers)
        {
            try
            {
                var options = new PackageOptions();
                foreach (JProperty choice in choices.Properties())
                {
                    TemplatePart part = All.FirstOrDefault(entry => entry.Key == choice.Name)
                        ?? throw new PackageException("It has the unknown choice " + choice.Name + ".");
                    part.Apply(options, choice.Value);
                    part.Describe(choice.Value);
                }
                string problem = options.Start.GetProblem();
                if (problem.Length == 0 && options.Updater.Answer == UpdaterAnswer.LeaveOn)
                {
                    problem = options.Updater.GetProblem();
                }
                if (problem.Length > 0) { throw new PackageException(problem); }
                // Only a name, because the scripts are beside the template.
                if (options.Scripts.Any(line => PackageScript.Read(line) == null
                    || PackageScript.RemoveFolder(line) != line))
                {
                    throw new PackageException("Its scripts are not right.");
                }
                var entered = new DeliveryChoices();
                foreach (JProperty answer in answers.Properties())
                {
                    if (!Answers.Contains(answer.Name))
                    {
                        throw new PackageException("It has the unknown answer " + answer.Name + ".");
                    }
                    entered.Set(answer.Name, (string)answer.Value);
                }
            }
            catch (Exception error) when (error is InvalidCastException || error is ArgumentException
                || error is FormatException || error is NullReferenceException || error is InvalidOperationException
                || error is OverflowException)
            {
                throw new PackageException("One of its choices is not right.", error);
            }
        }
    }
}
