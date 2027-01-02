using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Plugins
{
    /// <summary>
    /// Runs a plugin once, as a program of its own. It reads one question as JSON and writes its answers as lines of
    /// JSON, so whatever goes wrong in it stays outside this tool.
    /// </summary>
    internal sealed class PluginProcess
    {
        // Far more than a page needs. A plugin with a lot to give writes a file.
        private const int MostOutput = 2 * 1024 * 1024;
        private const int MostLogged = 64 * 1024;
        private const int GraceMilliseconds = 5000;

        private readonly Plugin plugin;
        private readonly Action<string, string> log;

        /// <param name="plugin">The plugin, already checked.</param>
        /// <param name="log">Gets the level and the text of each line that the plugin writes beside its answers.</param>
        public PluginProcess(Plugin plugin, Action<string, string> log)
        {
            this.plugin = plugin;
            this.log = log;
        }

        /// <summary>
        /// Whether Stop ended it before it could finish, so a window that belongs to Windows may still be open.
        /// </summary>
        public bool WasCutOff { get; private set; }

        /// <summary>Asks one question and waits for the final answer.</summary>
        /// <param name="question">What the plugin has to do now.</param>
        /// <param name="progress">Gets a line to show while it works. Runs on another thread.</param>
        /// <param name="stop">Ends the plugin with everything it started.</param>
        public PluginAnswer Ask(JObject question, Action<string> progress, CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            using (var job = new ProcessJob())
            using (Process process = Start(job))
            {
                Task writing = Task.Run(() => WriteQuestion(process, question));
                Task errors = Task.Run(() => ReadLines(process.StandardError, MostLogged, true, line =>
                {
                    Note(line);
                    return true;
                }));
                PluginAnswer answer = null;
                Task<bool> reading = Task.Run(() => ReadLines(process.StandardOutput, MostOutput, false, line =>
                {
                    answer = ReadLine(line, progress);
                    return answer == null;
                }));
                try
                {
                    WaitForAnswer(process, job, reading, stop);
                    // A stopped plugin can leave half a line, and then that is no error.
                    stop.ThrowIfCancellationRequested();
                    if (!reading.GetAwaiter().GetResult())
                    {
                        throw new PackageException(plugin.Name + " wrote too much, so it was stopped.");
                    }
                    if (!process.WaitForExit(GraceMilliseconds))
                    {
                        Note("It was still running after its last answer, so it was ended.");
                    }
                }
                finally
                {
                    // Every way out goes through here, also Stop and the time limit.
                    job.End();
                    if (!job.WaitUntilEmpty(GraceMilliseconds))
                    {
                        Note("Warning: It was ended, but it or a program that it started may still run.");
                    }
                    process.WaitForExit(GraceMilliseconds);
                    Task.WaitAll(new[] { writing, errors }, GraceMilliseconds);
                }
                if (answer != null) { return answer; }
                throw new PackageException(plugin.Name + " ended without an answer, with exit code " + process.ExitCode
                    + ". The log has what it wrote.");
            }
        }

        /// <summary>Waits for the final answer, or until the plugin ended without one.</summary>
        private void WaitForAnswer(Process process, ProcessJob job, Task reading, CancellationToken stop)
        {
            const int partMilliseconds = 200;
            int waitedAfterEnd = 0;
            Stopwatch stopping = null;
            while (Task.WaitAny(new[] { reading }, partMilliseconds) < 0)
            {
                if (stop.IsCancellationRequested && stopping == null)
                {
                    stopping = Stopwatch.StartNew();
                    PluginStop.Ask(process.Id);
                }
                else if (stopping != null)
                {
                    bool isFinishing = !process.HasExited && PluginStop.IsFinishing(process.Id);
                    if (isFinishing && stopping.ElapsedMilliseconds < GraceMilliseconds) { continue; }
                    if (isFinishing && !WasCutOff)
                    {
                        WasCutOff = true;
                        Note("Warning: It did not finish in time after Stop, so it was ended. A window of Windows may "
                            + "still be open.");
                    }
                    job.End();
                }
                if (!process.HasExited) { continue; }
                waitedAfterEnd += partMilliseconds;
                // Something that it started still runs and holds its output open, so there would be no end.
                if (waitedAfterEnd > GraceMilliseconds) { job.End(); }
            }
        }

        private Process Start(ProcessJob job)
        {
            string file = FileStore.Combine(plugin.Folder, plugin.Manifest.Run);
            bool isScript = file.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase);
            var start = new ProcessStartInfo
            {
                FileName = isScript ? FileStore.Combine(Environment.SystemDirectory,
                    @"WindowsPowerShell\v1.0\powershell.exe") : file,
                // Nothing is ever signed, and the fingerprint was just checked. So the PC's rule for scripts, which
                // would ask for a signature, doesn't count here.
                Arguments = isScript
                    ? "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + file + "\"" : "",
                WorkingDirectory = plugin.Folder,
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false)
            };
            // A module path from PowerShell 7 would make Windows PowerShell load the wrong modules.
            if (isScript) { start.EnvironmentVariables.Remove("PSModulePath"); }
            AvoidByteOrderMark();
            Process process;
            try { process = Process.Start(start); }
            catch (Win32Exception error)
            {
                throw new PackageException(plugin.Name + " could not be started: " + error.Message, error);
            }
            try { job.Add(process); }
            catch (Win32Exception error)
            {
                // It may be done already. Otherwise it could not be stopped later, so it may not go on.
                if (process.WaitForExit(100)) { return process; }
                process.Kill();
                process.Dispose();
                throw new PackageException(plugin.Name + " could not be started: " + error.Message, error);
            }
            return process;
        }

        /// <summary>
        /// In a console window that uses UTF-8, .NET Framework would put a byte order mark before the question.
        /// </summary>
        private static void AvoidByteOrderMark()
        {
            if (Console.InputEncoding.GetPreamble().Length > 0) { Console.InputEncoding = new UTF8Encoding(false); }
        }

        private void WriteQuestion(Process process, JObject question)
        {
            // Only ASCII, so that every program reads it well, whatever code page it uses.
            string text = JsonConvert.SerializeObject(question, Formatting.None, new JsonSerializerSettings
            {
                StringEscapeHandling = StringEscapeHandling.EscapeNonAscii
            });
            try
            {
                byte[] data = Encoding.ASCII.GetBytes(text + "\n");
                Stream input = process.StandardInput.BaseStream;
                input.Write(data, 0, data.Length);
                input.Flush();
                process.StandardInput.Close();
            }
            // It ended without reading all of it. Its answer says whether that matters.
            catch (Exception error) when (error is IOException || error is ObjectDisposedException)
            {
                Note("It did not read its whole question.");
            }
        }

        /// <summary>Reads whole lines until the end, or until the line that says to stop.</summary>
        /// <param name="reader">What the plugin writes.</param>
        /// <param name="most">How many characters are used.</param>
        /// <param name="skipsRest">Reads on after that without using it, so that the plugin doesn't get stuck.</param>
        /// <param name="use">Gets each line. Returns false to stop.</param>
        /// <returns>False when there was more than allowed.</returns>
        private static bool ReadLines(StreamReader reader, int most, bool skipsRest, Func<string, bool> use)
        {
            var line = new StringBuilder();
            var block = new char[4096];
            long total = 0;
            int count;
            while ((count = reader.Read(block, 0, block.Length)) > 0)
            {
                total += count;
                if (total > most && !skipsRest) { return false; }
                if (total > most) { continue; }
                foreach (char letter in block.Take(count))
                {
                    if (letter != '\n') { line.Append(letter); continue; }
                    string text = line.ToString();
                    line.Clear();
                    if (!use(text)) { return true; }
                }
            }
            if (line.Length > 0) { use(line.ToString()); }
            return true;
        }

        /// <summary>Returns the final answer, or null for progress and for text that is no answer.</summary>
        private PluginAnswer ReadLine(string line, Action<string> progress)
        {
            string text = line.Trim('\uFEFF', '\r', ' ', '\t');
            if (!text.StartsWith("{", StringComparison.Ordinal))
            {
                // Such as what a program that it started prints.
                if (text.Length > 0) { Note(text); }
                return null;
            }
            PluginAnswer answer = PluginAnswer.Read(text, plugin.Name);
            if (answer.Kind != PluginAnswerKind.Progress) { return answer; }
            progress(answer.Text);
            return null;
        }

        private void Note(string line)
        {
            string text = SecretText.Hide(line.Trim());
            if (text.Length == 0) { return; }
            string level = new[] { "Warning", "Error" }.FirstOrDefault(name =>
                text.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase));
            log(level ?? "Info", plugin.Id + ": " + (level == null ? text : text.Substring(level.Length + 1).Trim()));
        }
    }
}
