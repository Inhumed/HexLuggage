using System.Diagnostics;

namespace Packaging.Installers
{
    /// <summary>Runs a program that unpacks a file. Never an installer.</summary>
    internal static class UnpackProgram
    {
        private const int TimeLimitMinutes = 15;

        /// <summary>Returns the program's exit code.</summary>
        public static int Run(string program, string arguments)
        {
            var start = new ProcessStartInfo
            {
                FileName = program,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardError = true
            };
            using (Process process = Process.Start(start))
            {
                // A question, for example for a password, then ends at once instead of waiting for nobody.
                process.StandardInput.Close();
                process.ErrorDataReceived += (sender, line) => { };
                process.BeginErrorReadLine();
                if (!process.WaitForExit(TimeLimitMinutes * 60 * 1000))
                {
                    process.Kill();
                    throw new InstallerException("Unpacking took longer than " + TimeLimitMinutes + " minutes.");
                }
                return process.ExitCode;
            }
        }
    }
}
