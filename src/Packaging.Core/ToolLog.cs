using System;
using System.IO;
using System.Linq;
using System.Text;

namespace Packaging
{
    /// <summary>
    /// The own log of the command line and the wizard, one file per run. It never holds the logs of packages.
    /// </summary>
    public sealed class ToolLog : IDisposable
    {
        private const string Prefix = "Packager-";
        private const int KeptLogs = 50;

        private readonly object writeLock = new object();
        private readonly string component;
        private readonly StreamWriter writer;
        private readonly DateTime start = DateTime.Now;

        /// <param name="folder">Folder for the logs. It is made when it is missing.</param>
        /// <param name="action">What this run does, for the file's name.</param>
        /// <param name="component">The program that writes, for each line.</param>
        public ToolLog(string folder, string action, string component)
        {
            this.component = component;
            Directory.CreateDirectory(folder);
            string name = Prefix + action + "-" + start.ToString("yyyyMMdd_HHmmss");
            FileStream file = OpenNew(folder, name);
            FilePath = file.Name;
            writer = new StreamWriter(file, new UTF8Encoding(false)) { AutoFlush = true };
            RemoveOldLogs(folder);
        }

        public string FilePath { get; }

        /// <summary>Why the log is not complete, or an empty text.</summary>
        public string Problem { get; private set; } = "";

        public void Write(string level, string message)
        {
            string line = SecretText.Hide(message).Replace("\r\n", " ").Replace('\n', ' ');
            try
            {
                // The wizard's window and its background work can both write.
                lock (writeLock)
                {
                    writer.WriteLine("{0:yyyy-MM-dd HH:mm:ss} [{1}] [{2}] {3}", DateTime.Now, level, component, line);
                }
            }
            catch (IOException error)
            {
                // A full disk must not stop the work halfway.
                Problem = error.Message;
            }
        }

        public void End(int exitCode)
        {
            string result = exitCode == 0 ? "Success" : "Failed";
            Write(exitCode == 0 ? "Success" : "Error", string.Format("End: {0}, exit code {1}, {2:0.0} seconds", result,
                exitCode, (DateTime.Now - start).TotalSeconds));
        }

        public void Dispose() => writer.Dispose();

        /// <summary>Another run can start in the same second, so each one takes the next number that is free.</summary>
        private static FileStream OpenNew(string folder, string name)
        {
            for (int number = 1; ; number++)
            {
                string path = Path.Combine(folder, name + (number == 1 ? "" : "-" + number) + ".log");
                try { return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read); }
                catch (IOException) when (File.Exists(path)) { /* Another run has this one. */ }
            }
        }

        private static void RemoveOldLogs(string folder)
        {
            foreach (FileInfo old in new DirectoryInfo(folder).GetFiles(Prefix + "*.log")
                .OrderByDescending(file => file.LastWriteTime).Skip(KeptLogs))
            {
                try { old.Delete(); }
                // Another run is still using it, or removes it too. The next run tries again.
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
            }
        }
    }
}
