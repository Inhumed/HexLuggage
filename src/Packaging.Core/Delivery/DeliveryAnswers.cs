using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Packages;

namespace Packaging.Delivery
{
    /// <summary>
    /// The answer for every Intune setting: what the packager entered, or what is set for all packages, or what the
    /// package says.
    /// </summary>
    public sealed class DeliveryAnswers
    {
        private const int MostMinutes = 1440;
        /// <summary>Time for our own checks, on top of the time limits of the steps.</summary>
        private const int SpareMinutes = 5;

        private readonly SavedPackage package;
        private readonly DeliveryChoices choices;
        private readonly DeliveryDefaults defaults;

        public DeliveryAnswers(SavedPackage package, DeliveryChoices choices, DeliveryDefaults defaults)
        {
            this.package = package;
            this.choices = choices;
            this.defaults = defaults;
        }

        /// <summary>
        /// Only the values for all packages, without a package. Good for the fields in DeliveryDefaults.Fields.
        /// </summary>
        public static DeliveryAnswers ForAll(DeliveryDefaults defaults)
        {
            return new DeliveryAnswers(null, new DeliveryChoices(), defaults);
        }

        internal static DeliveryAnswers Read(PackagesFolder packages, SavedPackage package)
        {
            return new DeliveryAnswers(package, DeliveryChoices.Read(packages, package.Type, package.Name),
                DeliveryDefaults.Read(packages));
        }

        /// <summary>True when the packager entered this one.</summary>
        public bool IsEntered(string key) => choices.Find(key) != null;

        public string this[string key] => choices.Find(key) ?? GetDefault(key);

        /// <summary>True when the default comes from what is set for all packages.</summary>
        public bool IsForAll(string key) => defaults.Find(key) != null;

        /// <summary>Sets a value for all packages, unless it is what they have without it.</summary>
        public void EnterForAll(string key, string value)
        {
            defaults.Set(key, value.Trim() == GetOwn(key) ? "" : value);
        }

        /// <summary>Keeps an entry, unless it is the default already.</summary>
        public void Enter(string key, string value)
        {
            choices.Set(key, value.Trim() == GetDefault(key) ? "" : value);
        }

        internal bool IsYes(string key) => this[key] == "yes";

        /// <summary>The number, or null when nothing was entered.</summary>
        internal int? GetNumber(string key) => this[key].Length == 0 ? (int?)null : int.Parse(this[key]);

        internal IReadOnlyList<KeyValuePair<string, string>> GetList(string key) => DeliveryField.Split(this[key]);

        /// <summary>What applies when nothing was entered for this package.</summary>
        public string GetDefault(string key) => defaults.Find(key) ?? GetOwn(key);

        private string GetOwn(string key)
        {
            switch (key)
            {
                case "name":
                case "description": return package.AppName.Length > 0 ? package.AppName : package.Name;
                case "publisher": return package.Publisher.Length > 0 ? package.Publisher
                    : package.Name.Substring(0, package.Name.IndexOf('.'));
                case "featured":
                case "allowUninstall":
                case "requireScript32": return "no";
                // Somebody who can read the secret doesn't need to change anything to use it.
                case "closedFolder": return package.HasSecretFiles && !package.HasUserStep ? "yes" : "no";
                case "account":
                case "requireScriptAs": return "system";
                case "requireScriptType": return "text";
                case "requireScriptOperator": return "equal";
                case "installMinutes": return GetMinutes().ToString();
                case "diskMB":
                    return package.Use == PackageUse.Wrapper ? package.NeededSpace : "";
                case "restart": return "codes";
                case "replacesOlder": return "no";
                // An x86 app also runs on 64-bit Windows, and our wrapper needs 64-bit Windows.
                case "architectures": return package.Architecture == "arm64" ? "arm64" : "x64";
                case "minimumWindows": return WindowsRelease.Names[0];
                default: return "";
            }
        }

        private int GetMinutes()
        {
            const int usual = 60;
            if (package.Use != PackageUse.Wrapper) { return usual; }
            return Math.Min(Math.Max(GetNeededMinutes(), usual), MostMinutes);
        }

        private int GetNeededMinutes()
        {
            return package.Steps.Where(step => step["actions"].Values<string>().Contains("Install"))
                .Sum(step => (int?)step["timeoutMinutes"] ?? 0) + package.Start.WaitMinutes + SpareMinutes;
        }

        /// <summary>Says why the package can't be where it goes with these answers, or returns an empty text.</summary>
        internal string GetClosedFolderProblem() => IsYes("closedFolder") ? GetUserStepProblem() : "";

        /// <summary>
        /// Says why the package can't be in the folder that users can't open, or returns an empty text. A program that
        /// runs as the signed-in user has to read the package.
        /// </summary>
        public string GetUserStepProblem()
        {
            return !package.HasUserStep ? ""
                : "A part of this package runs as the signed-in user, who can't open that folder. Leave this off, or "
                    + "let everything run as SYSTEM and publish the package again.";
        }

        /// <summary>
        /// Intune stops an install after its own time limit, and the package's wait counts too. Returns an empty text
        /// when there is enough time.
        /// </summary>
        internal string GetTimeProblem()
        {
            int wait = package.Use == PackageUse.Wrapper ? package.Start.WaitMinutes : 0;
            int needed = wait == 0 ? 0 : GetNeededMinutes();
            if (needed <= int.Parse(this["installMinutes"])) { return ""; }
            return "This package waits up to " + wait + " minutes, so with its time limits it needs " + needed
                + " minutes. " + (needed > MostMinutes
                    ? "Intune allows " + MostMinutes + " at most. Make the wait shorter and publish the package again."
                    : "Enter at least that as the minutes the install may take.");
        }
    }
}
