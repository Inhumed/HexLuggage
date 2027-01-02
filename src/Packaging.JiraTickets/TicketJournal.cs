using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Plugins;

namespace Packaging.JiraTickets
{
    /// <summary>
    /// Remembers each ticket at once, in the folder that the tool gives the plugin. The tool saves the numbers with the
    /// packages only at the end, and somebody can press Stop before that.
    /// </summary>
    internal sealed class TicketJournal
    {
        private const string Unsure = "";
        private const string Told = "published ";
        private readonly string file;
        private readonly JObject entries;

        private TicketJournal(string file, JObject entries)
        {
            this.file = file;
            this.entries = entries;
        }

        /// <exception cref="IOException">The file is damaged, so a ticket could be made twice.</exception>
        public static TicketJournal Read(string ownFolder, string packagesFolder)
        {
            FileStore.CreateFolder(ownFolder);
            string file = FileStore.Combine(ownFolder, "Tickets " + PluginFiles.GetShortName(packagesFolder) + ".json");
            try
            {
                return new TicketJournal(file, FileStore.FileExists(file) ? JObject.Parse(FileStore.ReadText(file))
                    : new JObject());
            }
            catch (JsonException error)
            {
                throw new IOException("The list of made tickets is damaged. Look in Jira for the newest tickets, and "
                    + "then delete the file: " + file, error);
            }
        }

        /// <summary>The ticket for this version of the app. Null without one.</summary>
        public Ticket Find(string package, string version)
        {
            JToken entry = entries[GetKey(package, version)];
            return entry == null || (string)entry["ticket"] == Unsure ? null
                : new Ticket((string)entry["ticket"], (string)entry["link"]);
        }

        /// <summary>A ticket was asked for, and nobody knows whether Jira made it.</summary>
        public bool IsUnsure(string package, string version)
        {
            return (string)entries[GetKey(package, version)]?["ticket"] == Unsure;
        }

        /// <summary>Call it right before Jira is asked.</summary>
        public void Start(string package, string version) => Set(package, version, new Ticket(Unsure, ""));

        public void Set(string package, string version, Ticket ticket)
        {
            entries[GetKey(package, version)] = new JObject { ["ticket"] = ticket.Key, ["link"] = ticket.Link };
            Save();
        }

        public void Remove(string package, string version)
        {
            if (entries.Remove(GetKey(package, version))) { Save(); }
        }

        /// <summary>The ticket already knows that this version is published.</summary>
        public bool IsTold(string package, string id) => Find(package, Told + id) != null;

        public void SetTold(string package, string id, Ticket ticket) => Set(package, Told + id, ticket);

        private void Save() => FileStore.WriteText(file, entries.ToString());

        private static string GetKey(string package, string version) => package + "|" + version;
    }
}
