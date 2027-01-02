using System;
using System.Collections.Generic;
using System.Linq;

namespace Packaging.InstallChanges
{
    /// <summary>A line for the packager: one thing that the install brought, and not each file and value.</summary>
    internal sealed class Finding
    {
        public const string App = "App in Windows' list";
        public const string Service = "Service";
        public const string Driver = "Driver";
        public const string Task = "Scheduled task";
        public const string Shortcut = "Shortcut";
        public const string Firewall = "Firewall rule";
        public const string Start = "Starts with Windows";
        public const string Setting = "Environment variable";
        public const string Files = "Files";
        public const string Registry = "Registry";

        public string Kind { get; private set; }
        public string How { get; private set; }
        /// <summary>The name of the thing, or its path.</summary>
        public string Name { get; private set; }
        public string Detail { get; private set; }
        /// <summary>Where it is: a path, or a key.</summary>
        public string Place { get; private set; }
        public bool IsLeft { get; private set; }
        /// <summary>It keeps the app up to date by itself, as far as its name tells.</summary>
        public bool IsUpdater => (Kind == Service || Kind == Task || Kind == Start)
            && (Name + Detail).IndexOf("update", StringComparison.OrdinalIgnoreCase) >= 0;

        private const string Services = @"HKLM\SYSTEM\CurrentControlSet\Services\";
        private const string FirewallKey = Services
            + @"SharedAccess\Parameters\FirewallPolicy\FirewallRules";
        private const string Variables = @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment";
        private const string Tasks = @"\Windows\System32\Tasks\";

        public static IReadOnlyList<Finding> List(ChangeReport report)
        {
            List<Change> registry = report.Changes.Where(change => change.IsRegistry).ToList();
            List<Change> files = report.Changes.Where(change => !change.IsRegistry).ToList();
            var found = new List<Finding>();
            var done = new HashSet<Change>();
            void Add(string kind, Change source, string name, string detail, IEnumerable<Change> parts)
            {
                found.Add(new Finding
                {
                    Kind = kind, How = source.How, Name = name, Detail = detail, Place = source.Path,
                    IsLeft = source.IsLeft
                });
                done.UnionWith(parts);
            }
            foreach (InstalledEntry app in InstalledEntry.List(report))
            {
                Add(App, app.Source, app.Name, Join(app.Version, app.Publisher), app.Parts);
            }
            foreach (Change key in registry.Where(IsServiceKey))
            {
                List<Change> parts = registry.Where(change => IsIn(change.Path, key.Path)).ToList();
                string type = Get(parts, key.Path, "Type");
                // 1 and 2 are drivers. The others are programs.
                Add(type == "1" || type == "2" ? Driver : Service, key, key.Path.Substring(Services.Length),
                    Join(Get(parts, key.Path, "DisplayName"), Get(parts, key.Path, "ImagePath"),
                        DescribeStart(Get(parts, key.Path, "Start"))), parts);
            }
            foreach (Change change in registry.Where(change => change.Name.Length > 0))
            {
                if (change.Path.Equals(FirewallKey, StringComparison.OrdinalIgnoreCase))
                {
                    Add(Firewall, change, GetPart(change.Text, "Name") ?? change.Name,
                        Join(GetPart(change.Text, "Action"), GetPart(change.Text, "Dir"),
                            GetPart(change.Text, "App")), new[] { change });
                }
                else if (change.Path.EndsWith(@"\CurrentVersion\Run", StringComparison.OrdinalIgnoreCase)
                    || change.Path.EndsWith(@"\CurrentVersion\RunOnce", StringComparison.OrdinalIgnoreCase))
                {
                    Add(Start, change, change.Name, change.Text, new[] { change });
                }
                else if (change.Path.Equals(Variables, StringComparison.OrdinalIgnoreCase))
                {
                    Add(Setting, change, change.Name, change.Text, new[] { change });
                }
            }
            foreach (Change file in files.Where(change => !change.IsFolder))
            {
                int at = file.Path.IndexOf(Tasks, StringComparison.OrdinalIgnoreCase);
                if (at >= 0) { Add(Task, file, file.Path.Substring(at + Tasks.Length), "", new[] { file }); }
                else if (file.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
                    || file.Path.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
                {
                    Add(Shortcut, file, System.IO.Path.GetFileNameWithoutExtension(file.Path),
                        System.IO.Path.GetDirectoryName(file.Path), new[] { file });
                }
            }
            return found.Concat(Fold(files.Where(change => !done.Contains(change)), Files, "files"))
                .Concat(Fold(registry.Where(change => !done.Contains(change)), Registry, "values")).ToList();
        }

        /// <summary>A new folder or key is one line, with the number of things in it.</summary>
        private static IEnumerable<Finding> Fold(IEnumerable<Change> changes, string kind, string what)
        {
            Finding open = null;
            int count = 0, left = 0;
            void Close()
            {
                if (open == null) { return; }
                open.Detail = count + " new " + what + (left > 0 ? ", " + left + " left" : "");
            }
            foreach (Change change in changes.OrderBy(change => change.Path + @"\", StringComparer.OrdinalIgnoreCase)
                .ThenBy(change => !change.IsFolder).ThenBy(change => change.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (open != null && change.How == Change.New && IsIn(change.Path, open.Place))
                {
                    count += change.IsFolder ? 0 : 1;
                    left += change.IsLeft && !change.IsFolder ? 1 : 0;
                    // Something in a folder that the uninstall made new again.
                    open.IsLeft |= change.IsLeft;
                    continue;
                }
                Close();
                bool isNewFolder = change.IsFolder && change.How == Change.New;
                var line = new Finding
                {
                    Kind = kind, How = change.How, Place = change.Path, IsLeft = change.IsLeft, Detail = change.Text,
                    Name = change.Name.Length > 0 ? change.Path + " > " + change.Name : change.Path
                };
                open = isNewFolder ? line : null;
                count = left = 0;
                yield return line;
            }
            Close();
        }

        public static bool IsIn(string path, string folder)
        {
            return path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
                && (path.Length == folder.Length || path[folder.Length] == '\\');
        }

        private static bool IsServiceKey(Change change)
        {
            return change.IsFolder && change.How == Change.New
                && change.Path.StartsWith(Services, StringComparison.OrdinalIgnoreCase)
                && change.Path.IndexOf('\\', Services.Length) < 0;
        }

        private static string Get(IEnumerable<Change> parts, string key, string name)
        {
            return parts.FirstOrDefault(part => part.Path.Equals(key, StringComparison.OrdinalIgnoreCase)
                && part.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Text ?? "";
        }

        private static string DescribeStart(string start)
        {
            return start == "2" ? "starts with Windows" : start == "3" ? "starts when needed"
                : start == "4" ? "turned off" : "";
        }

        /// <summary>A firewall rule looks like v2.30|Action=Allow|Dir=In|App=...|Name=...|.</summary>
        private static string GetPart(string rule, string name)
        {
            return rule.Split('|').FirstOrDefault(part => part.StartsWith(name + "=", StringComparison.Ordinal))
                ?.Substring(name.Length + 1);
        }

        private static string Join(params string[] parts)
        {
            return string.Join(", ", parts.Where(part => !string.IsNullOrEmpty(part)));
        }
    }
}
