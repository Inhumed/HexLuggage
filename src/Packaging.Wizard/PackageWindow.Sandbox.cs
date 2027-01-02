using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>
    /// Tests a package, or asks an installer for its help, in Windows Sandbox. Never on this PC itself.
    /// </summary>
    internal sealed partial class PackageWindow
    {
        private readonly SandboxRun sandbox;

        private void ShowTest()
        {
            if (!IsSandboxReady("Test it on a test PC instead, with the commands in the package's README.")) { return; }
            SavedPackage package = Selected;
            bool repairs = package.CanRepair;
            ShowConfirm("Test in Windows Sandbox", "_Start test", "Windows Sandbox is a clean copy of Windows that "
                + "forgets everything when you close it. Nothing is installed on your own PC.", new List<Row>
                {
                    new Row("Package", package.Name + " " + package.AppVersion),
                    new Row("What it does", "Dry run, install, detect" + (repairs ? ", repair" : "")
                        + ", uninstall, and detect again"),
                    new Row("Network", "None. The package has all its files. An app that has to sign in can't be "
                        + "tested here"),
                    new Row("Not the same", "Deployment tools use the SYSTEM account, and the sandbox uses an "
                        + "administrator. So test it on a test PC too"),
                    new Row("Afterwards", "The sandbox stays open. Close its window when you have seen enough")
                }, () => RunSandbox("Testing the package", "Installing and removing " + package.Name
                    + " in Windows Sandbox. This can take many minutes.",
                    stop => DescribeTest(package.Name, sandbox.TestPackage(package, package.PackageFolder, stop))));
        }

        private void ShowAskHelp()
        {
            if (!IsSandboxReady("Start it with /? on a test PC instead. Never on your own PC, because an installer may "
                + "start to install.")) { return; }
            string path = Browse.ForInstallers(onlyOne: true).FirstOrDefault();
            if (path == null) { return; }
            if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                ShowPageMessage(ResultState.Info, "Only an EXE can be asked", "Every MSI takes the same arguments. "
                    + "Find arguments lists the properties of this one.");
                return;
            }
            ShowConfirm("Ask an installer for its help", "_Ask it", "It is started in Windows Sandbox, a copy of "
                + "Windows that forgets everything when it closes. An installer may ignore the question and start to "
                + "install, so it never runs on your own PC.", new List<Row>
                {
                    new Row("File", path),
                    new Row("It is asked with", "/?, /help, -h and --help, until it answers"),
                    new Row("Network", "None"),
                    new Row("Takes", "One to three minutes. The sandbox closes by itself")
                }, () => RunSandbox("Asking the installer", "Starting " + Path.GetFileName(path)
                    + " in Windows Sandbox", stop => DescribeHelp(Path.GetFileName(path),
                        sandbox.ReadHelp(path, stop))));
        }

        private bool IsSandboxReady(string otherwise)
        {
            string problem = SandboxRun.GetProblem();
            if (problem.Length == 0) { return true; }
            ShowPageMessage(ResultState.Warning, "Windows Sandbox can't be used now", problem + " " + otherwise);
            return false;
        }

        private async Task<WizardResult> RunSandbox(string title, string text,
            Func<CancellationToken, WizardResult> work)
        {
            try
            {
                return await RunInBackground(title, text, true, work);
            }
            catch (OperationCanceledException)
            {
                return new WizardResult(ResultState.Info, "You stopped the test",
                    "Close the window of Windows Sandbox if it is still open. Nothing on your own PC was changed.");
            }
            catch (Exception error) when (IsExpected(error))
            {
                return new WizardResult(ResultState.Error, "Windows Sandbox didn't finish", error.Message)
                {
                    NextStep = "Close the window of Windows Sandbox if it is still open, and try again.",
                    Code = ErrorCodes.Get(error)
                };
            }
        }

        // Runs in the background, so it must not touch the window.
        private WizardResult DescribeTest(string name, SandboxResult result)
        {
            builtFolder = result.Folder;
            return GetTestResult(name, result);
        }

        internal static WizardResult GetTestResult(string name, SandboxResult result)
        {
            if (result.Error.Length > 0)
            {
                return new WizardResult(ResultState.Error, name + " couldn't be tested", result.Error);
            }
            List<string> lines = result.Steps.Select(step => (step.Passed ? "Passed: " : "Failed: ") + step.Title
                + ", exit code " + step.ExitCode + (step.Passed ? "" : " instead of " + step.Expected) + ", "
                + step.Seconds + " seconds").ToList();
            lines.Add("");
            lines.Add(result.Apps.Count == 0 ? "Windows lists no new app after the install."
                : "Windows lists after the install:");
            lines.AddRange(result.Apps.Select(app => string.Join(", ", new[] { app.Name, app.Version, app.Publisher }
                .Where(part => part.Length > 0))));
            bool passed = result.Steps.Count > 0 && result.Steps.All(step => step.Passed);
            return new WizardResult(passed ? ResultState.Success : ResultState.Error,
                name + (passed ? " passed the test in Windows Sandbox" : " failed the test in Windows Sandbox"),
                string.Join(Environment.NewLine, lines))
            {
                NextStep = passed ? "Test it on a test PC as SYSTEM too, then publish it."
                    : "Open folder has the logs of the package. The exit codes are explained under Help."
            };
        }

        internal static WizardResult DescribeHelp(string name, SandboxResult result)
        {
            if (result.Error.Length > 0)
            {
                return new WizardResult(ResultState.Error, name + " couldn't be asked", result.Error);
            }
            HelpAnswer answer = result.Tries.FirstOrDefault(entry => entry.IsHelp);
            if (answer != null)
            {
                return new WizardResult(ResultState.Success, name + " answered to " + answer.Argument, answer.Text)
                {
                    NextStep = "Copy details keeps the text. Enter the silent arguments in step 3, and test the "
                        + "package."
                };
            }
            answer = result.Tries.FirstOrDefault(entry => entry.Text.Length > 0);
            return new WizardResult(ResultState.Warning, name + " gave no help", answer == null
                ? "It showed nothing. It may still accept arguments."
                : "It showed this, which names no arguments:" + Environment.NewLine + answer.Text)
            {
                NextStep = "Look for its silent arguments on the website of its maker."
            };
        }
    }
}
