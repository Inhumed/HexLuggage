using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Files;

namespace Packaging.LogCollector
{
    /// <summary>What the shared folder holds: for each PC its results, and when it was last heard of.</summary>
    internal sealed class SharedFolder
    {
        private const string FileName = "Results.json";
        private const string SeenName = "LastSeen.txt";
        private const long LargestFile = 20 * 1024 * 1024;
        // A shared folder answers many small questions faster when they are asked at the same time.
        private const int AtOnce = 8;

        private SharedFolder() { }

        public IReadOnlyList<RunResult> Results { get; private set; }
        /// <summary>For each PC, when its script last ran. In UTC.</summary>
        public IReadOnlyDictionary<string, DateTime> LastSeen { get; private set; }
        /// <summary>Files that could not be read, so the numbers are too low.</summary>
        public int Unreadable { get; private set; }

        /// <param name="path">The shared folder.</param>
        /// <param name="from">Results that are older are left out. In UTC.</param>
        /// <param name="log">Gets a line for each file that can't be read.</param>
        /// <param name="progress">Gets a line to show.</param>
        public static SharedFolder Read(string path, DateTime from, Action<string> log, Action<string> progress)
        {
            if (!FileStore.FolderExists(path))
            {
                throw new DirectoryNotFoundException("The shared folder " + path + " can't be reached.");
            }
            var found = new List<RunResult>();
            var seen = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            int unreadable = 0;
            int done = 0;
            string[] pcs = ListPcs(path).ToArray();
            void ReadPc(string pc)
            {
                string folder = FileStore.Combine(path, pc);
                var own = new List<RunResult>();
                int bad = 0;
                DateTime? last = null;
                void Try(Action read, string name)
                {
                    try { read(); }
                    catch (Exception error) when (error is IOException || error is UnauthorizedAccessException
                        || error is JsonException || error is InvalidDataException || error is FormatException)
                    {
                        bad++;
                        log("Warning: " + pc + "\\" + name + " can't be read: " + error.Message);
                    }
                }
                string[] collections = new string[0];
                Try(() => collections = ListCollections(folder).Where(collection =>
                    // One day more, because the name has the PC's own time.
                    GetTime(collection).AddDays(1) >= from).ToArray(), "");
                foreach (string collection in collections)
                {
                    Try(() => own.AddRange(ReadFile(FileStore.Combine(folder, collection + "\\" + FileName), pc)),
                        collection);
                }
                Try(() => last = ReadSeen(FileStore.Combine(folder, SeenName)), SeenName);
                lock (found)
                {
                    found.AddRange(own);
                    unreadable += bad;
                    // Without the file, its newest collection says at least that much.
                    DateTime? newest = last ?? collections.Select(name => (DateTime?)GetTime(name)).Max();
                    if (newest != null) { seen[pc] = newest.Value; }
                    done++;
                    if (done % 50 == 0) { progress("Read " + done + " of " + pcs.Length + " PCs"); }
                }
            }
            progress("Reading the results of " + pcs.Length + " PCs");
            Parallel.ForEach(pcs, new ParallelOptions { MaxDegreeOfParallelism = AtOnce }, ReadPc);
            return new SharedFolder
            {
                Results = found.Where(result => result.Time >= from).GroupBy(result => result.Identity)
                    .Select(group => group.First()).OrderBy(result => result.Time).ToList(),
                LastSeen = seen, Unreadable = unreadable
            };
        }

        private static IEnumerable<string> ListPcs(string path)
        {
            return FileStore.ListFolders(path).Where(name => Regex.IsMatch(name, @"^[\w-]{1,63}$"));
        }

        /// <summary>The collections of a PC. One that isn't finished has another name.</summary>
        private static IEnumerable<string> ListCollections(string folder)
        {
            return FileStore.ListFolders(folder).Where(name => TryGetTime(name, out _));
        }

        private static bool TryGetTime(string name, out DateTime time)
        {
            return DateTime.TryParseExact(name, "yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out time);
        }

        private static DateTime GetTime(string name) => TryGetTime(name, out DateTime time) ? time
            : throw new FormatException(name);

        private static IEnumerable<RunResult> ReadFile(string file, string pc)
        {
            if (FileStore.GetSize(file) > LargestFile) { throw new InvalidDataException("It is too large"); }
            var data = JsonConvert.DeserializeObject<JObject>(FileStore.ReadText(file), new JsonSerializerSettings
            {
                // Without this, the reader turns a time into another kind of value.
                DateParseHandling = DateParseHandling.None
            });
            if (!(data?["results"] is JArray results)) { throw new InvalidDataException("It holds no results"); }
            return results.Select(result => RunResult.Read(result, pc)).ToList();
        }

        private static DateTime? ReadSeen(string file)
        {
            if (!FileStore.FileExists(file)) { return null; }
            if (FileStore.GetSize(file) > 100) { throw new InvalidDataException("It is too large"); }
            return DateTime.ParseExact(FileStore.ReadText(file).Trim(), "yyyy-MM-ddTHH:mm:ssZ",
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        }

        /// <summary>The collections that are older than a day, as PC\name.</summary>
        public static IReadOnlyList<string> ListOlder(string path, DateTime before)
        {
            return ListPcs(path).SelectMany(pc => ListCollections(FileStore.Combine(path, pc))
                .Where(name => GetTime(name) < before).Select(name => pc + "\\" + name)).ToList();
        }

        /// <summary>Deletes one collection. Anything else in its folder makes it stay.</summary>
        public static void Delete(string path, string collection)
        {
            string folder = FileStore.Combine(path, collection);
            string[] files = FileStore.ListFilesIn(folder).ToArray();
            if (files.Any(file => file != FileName) || FileStore.ListFolders(folder).Count > 0)
            {
                throw new InvalidDataException("It holds something else than " + FileName);
            }
            FileStore.DeleteFolder(folder);
        }
    }
}
