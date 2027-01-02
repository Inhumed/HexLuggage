using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Installers;
using Packaging.Plugins;

namespace Packaging.JiraTickets
{
    /// <summary>A package with a newer version of its app, and its ticket.</summary>
    internal sealed class OutdatedApp
    {
        // What the tool keeps with a published version. Other versions of this plugin read them, so they never change.
        private const string TicketKey = "ticket";
        private const string LinkKey = "ticketLink";
        private const string VersionKey = "ticketVersion";
        private const string ToldKey = "ticketTold";
        private const string FoundKey = "foundTicket";
        private const string FoundLinkKey = "foundLink";

        private readonly PackageSigns signs;
        private readonly bool hasMissed;

        private OutdatedApp(PackageSigns signs, TicketJournal journal)
        {
            this.signs = signs;
            Newest = new[] { signs.Newer, signs.NewerOnPcs, signs.FixedIn }.Where(version => version.Length > 0)
                .OrderByDescending(VersionText.Parse).FirstOrDefault() ?? "";
            JObject saved = PluginPackages.GetSaved(signs.All, TicketKey, FoundKey);
            Ticket = ReadTicket(saved, TicketKey, LinkKey);
            TicketVersion = (string)saved[VersionKey] ?? "";
            ToldId = (string)saved[ToldKey] ?? "";
            Found = ReadTicket(saved, FoundKey, FoundLinkKey);
            Ticket own = Newest.Length == 0 ? null : journal.Find(Key, Newest);
            if (own != null)
            {
                hasMissed = own.Key != Ticket?.Key || TicketVersion != Newest;
                Ticket = own;
                TicketVersion = Newest;
            }
            if (Ticket != null && ToldId != signs.Id && journal.IsTold(Key, signs.Id))
            {
                ToldId = signs.Id;
                hasMissed = true;
            }
            IsUnsure = Newest.Length > 0 && journal.IsUnsure(Key, Newest);
        }

        public string Key => signs.Key;
        public string Name => (string)signs.Live["name"];
        public string Id => signs.Id;
        public string App => signs.App;
        public string Version => signs.Version;
        /// <summary>The newest version that any source knows. Empty when none is newer than ours.</summary>
        public string Newest { get; }
        public bool HasFix => signs.FixedIn.Length > 0;
        /// <summary>The ticket that was made or linked last. Null without one.</summary>
        public Ticket Ticket { get; }
        /// <summary>The newer version that the ticket is about.</summary>
        public string TicketVersion { get; }
        /// <summary>The published version that the ticket already heard about.</summary>
        private string ToldId { get; }
        /// <summary>An open ticket that a search found, and that nobody linked yet.</summary>
        public Ticket Found { get; }
        /// <summary>The last try got no answer.</summary>
        public bool IsUnsure { get; }
        /// <summary>The ticket already says what there is to say.</summary>
        public bool IsTicketUpToDate => Ticket != null && !(Versions.Compare(Newest, TicketVersion) > 0);
        /// <summary>What the ticket asked for is published, and the ticket doesn't know that.</summary>
        public bool IsDone => Ticket != null && ToldId != signs.Id && Versions.Compare(Version, TicketVersion) >= 0;

        /// <summary>Every title of this package begins with it, and the search for open tickets needs it.</summary>
        public string TitleStart => "[" + Name + "] ";
        public string Title => TitleStart + "Update " + Version + " to " + Newest;

        /// <summary>The ones with a security fix first.</summary>
        public static IReadOnlyList<OutdatedApp> List(JArray packages, JArray data, TicketJournal journal)
        {
            return PackageSigns.List(packages, data).Select(signs => new OutdatedApp(signs, journal))
                .OrderByDescending(app => app.HasFix).ToList();
        }

        /// <summary>The text of a ticket, in lines that also read well without any layout.</summary>
        public string Describe()
        {
            var lines = new List<string>
            {
                "App: " + App, "Package: " + Key, "Our version: " + Version, "Newer version: " + Newest,
                "How we know: " + string.Join(", and ", GetReasons())
            };
            if (signs.Holes.Count > 0)
            {
                SecurityHole worst = signs.Holes[0];
                lines.Add("Known security holes of our version: " + signs.HoleCount + ". The worst is " + worst.Cve
                    + " (" + worst.Severity + (worst.IsAttacked ? ", used in real attacks" : "") + ").");
            }
            if (signs.Pcs != null) { lines.Add("Installed on: " + signs.Pcs + (signs.Pcs == 1 ? " PC" : " PCs")); }
            var address = (string)signs.Live["downloadAddress"] ?? "";
            if (address.Length > 0) { lines.Add("Download page: " + address); }
            lines.Add("");
            lines.Add("The packaging tool made this ticket. Leave the start of the title as it is, so that the tool "
                + "finds the ticket again.");
            return string.Join("\n", lines);
        }

        private IEnumerable<string> GetReasons()
        {
            if (signs.Newer == Newest) { yield return "winget has it"; }
            if (signs.NewerOnPcs == Newest) { yield return "it is on a PC already"; }
            if (signs.FixedIn == Newest) { yield return "the public list of security holes names it as fixed"; }
        }

        public string DescribeUpdate() => "There is an even newer version now.\n\n" + Describe();

        public string DescribeDone() =>
            App + " " + Version + " is published in the packaging tool and goes out to the PCs.";

        /// <summary>What the tool keeps with the live version.</summary>
        /// <param name="ticket">The ticket that counts from now on.</param>
        /// <param name="version">The version that the ticket is about.</param>
        /// <param name="isTold">The ticket knows that the live version is published.</param>
        public JObject Save(Ticket ticket, string version, bool isTold)
        {
            return Save(ticket, version, isTold ? signs.Id : "", null);
        }

        /// <summary>Keeps an open ticket that somebody else made, until a person says what to do with it.</summary>
        public JObject SaveFound(Ticket found) => Save(Ticket, TicketVersion, ToldId, found);

        /// <summary>What was made before a Stop, so the tool doesn't have it yet. Null for nothing.</summary>
        public JObject SaveMissed() => hasMissed ? Save(Ticket, TicketVersion, ToldId, null) : null;

        // Always all of them, because a new version starts without any.
        private JObject Save(Ticket ticket, string version, string told, Ticket found)
        {
            return Save(new JObject
            {
                [TicketKey] = ticket?.Key ?? "", [LinkKey] = ticket?.Link ?? "", [VersionKey] = version,
                [ToldKey] = told, [FoundKey] = found?.Key ?? "", [FoundLinkKey] = found?.Link ?? ""
            });
        }

        private JObject Save(JObject values)
        {
            return new JObject
            {
                ["type"] = signs.Live["type"], ["name"] = signs.Live["name"], ["id"] = signs.Id, ["values"] = values
            };
        }

        private static Ticket ReadTicket(JObject saved, string key, string link)
        {
            var number = (string)saved[key];
            return string.IsNullOrEmpty(number) ? null : new Ticket(number, (string)saved[link] ?? "");
        }
    }
}
