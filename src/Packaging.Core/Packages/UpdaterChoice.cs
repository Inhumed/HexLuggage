using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Packaging.Installers;

namespace Packaging.Packages
{
    /// <summary>What a package does about the app's own updater.</summary>
    public enum UpdaterAnswer
    {
        /// <summary>Nobody said anything about it, as in every package from before this question.</summary>
        Unknown,
        /// <summary>The package turns it off after each install, and its uninstall takes that back.</summary>
        TurnOff,
        /// <summary>The app has no updater.</summary>
        None,
        /// <summary>Group Policy turns it off. The package only looks, and writes what it finds in its log.</summary>
        Policy,
        /// <summary>The app keeps updating itself.</summary>
        LeaveOn
    }

    /// <summary>The answer for one package, and the values that go with it.</summary>
    public sealed class UpdaterChoice
    {
        /// <summary>What everybody must know before turning an updater off.</summary>
        public const string Warning = "From then on, this app only gets security fixes when you deploy a newer "
            + "package.";

        public UpdaterAnswer Answer { get; set; }
        /// <summary>Why the updater stays on.</summary>
        public string Reason { get; set; } = "";
        /// <summary>Needed to turn it off. With Group Policy, it says what to look for.</summary>
        public UpdaterRule Rule { get; set; }

        /// <summary>The answer for a new package: off when the tool knows how.</summary>
        public static UpdaterChoice Suggest(UpdaterRule rule)
        {
            return new UpdaterChoice
            {
                Answer = rule == null ? UpdaterAnswer.Unknown : UpdaterAnswer.TurnOff, Rule = rule
            };
        }

        /// <summary>Says how to fix the choice, or returns an empty text.</summary>
        public string GetProblem()
        {
            if (Answer == UpdaterAnswer.TurnOff && Rule == null)
            {
                return "The tool doesn't know how to turn off this app's updates. Choose another answer, or add a rule "
                    + "for it to the folder " + UpdaterRules.FolderName + " in your Packages folder.";
            }
            return Answer == UpdaterAnswer.LeaveOn && Reason.Trim().Length == 0
                ? "Enter why the app keeps updating itself." : "";
        }

        internal Finding Describe()
        {
            string values = Rule == null ? "" : ": " + Rule.Describe();
            switch (Answer)
            {
                case UpdaterAnswer.TurnOff:
                    return Chosen("Turned off after each install" + values
                        + (Rule.OnlyManaged ? ". Only works on PCs that are joined to a domain or managed" : ""));
                case UpdaterAnswer.None: return Chosen("The app has none");
                case UpdaterAnswer.Policy:
                    return Chosen("Group Policy turns it off" + (Rule == null ? "" : ". The log says whether it is set"
                        + values));
                case UpdaterAnswer.LeaveOn: return Chosen("Stays on. Reason: " + Reason.Trim());
                default: return new Finding("Not answered", Certainty.Missing, "");
            }
        }

        /// <summary>The step for the package, or null when it has nothing to do.</summary>
        /// <param name="actions">What the package can do.</param>
        internal JObject CreateStep(IEnumerable<string> actions)
        {
            if (Rule == null || (Answer != UpdaterAnswer.TurnOff && Answer != UpdaterAnswer.Policy)) { return null; }
            var step = new JObject
            {
                ["kind"] = StepKind,
                ["when"] = "After",
                ["actions"] = new JArray(actions),
                ["timeoutMinutes"] = 1,
                ["name"] = Rule.Name,
                ["mode"] = Answer == UpdaterAnswer.TurnOff ? "TurnOff" : "Check",
                ["values"] = Rule.Values.DeepClone()
            };
            if (Rule.OnlyManaged) { step["onlyManaged"] = true; }
            return step;
        }

        internal const string StepKind = "Updater";

        /// <summary>The part of Definition.json. The package itself doesn't need it.</summary>
        internal JObject Save()
        {
            var saved = new JObject { ["answer"] = Answer.ToString() };
            if (Answer == UpdaterAnswer.LeaveOn) { saved["reason"] = Reason.Trim(); }
            return saved;
        }

        /// <param name="saved">What Save returned. Null for a package from before this question.</param>
        /// <param name="step">The package's step, or null.</param>
        internal static UpdaterChoice Read(JToken saved, JToken step)
        {
            Enum.TryParse((string)saved?["answer"], out UpdaterAnswer answer);
            return new UpdaterChoice
            {
                Answer = answer, Reason = (string)saved?["reason"] ?? "",
                Rule = step == null ? null : UpdaterRule.FromStep(step)
            };
        }

        private static Finding Chosen(string value) => new Finding(value, Certainty.Recognized, "you");
    }
}
