using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;
using Packaging.SignIn;

namespace Packaging.HexHerald
{
    /// <summary>
    /// Reads the apps from Intune through Microsoft Graph. It only ever asks with GET, so it can't change anything. All
    /// names of Microsoft Graph are in this class and in IntuneApp.
    /// </summary>
    internal class IntuneSite
    {
        private const string Permission = "DeviceManagementApps.Read.All";
        private const string Host = "graph.microsoft.com";
        // The preview version, because the normal one doesn't have the version of an app.
        private const string FirstPage = "https://" + Host + "/beta/deviceAppManagement/mobileApps";
        private const string Win32App = "#microsoft.graph.win32LobApp";
        private const int MostPages = 500;

        private readonly Action<string> log;

        public IntuneSite(Action<string> log) => this.log = log;

        /// <exception cref="NotDoneException">Nobody is signed in now.</exception>
        public virtual string SignIn(HeraldSettings settings, bool canAsk, out string account)
        {
            return WorkAccount.SignIn(settings.ClientId, settings.Tenant, Permission, canAsk, log, out account);
        }

        /// <summary>
        /// Reads every page. A part of the list would make the other apps look missing, so it is all or none.
        /// </summary>
        /// <param name="token">From the sign-in.</param>
        /// <param name="progress">Gets a line to show.</param>
        /// <param name="others">Gets the number of apps of other kinds, such as those for phones.</param>
        /// <exception cref="IOException">The list is not complete.</exception>
        public IReadOnlyList<IntuneApp> ReadApps(string token, Action<string> progress, out int others)
        {
            var apps = new Dictionary<string, IntuneApp>();
            var otherIds = new HashSet<string>();
            var asked = new HashSet<string>();
            string address = FirstPage;
            while (address.Length > 0)
            {
                if (!asked.Add(address) || asked.Count > MostPages)
                {
                    throw new IOException("Microsoft Graph's list of apps doesn't end.");
                }
                JObject page = ReadPage(address, token, progress);
                foreach (JObject app in page["value"].Cast<JObject>())
                {
                    if (string.IsNullOrEmpty((string)app["id"])) { throw new IOException("An app has no ID."); }
                    // An app that somebody changes while we read can come twice.
                    if ((string)app["@odata.type"] == Win32App) { apps[(string)app["id"]] = IntuneApp.Read(app); }
                    else { otherIds.Add((string)app["id"]); }
                }
                progress("Read " + (apps.Count + otherIds.Count) + " apps");
                address = GetNext((string)page["@odata.nextLink"] ?? "");
            }
            others = otherIds.Count;
            return apps.Values.ToList();
        }

        protected virtual void Wait(TimeSpan time) => Thread.Sleep(time);

        /// <exception cref="IOException">There was no answer.</exception>
        protected virtual WebAnswer Get(string address, string token)
        {
            return PluginWeb.Ask("GET", address, "Bearer " + token, null);
        }

        private JObject ReadPage(string address, string token, Action<string> progress)
        {
            WebAnswer answer = PluginWeb.AskPatiently(() => Get(address, token), "Microsoft", Wait, progress);
            if (!answer.IsGood)
            {
                string problem = WorkAccount.Describe(answer);
                log("Warning: " + problem);
                throw new IOException(problem + (answer.Code == 403 ? " Your account may not read the apps, or nobody "
                    + "agreed to this plugin's permission." : ""));
            }
            try
            {
                JObject page = JObject.Parse(answer.Text);
                if (page["value"] is JArray list && list.All(app => app is JObject)) { return page; }
            }
            catch (JsonException error) { log("Warning: " + error.Message); }
            throw new IOException("The answer is no list of apps. A web filter may be in between.");
        }

        /// <summary>The sign-in goes along, so the next page must be at the same place.</summary>
        private static string GetNext(string address)
        {
            if (address.Length == 0) { return ""; }
            return address.StartsWith("https://" + Host + "/", StringComparison.OrdinalIgnoreCase) ? address
                : throw new IOException("Microsoft Graph named a next page that is somewhere else.");
        }
    }
}
