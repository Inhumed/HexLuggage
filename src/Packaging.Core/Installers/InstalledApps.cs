using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;

namespace Packaging.Installers
{
    /// <summary>
    /// Windows' list of installed apps on this PC. Uses the same rules as Get-InstalledApp in the wrapper.
    /// </summary>
    public static class InstalledApps
    {
        private const string ListKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

        /// <summary>The names as Windows shows them, in alphabetical order. Only reads.</summary>
        public static IReadOnlyList<string> GetNames()
        {
            return ReadNames(RegistryHive.LocalMachine, RegistryView.Registry64)
                .Concat(ReadNames(RegistryHive.LocalMachine, RegistryView.Registry32))
                .Concat(ReadNames(RegistryHive.CurrentUser, RegistryView.Default))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        private static List<string> ReadNames(RegistryHive hive, RegistryView view)
        {
            var names = new List<string>();
            using (RegistryKey root = RegistryKey.OpenBaseKey(hive, view))
            using (RegistryKey list = root.OpenSubKey(ListKey))
            {
                if (list == null) { return names; }
                foreach (string keyName in list.GetSubKeyNames())
                {
                    using (RegistryKey app = list.OpenSubKey(keyName))
                    {
                        // The app may have been removed since the list was read.
                        string name = app?.GetValue("DisplayName") as string ?? "";
                        if (name.Length > 0 && !IsHidden(app)) { names.Add(name); }
                    }
                }
            }
            return names;
        }

        // Parts of a bigger installer and updates. Windows doesn't show them either.
        private static bool IsHidden(RegistryKey app)
        {
            return app.GetValue("SystemComponent") as int? == 1
                || !string.IsNullOrEmpty(app.GetValue("ParentKeyName") as string);
        }
    }
}
