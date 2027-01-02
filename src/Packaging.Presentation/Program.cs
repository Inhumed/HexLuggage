using System.Runtime.InteropServices;

namespace Packaging.Presentation
{
    /// <summary>
    /// Asks Windows whether somebody presents or uses the full screen, and answers with its exit code.
    /// </summary>
    /// <remarks>
    /// Windows only answers in the user's own session, so a package that runs as SYSTEM starts this as the user. It reads
    /// nothing else, writes nothing and shows nothing. The tests compile it with Windows PowerShell, which knows C# 5.
    /// </remarks>
    internal static class Program
    {
        // Windows' own answers begin at 1.
        private const int NoAnswer = 0;

        [DllImport("shell32.dll")]
        private static extern int SHQueryUserNotificationState(out int state);

        private static int Main()
        {
            int state;
            return SHQueryUserNotificationState(out state) == 0 ? state : NoAnswer;
        }
    }
}
