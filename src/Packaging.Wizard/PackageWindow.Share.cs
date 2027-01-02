using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>
    /// Reserves the package that is open, keeps the packager's details, and moves choices to and from a file.
    /// </summary>
    internal sealed partial class PackageWindow
    {
        private const string DetailsPage = "Details";

        // Keeps others from building the package that is open here.
        private PackageLock reserved;
        // Why the opened package could not be reserved. Empty when it was.
        private string reserveProblem = "";
        // The package that the details page is about.
        private SavedPackage detailed;
        private PackageDetails details;

        private void RegisterShare()
        {
            foreach (string field in new[] { "Address", "FoundAddress" })
            {
                var button = Find<Button>("Open" + field + "Button");
                Find<TextBox>(field + "Box").TextChanged += delegate
                {
                    button.IsEnabled = PackageDetails.IsWebAddress(GetText(field));
                };
                button.Click += delegate { OpenAddress(GetText(field)); };
            }
            foreach (string page in new[] { "Source", UpdatePage })
            {
                var open = Find<Button>(page + "FromOpenButton");
                open.Click += delegate { OpenAddress((string)open.Tag); };
                Find<Button>(page + "FromCopyButton").Click += delegate { CopyAddress((string)open.Tag); };
            }
        }

        // ----- Where the installer comes from -----

        /// <summary>Opens the page in the browser. Only when somebody asks for it, never by itself.</summary>
        private void OpenAddress(string address)
        {
            // Only a web page, because the text can come from somebody else's file.
            if (!PackageDetails.IsWebAddress(address)) { return; }
            try
            {
                Process.Start(address);
            }
            // For example, when Windows has no browser set.
            catch (Exception error) when (error is Win32Exception || error is IOException)
            {
                ShowError("The address can't be opened", error);
            }
        }

        private void CopyAddress(string address)
        {
            try
            {
                Clipboard.SetText(address);
                ShowPageMessage(ResultState.Success, "Address copied", "Paste it where you need it.");
            }
            // Another program can hold the clipboard for a moment.
            catch (ExternalException error)
            {
                ShowError("The address was not copied. Try again", error);
            }
        }

        /// <summary>Shows on the page for a new installer where the last one came from.</summary>
        /// <param name="page">The page, "Source" or "Update".</param>
        /// <param name="known">The details of the package. Null hides this part.</param>
        internal void ShowWhereFrom(string page, PackageDetails known)
        {
            SetVisible(page + "FromPanel", known != null);
            if (known == null) { return; }
            bool hasAddress = known.Address.Length > 0;
            Find<TextBlock>(page + "FromText").Text = hasAddress ? "Get it from: " + known.Address
                : "No download address is saved yet. You can add it on step 2.";
            Find<Button>(page + "FromOpenButton").Tag = known.Address;
            SetVisible(page + "FromOpenButton", PackageDetails.IsWebAddress(known.Address));
            SetVisible(page + "FromCopyButton", hasAddress);
            SetOptionalText(page + "FromHelp", known.Instructions);
        }

        /// <summary>Fills step 2 with what is saved, or empties it for a new package.</summary>
        private void FillWhereFrom(PackageDetails known)
        {
            SetText("FoundAddress", known?.Address ?? "");
            SetText("FoundInstructions", known?.Instructions ?? "");
            SetHint("FoundFrom", known?.Address.Length > 0
                ? "Saved with the package. Change it when it is not right any more."
                : "Save it now, and the next update shows you or a colleague where to get the new installer.");
        }

        // ----- One person at a time -----

        /// <summary>
        /// Reserves a package and returns it as it is now. Runs in the background, so it must not touch the window.
        /// </summary>
        private SavedPackage Reserve(SavedPackage package)
        {
            if (reserved == null || !reserved.IsFor(packages, package.Type, package.Name) || !reserved.IsHeld)
            {
                Release();
                try
                {
                    reserved = PackageLock.Edit(packages, package.Type, package.Name);
                }
                // Also for someone who may only read the folder. Looking is still fine.
                catch (Exception error) when (IsExpected(error))
                {
                    reserveProblem = error.Message;
                }
            }
            return package.ReadAgain();
        }

        private void Release()
        {
            reserved?.Dispose();
            reserved = null;
            reserveProblem = "";
        }

        /// <summary>Says why this package can't be built under its own name now. Empty when it can.</summary>
        private string GetReserveProblem(string name, string type)
        {
            bool isSame = opened != null && opened.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                && opened.Type == type;
            return isSame && reserveProblem.Length > 0
                ? reserveProblem + " Open it again later, or enter another name to make a second package." : "";
        }

        // ----- Details -----

        /// <summary>The package whose details the menu opens: the one selected in the list or the checklist.</summary>
        private SavedPackage Described
        {
            get
            {
                if (!IsChecklist) { return Selected; }
                var list = Find<ListView>("Checklist");
                return list.SelectedItems.Count == 1 ? ((ChecklistRow)list.SelectedItem).Summary.Current : null;
            }
        }

        private async Task ShowDetails()
        {
            SavedPackage selected = Described;
            PackagesFolder folder = packages;
            detailed = selected;
            details = await Task.Run(() => PackageDetails.Read(folder, selected.Type, selected.Name));
            SetText("Address", details.Address);
            SetText("Instructions", details.Instructions);
            SetText("LatestVersion", details.LatestVersion);
            SetText("PackageNote", details.Note);
            SetHint("LatestVersion", "This package has " + selected.AppVersion + ". When you enter a newer one, the "
                + "list says that it is out.");
            ShowFieldProblem("LatestVersion", "");
            Find<TextBlock>("DetailsIntro").Text = "About " + selected.Name + ", for you and your colleagues. Nothing "
                + "here changes the package.";
            ShowAction(DetailsPage, "Package details", "_Save");
            if (details.Problem.Length > 0)
            {
                ShowPageMessage(ResultState.Warning, "The saved details can't be read",
                    details.Problem + " Saving replaces them.");
            }
        }

        /// <returns>Always null, because the first page says that it was saved.</returns>
        private async Task<WizardResult> SaveDetails()
        {
            if (!ShowFieldProblem("LatestVersion", PackageDetails.GetVersionProblem(GetText("LatestVersion"))))
            {
                return null;
            }
            details.Address = GetText("Address");
            details.Instructions = GetText("Instructions");
            details.LatestVersion = GetText("LatestVersion");
            details.Note = GetText("PackageNote");
            PackagesFolder folder = packages;
            try
            {
                await Task.Run(() => details.Save(folder, detailed.Type, detailed.Name));
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The details were not saved", error);
                return null;
            }
            ShowHome();
            ShowPageMessage(ResultState.Success, "Details saved", "They belong to " + detailed.Name
                + ". The package itself didn't change.");
            return null;
        }

        // ----- Choices in a file -----

        private async Task Export()
        {
            SavedPackage selected = GetSelected();
            string file = Browse.ForNewChoices(selected.Name + " " + selected.AppVersion);
            if (file == null) { return; }
            try
            {
                await Task.Run(() => FileStore.WriteText(file, selected.Export()));
                ShowPageMessage(ResultState.Success, "Choices saved", file + " holds everything you chose for "
                    + selected.Name + ", but not its installer.");
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The choices were not saved", error);
            }
        }

        private async Task Import()
        {
            string file = Browse.ForChoices();
            if (file == null) { return; }
            try
            {
                SavedPackage imported = await Task.Run(() => SavedPackage.Import(file));
                Log.Write("Info", "Choices read from " + file);
                ShowUpdate(imported);
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("These choices can't be used", error);
            }
        }

        /// <summary>
        /// Saves where the installer comes from. A package under a new name, or from a file, also starts with the
        /// other details it came with. Runs in the background, so it must not touch the window.
        /// </summary>
        private void KeepDetails(string type, string name, string address, string instructions,
            ICollection<string> warnings)
        {
            try
            {
                string lost = (opened?.Details ?? new PackageDetails())
                    .KeepSource(packages, type, name, address, instructions);
                if (lost.Length > 0) { warnings.Add(lost); }
            }
            // The package is fine without them.
            catch (Exception error) when (IsExpected(error))
            {
                warnings.Add("Its details were not saved: " + error.Message);
            }
        }
    }
}
