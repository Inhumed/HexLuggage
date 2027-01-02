using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using Packaging.Delivery;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>A package on the checklist, with its tick and its state. Public, because WPF reads it.</summary>
    public sealed class ChecklistRow : INotifyPropertyChanged
    {
        private bool isTicked;
        private string intakeText = "Looking";

        internal ChecklistRow(PackageSummary summary, bool isTicked)
        {
            Summary = summary;
            this.isTicked = isTicked;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        internal PackageSummary Summary { get; }

        public bool IsTicked
        {
            get => isTicked;
            set
            {
                if (isTicked == value) { return; }
                isTicked = value;
                Tell(nameof(IsTicked));
                Tell(nameof(Spoken));
            }
        }

        public string Name => Summary.Name;
        public string Type => Summary.Type;
        /// <summary>The version of the newer installer in Intake, or what is known without one.</summary>
        public string Intake => intakeText;
        public string Generated => Summary.Build?.AppVersion ?? "";
        public string Built => Summary.Live?.Published?.Id ?? "";
        public string Status => HasProblem ? "Can't be opened" : Summary.Status;
        public string Intune => Summary.HasIntuneFiles ? "Made" : "";
        public string Bmc => Summary.HasBmcRules ? "Made" : "";
        public string Checksum => Summary.Checksum == null ? "" : Summary.Checksum.State.ToString();
        public string Published => Summary.Live?.Published == null ? ""
            : Describe(Summary.Live.Published.PublishedAt, Summary.Live.Published.PublishedBy);
        public string Approved => Summary.Approval == null ? ""
            : Describe(Summary.Approval.At, Summary.Approval.By);
        public string Needs => string.Join(", ", Summary.Needs);
        public string NeededBy => string.Join(", ", Summary.NeededBy);

        /// <summary>The kind of icon. The word beside it says more, so nothing rests on the color.</summary>
        public string State => GetState().ToString();
        public string IconShape => WizardTheme.GetIconShape(GetState());
        public string IconMark => WizardTheme.GetIconMark(GetState());

        /// <summary>What a screen reader says. The empty columns are left out.</summary>
        public string Spoken => string.Join(", ", new[]
            {
                (IsTicked ? "Ticked: " : "Not ticked: ") + Name, Type, Say("newer in Intake", IntakeVersion),
                Say("in Generated", Generated), Say("live", Built), Status, Say("Intune files", Intune),
                Say("BMC rules", Bmc), Say("checksum", Checksum)
            }.Concat(Summary.Attention).Where(text => text.Length > 0));

        private string IntakeVersion => Summary.Newer == null ? "" : intakeText;
        private bool HasProblem => new[] { Summary.Build, Summary.Live }.Any(package => package?.Problem.Length > 0);

        /// <summary>True when a newer version is known, in Intake or because somebody wrote it down.</summary>
        internal bool HasNewer => Summary.Newer != null || Summary.Current.HasNewerVersion;

        /// <summary>Fills in what was found in Intake.</summary>
        internal void SetNewer(NewerInstaller found)
        {
            Summary.SetNewer(found);
            NewerInstaller newer = Summary.Newer;
            string known = Summary.Current.HasNewerVersion ? Summary.Current.Details.LatestVersion + " is out" : "";
            intakeText = newer == null ? known : newer.Problem.Length > 0 ? "Can't be read"
                : newer.Version.Length == 0 ? "Unknown version" : newer.Version;
            Tell(nameof(Intake));
            Tell(nameof(Spoken));
        }

        public override string ToString() => Spoken;

        private static string Say(string name, string value) => value.Length == 0 ? "" : name + " " + value;

        private static string Describe(DateTime at, string by)
        {
            return at.ToString("g", CultureInfo.CurrentCulture) + (by.Length == 0 ? "" : " by " + by);
        }

        private ResultState GetState()
        {
            return HasProblem ? ResultState.Error : Summary.Attention.Count > 0 ? ResultState.Warning
                : Status == "Validated" || Status == "Deployed" ? ResultState.Success : ResultState.Info;
        }

        private void Tell(string property)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
        }
    }

    /// <summary>Something that can be done with the ticked packages, and the reason why one is left out.</summary>
    internal sealed class ChecklistAction
    {
        private readonly Func<PackageSummary, string> findReason;

        private ChecklistAction(string label, Func<PackageSummary, string> findReason)
        {
            Label = label;
            this.findReason = findReason;
        }

        /// <summary>The text of the button, with _ before its letter.</summary>
        public string Label { get; }

        /// <summary>Each action, by the name of its button.</summary>
        public static readonly IReadOnlyDictionary<string, ChecklistAction> All =
            new Dictionary<string, ChecklistAction>
            {
                ["TickedUpdate"] = new ChecklistAction("_Update", summary => summary.Newer == null
                    ? "Intake has no newer installer" : summary.Newer.Problem),
                ["TickedRebuild"] = new ChecklistAction("_Rebuild", summary => FindProblem(summary.Latest)
                    ?? (summary.Latest.Use == PackageUse.Wrapper ? "" : "There is no wrapper in it to renew")),
                ["TickedPublish"] = new ChecklistAction("Pu_blish", summary => summary.Build == null
                    ? "Generated has no build of it" : summary.Build.Problem.Length > 0 ? summary.Build.Problem
                    : summary.Build.NothingNew),
                ["TickedIntune"] = new ChecklistAction("_Intune files", FindDeliveryReason),
                ["TickedBmc"] = new ChecklistAction("BM_C rules", FindDeliveryReason),
                ["TickedStatus"] = new ChecklistAction("Cha_nge status", summary => FindProblem(summary.Live)
                    ?? (summary.Live == null ? "Not published" : "")),
                ["TickedExport"] = new ChecklistAction("E_xport choices", summary => summary.Latest.Problem)
            };

        /// <summary>Why the action can't be done with this package. Empty when it can.</summary>
        public string FindReason(PackageSummary summary) => findReason(summary).TrimEnd('.');

        public bool Fits(PackageSummary summary) => FindReason(summary).Length == 0;

        /// <summary>Null when the package is fine.</summary>
        private static string FindProblem(SavedPackage package)
        {
            return string.IsNullOrEmpty(package?.Problem) ? null : package.Problem;
        }

        private static string FindDeliveryReason(PackageSummary summary)
        {
            return FindProblem(summary.Live) ?? (summary.Live == null ? "Not published"
                : summary.CanDeliver ? "" : "A tool for packagers");
        }
    }
}
