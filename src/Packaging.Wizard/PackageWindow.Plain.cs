using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Controls;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>Tools, and packages without the wrapper. They skip the steps that are only for the wrapper.</summary>
    internal sealed partial class PackageWindow
    {
        private static readonly Dictionary<PackageUse, string> UseHints = new Dictionary<PackageUse, string>
        {
            [PackageUse.Wrapper] = "For installers. The package installs silently, checks the result and keeps a log.",
            [PackageUse.Plain] = "For scripts that do everything themselves. Their files don't change.",
            [PackageUse.Tool] = "For a program that you use yourself, such as the one that makes .intunewin files. It is "
                + "never deployed."
        };

        // The files of a package without the wrapper, or null. Then source is null.
        private PlainSource plain;

        private PackageUse ChosenUse => IsChecked("UsePlainRadio") ? PackageUse.Plain
            : IsChecked("UseToolRadio") ? PackageUse.Tool : PackageUse.Wrapper;

        /// <summary>The signature of the installer or program. Null when there is no single one.</summary>
        private Signature MainSignature => (plain == null ? source.Outer : plain.Main)?.Signature;

        private void RegisterUse()
        {
            foreach (string name in new[] { "UseWrapperRadio", "UsePlainRadio", "UseToolRadio" })
            {
                Find<RadioButton>(name).Checked += delegate { ShowUse(); };
            }
            ShowUse();
        }

        private void ShowUse()
        {
            SetHint("Use", UseHints[ChosenUse]);
            ShowTemplateBox();
            ShowStepNumber();
        }

        private void SetUse(PackageUse use) => Find<RadioButton>("Use" + use + "Radio").IsChecked = true;

        protected override bool IsStepUsed(string step)
        {
            // A package that was opened from the list brings its own installer.
            if (step == "Source") { return opened == null || existingKey.Length > 0; }
            return ChosenUse == PackageUse.Wrapper || (step != "Method" && step != "Options");
        }

        /// <summary>Fills step 2 for files that go in as they are.</summary>
        private void FillPlain()
        {
            SetVisible("InnerPanel", false);
            Fill("AppName", plain.AppName);
            Fill("AppVersion", plain.Version);
            Fill("Name", plain.SuggestedName.Length == 0 ? Finding.Missing
                : new Finding(plain.SuggestedName, Certainty.Suggested, "the publisher and the app's name"));
            if (ChosenUse == PackageUse.Tool) { Find<ComboBox>("TypeCombo").SelectedItem = "Tools"; }
            ShowOpenedNames();
            Find<ItemsControl>("FoundList").ItemsSource = new List<Row>
            {
                new Row("Files", plain.Files.Count.ToString()),
                new Row("Program", plain.Main?.FileName ?? "More than one file"),
                new Row("Signed by", GetSignatureText())
            };
            SetOptionalText("NotesText", ChosenUse == PackageUse.Tool ? ""
                : "Without the wrapper there is no dry run, no log and no check after the install, unless your files "
                    + "do that themselves. Only the exit code of your own script goes to " + systems.Names + ".");
        }

        private async Task<bool> KeepPlainChoices()
        {
            options = new PackageOptions
            {
                Use = ChosenUse, Name = GetText("Name"), Type = (string)Find<ComboBox>("TypeCombo").SelectedItem,
                AppName = GetText("AppName") == plain.AppName.Value ? "" : GetText("AppName"),
                AppVersion = GetText("AppVersion") == plain.Version.Value ? "" : GetText("AppVersion")
            };
            string build = FileStore.Combine(packages.GetGenerated(options.Type, options.Name), "Build");
            replacesBuild = await Task.Run(() => FileStore.FolderExists(build));
            options.Replace = replacesBuild;
            return true;
        }

        private IList<Row> GetPlainReview()
        {
            var rows = new List<Row>
            {
                new Row("App", GetText("AppName") + " " + GetText("AppVersion")),
                new Row("Package", options.Name + ", in " + options.Type),
                new Row("Used", options.Use == PackageUse.Tool ? "By packagers. It is never deployed"
                    : "Without the wrapper"),
                new Row("Files", plain.Files.Count + ", exactly as they are"),
                new Row("Signed by", GetSignatureText()),
                GetAddressRow(),
                new Row("Is made in", packages.GetGenerated(options.Type, options.Name)),
                new Row("Earlier build", replacesBuild ? "There is one. It will be replaced" : "None")
            };
            if (opened != null) { rows.Add(new Row("Started from", DescribeOrigin(opened))); }
            return rows;
        }
    }
}
