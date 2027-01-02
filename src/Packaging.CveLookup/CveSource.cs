using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Packaging.CveLookup
{
    /// <summary>
    /// Asks the two public lists. Only the words to search for leave the PC: never a version, and nothing about the PC.
    /// </summary>
    internal class CveSource
    {
        public const string NvdAddress = "https://services.nvd.nist.gov/rest/json/cves/2.0";
        public const string AttackedAddress =
            "https://www.cisa.gov/sites/default/files/feeds/known_exploited_vulnerabilities.json";

        private const int MostEntries = 2000;
        // NVD asks programs without a key to wait six seconds between questions, and refuses more than five in thirty.
        private static readonly TimeSpan Pause = TimeSpan.FromSeconds(6.5);
        private static readonly TimeSpan[] Waits = { TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(35) };

        private readonly Action<string> log;
        private Stopwatch sinceLast;

        /// <param name="log">Gets lines for the tool's log.</param>
        public CveSource(Action<string> log) => this.log = log;

        /// <summary>Every entry of NVD that has all of these words somewhere.</summary>
        /// <exception cref="IOException">There was no usable answer.</exception>
        public IReadOnlyList<JObject> Search(string words, Action<string> progress)
        {
            var entries = new List<JObject>();
            for (int total = 1; entries.Count < total;)
            {
                progress("Asking about " + words + (entries.Count > 0 ? ", " + entries.Count + " of " + total : ""));
                string address = NvdAddress + "?keywordSearch=" + Uri.EscapeDataString(words) + "&resultsPerPage="
                    + MostEntries + "&startIndex=" + entries.Count;
                JObject page = ReadPage(address, progress);
                List<JObject> found = (page["vulnerabilities"] as JArray)?.Select(item => item["cve"]).OfType<JObject>()
                    .Select(CveEntry.Shorten).ToList();
                total = (int?)page["totalResults"] ?? -1;
                // Without this check, a changed answer would look like a product without holes.
                if (found == null || total < 0 || found.Count == 0 && entries.Count < total)
                {
                    throw new IOException("NVD gave an answer that this plugin doesn't know.");
                }
                entries.AddRange(found);
            }
            log("Asked NVD about \"" + words + "\": " + entries.Count + " entries");
            return entries;
        }

        /// <summary>The numbers of all holes that are attacked in real life. Our products are not sent.</summary>
        /// <exception cref="IOException">There was no usable answer.</exception>
        public HashSet<string> ListAttacked()
        {
            IEnumerable<string> numbers = (ReadJson(AttackedAddress)["vulnerabilities"] as JArray)?
                .Select(item => (string)item["cveID"]).Where(number => number != null);
            var found = new HashSet<string>(numbers ?? new string[0]);
            if (found.Count == 0) { throw new IOException("CISA gave an answer that this plugin doesn't know."); }
            log("Got CISA's list: " + found.Count + " entries");
            return found;
        }

        private JObject ReadPage(string address, Action<string> progress)
        {
            for (int attempt = 0; ; attempt++)
            {
                if (sinceLast != null && sinceLast.Elapsed < Pause) { Wait(Pause - sinceLast.Elapsed); }
                try { return ReadJson(address); }
                catch (BusyException error) when (attempt < Waits.Length)
                {
                    log("Warning: " + error.Message + " Trying again in " + Waits[attempt].TotalSeconds + " seconds.");
                    progress("NVD is busy. Trying again in " + Waits[attempt].TotalSeconds + " seconds");
                    Wait(Waits[attempt]);
                }
                finally { sinceLast = Stopwatch.StartNew(); }
            }
        }

        private JObject ReadJson(string address)
        {
            try { return JObject.Parse(Read(address)); }
            catch (JsonException error)
            {
                // A company's web filter can answer with a page of its own.
                throw new IOException(new Uri(address).Host + " didn't answer with data. " + error.Message, error);
            }
        }

        protected virtual void Wait(TimeSpan time) => Thread.Sleep(time);

        /// <exception cref="IOException">There was no answer. BusyException when asking later can help.</exception>
        protected virtual string Read(string address)
        {
            var request = (HttpWebRequest)WebRequest.Create(address);
            request.UserAgent = "PackagingTool";
            request.Accept = "application/json";
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            request.Timeout = request.ReadWriteTimeout = 120000;
            // Many companies only let people out who sign in with their Windows account.
            if (request.Proxy != null) { request.Proxy.Credentials = CredentialCache.DefaultNetworkCredentials; }
            try
            {
                using (WebResponse response = request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream())) { return reader.ReadToEnd(); }
            }
            catch (WebException error)
            {
                string host = request.RequestUri.Host;
                int code = (int?)(error.Response as HttpWebResponse)?.StatusCode ?? 0;
                error.Response?.Dispose();
                string text = host + (code > 0 ? " refused with code " + code + "."
                    : " didn't answer. " + error.Message);
                // NVD says 403 or 429 when somebody asks too often, also from the same company.
                bool isBusy = code == 403 || code == 429 || code >= 500 || error.Status == WebExceptionStatus.Timeout;
                throw isBusy ? new BusyException(text, error) : new IOException(text, error);
            }
        }
    }

    /// <summary>The list may answer a little later.</summary>
    internal sealed class BusyException : IOException
    {
        public BusyException(string message, Exception cause = null) : base(message, cause) { }
    }
}
