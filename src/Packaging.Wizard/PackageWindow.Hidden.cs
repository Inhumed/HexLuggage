using System;
using System.Collections.Generic;
using System.Security;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>The page that hides a value for a package's own script. Nothing here ever shows a value.</summary>
    internal sealed partial class PackageWindow
    {
        private const string HiddenPage = "Hidden";

        private static readonly string[] HiddenFields =
        {
            "HiddenFolder", "HiddenName", "HiddenValue", "HiddenAgain", "HiddenFile"
        };

        private void RegisterHidden()
        {
            Find<Button>("BrowseHiddenFolderButton").Click += delegate
            {
                Browse.ForFolder(Find<TextBox>("HiddenFolderBox"));
            };
            Find<Button>("BrowseHiddenFileButton").Click += delegate
            {
                Browse.ForText(Find<TextBox>("HiddenFileBox"));
            };
            Find<TextBox>("HiddenFolderBox").TextChanged += delegate { ListHidden(); };
            Find<Button>("TestHiddenButton").Click += async delegate { await TestHidden(); };
            Find<Button>("CopyHiddenButton").Click += delegate { CopyHiddenLines(); };
            WhenChanged("HiddenFileRadio", isChecked =>
            {
                SetVisible("HiddenFilePanel", isChecked);
                SetVisible("HiddenTypePanel", !isChecked);
            });
        }

        /// <summary>Takes away what an earlier button said, so it isn't read as the answer to this one.</summary>
        private void ClearHiddenProblems()
        {
            foreach (string field in HiddenFields) { ShowFieldProblem(field, ""); }
            SetVisible("MessageBar", false);
        }

        private void ShowHidden()
        {
            ClearHiddenProblems();
            SetText("HiddenName", "");
            SetText("HiddenFile", "");
            ClearHidden();
            Find<RadioButton>("HiddenTypeRadio").IsChecked = true;
            ShowAction(HiddenPage, "Secret files", "_Hide the value");
            ListHidden();
        }

        private void ClearHidden()
        {
            Find<PasswordBox>("HiddenValueBox").Clear();
            Find<PasswordBox>("HiddenAgainBox").Clear();
        }

        private string HiddenFolder => GetText("HiddenFolder").Trim('"');

        /// <summary>Says under the folder which values are in it already.</summary>
        private async void ListHidden()
        {
            string folder = HiddenFolder;
            string text = "";
            try
            {
                text = await Task.Run(() =>
                {
                    if (folder.Length == 0 || !FileStore.FolderExists(folder)) { return ""; }
                    IReadOnlyList<string> names = HiddenValues.ListNames(folder);
                    return names.Count == 0 ? "Nothing is hidden here yet."
                        : "Hidden here already: " + string.Join(", ", names);
                });
            }
            catch (Exception error) when (IsExpected(error))
            {
                text = error.Message;
            }
            if (folder != HiddenFolder) { return; }
            SetHint("HiddenFolder", text.Length > 0 ? text
                : "The folder that you choose in step 1 of a new package. It gets two files, " + HiddenValues.ValuesName
                    + " and " + HiddenValues.KeyName + ".");
        }

        private bool CheckHiddenFolder()
        {
            string folder = HiddenFolder;
            return ShowFieldProblem("HiddenFolder", folder.Length > 0 && FileStore.FolderExists(folder) ? ""
                : "There is no such folder. Choose the one that holds the installer.");
        }

        /// <returns>Always null, because the page itself says what happened.</returns>
        private async Task<WizardResult> HideValue()
        {
            ClearHiddenProblems();
            bool isTyped = IsChecked("HiddenTypeRadio");
            SecureString typed = Find<PasswordBox>("HiddenValueBox").SecurePassword;
            string folder = HiddenFolder;
            string name = GetText("HiddenName");
            string file = GetText("HiddenFile").Trim('"');
            bool isGood = CheckHiddenFolder();
            isGood &= ShowFieldProblem("HiddenName", HiddenValues.GetNameProblem(name));
            isGood &= ShowFieldProblem("HiddenValue", isTyped && typed.Length == 0 ? "Enter the value to hide." : "");
            isGood &= ShowFieldProblem("HiddenAgain", isTyped && !IsTypedTwice()
                ? "The two are not the same. You can't look at the value later, so enter it again." : "");
            isGood &= ShowFieldProblem("HiddenFile", !isTyped && file.Length == 0 ? "Choose a text file." : "");
            if (!isGood) { return null; }
            try
            {
                await Task.Run(() =>
                {
                    using (SecureString value = isTyped ? typed : HiddenValues.ReadFile(file))
                    {
                        HiddenValues.Save(folder, name, value);
                    }
                });
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The value was not hidden", error);
                return null;
            }
            ClearHidden();
            ListHidden();
            ShowPageMessage(ResultState.Success, name + " was hidden", "Now copy the lines for your script. Then make "
                + "a package of this folder and add the script on the tab Extra steps. The package removes the two "
                + "files from the PC after each real run.");
            return null;
        }

        private bool IsTypedTwice()
        {
            return Find<PasswordBox>("HiddenValueBox").Password == Find<PasswordBox>("HiddenAgainBox").Password;
        }

        private async Task TestHidden()
        {
            ClearHiddenProblems();
            if (!CheckHiddenFolder()) { return; }
            string folder = HiddenFolder;
            try
            {
                IReadOnlyList<string> names = await Task.Run(() => HiddenValues.ListNames(folder));
                IReadOnlyList<string> wrong = await Task.Run(() => HiddenValues.FindUnreadable(folder));
                if (names.Count == 0) { ShowPageMessage(ResultState.Info, "Nothing is hidden in this folder", ""); }
                else if (wrong.Count == 0)
                {
                    ShowPageMessage(ResultState.Success, "Every hidden value opens", string.Join(", ", names));
                }
                else
                {
                    ShowPageMessage(ResultState.Error, "Not every hidden value opens", "The key doesn't fit these: "
                        + string.Join(", ", wrong) + ". Hide them again.");
                }
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The hidden values can't be tested", error);
            }
        }

        private void CopyHiddenLines()
        {
            ClearHiddenProblems();
            string name = GetText("HiddenName");
            if (!ShowFieldProblem("HiddenName", HiddenValues.GetNameProblem(name))) { return; }
            try
            {
                Clipboard.SetText(HiddenValues.GetScript(name));
                ShowPageMessage(ResultState.Success, "Lines copied",
                    "Paste them into your PowerShell script. They read " + name + " when the package runs.");
            }
            // Another program can hold the clipboard for a moment.
            catch (System.Runtime.InteropServices.ExternalException error)
            {
                ShowError("The lines were not copied. Try again", error);
            }
        }
    }
}
