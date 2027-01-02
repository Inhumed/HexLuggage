using System;
using System.IO;
using System.Linq;
using System.Text;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;

namespace Packaging.Cli
{
    /// <summary>
    /// The command line of the packaging tool. Returns 0 when done, 1 when done with problems and 2 when it could not
    /// run.
    /// </summary>
    internal static class Program
    {
        private const int Done = 0;
        private const int CouldNotRun = 2;

        private static int Main(string[] arguments)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            if (arguments.Length == 0 || new[] { "help", "--help", "-h", "/?" }.Contains(arguments[0]))
            {
                Console.WriteLine(Help.Text);
                return arguments.Length == 0 ? CouldNotRun : Done;
            }
            string home = UserSettings.DefaultFolder;
            try
            {
                CommandLine line = CommandLine.Parse(arguments, Commands.Switches, Commands.ValueOptions);
                return Run(line, home);
            }
            catch (UsageException error)
            {
                return ReportUsage(error);
            }
        }

        private static int ReportUsage(UsageException error)
        {
            Console.Error.WriteLine(error.Message + ". Run 'packager help' to see every command.");
            return CouldNotRun;
        }

        private static int Run(CommandLine line, string home)
        {
            string toolFolder = AppDomain.CurrentDomain.BaseDirectory;
            var commands = new Commands(line, new UserSettings(home), toolFolder, Console.Out)
            {
                Scanner = new VirusScanner { Report = Console.Out.WriteLine }
            };
            Func<int> command = commands.Find(line.Command);
            using (var log = new ToolLog(Path.Combine(home, "Logs"), line.Command, "packager"))
            {
                // The values only, because an option can hold something that should not be in a log.
                log.Write("Info", string.Format("Start: packager {0}, Windows {1}, {2} {3}", ToolInfo.Version,
                    Environment.OSVersion.Version, line.Command, string.Join(" ", line.Values)));
                commands.WriteLog = log.Write;
                int code;
                try
                {
                    code = command();
                }
                catch (UsageException error)
                {
                    log.Write("Error", error.Message);
                    code = ReportUsage(error);
                }
                catch (Exception error) when (IsExpected(error))
                {
                    Console.Error.WriteLine("Error: " + LongPath.ShortenAll(error.Message));
                    log.Write("Error", error.Message);
                    code = CouldNotRun;
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine("Unexpected error: " + LongPath.ShortenAll(error.Message)
                        + " The log has the details.");
                    log.Write("Error", error.ToString());
                    code = CouldNotRun;
                }
                log.End(code);
                return code;
            }
        }

        private static bool IsExpected(Exception error)
        {
            return error is PackageException || error is InstallerException || error is IOException
                || error is UnauthorizedAccessException;
        }
    }
}
