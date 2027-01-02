using System;
using System.IO;
using System.Text.RegularExpressions;
using Packaging.Files;

namespace Packaging.ImportPackages
{
    /// <summary>What is in a script, only to show it. This never runs one.</summary>
    internal sealed class ScriptText
    {
        private const long Largest = 1024 * 1024;

        // The newer names have ADT in them. The others are from PSADT 3.
        private const string PsadtNames = @"\b[a-z]+-ADT[a-z]+|\b(Execute-(Process|MSI)|Show-(Installation|Welcome)\w*"
            + @"|Remove-MSIApplications|Show-BalloonTip|Write-Log)\b|\$(dirFiles|dirSupportFiles|deploymentType"
            + @"|deployAppScript\w*|adtSession|appDeployToolkit\w*)\b";

        private ScriptText(string shown, bool usesPsadt)
        {
            Shown = shown;
            UsesPsadt = usesPsadt;
        }

        public string Shown { get; }
        public bool UsesPsadt { get; }

        public static ScriptText Read(string path)
        {
            try
            {
                // Without a folder, nobody knows where it is.
                if (!Regex.IsMatch(path, @"^([a-z]:[\\/]|\\\\)", RegexOptions.IgnoreCase)
                    || !FileStore.FileExists(path))
                {
                    return new ScriptText("The script is not there, so its text can't be shown.", false);
                }
                if (FileStore.GetSize(path) > Largest) { return new ScriptText("The script is too large to show.",
                    false); }
                string text = FileStore.ReadText(path);
                return new ScriptText(text, Regex.IsMatch(text, PsadtNames, RegexOptions.IgnoreCase));
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException
                || error is ArgumentException || error is NotSupportedException)
            {
                return new ScriptText("The script can't be read: " + error.Message, false);
            }
        }
    }
}
