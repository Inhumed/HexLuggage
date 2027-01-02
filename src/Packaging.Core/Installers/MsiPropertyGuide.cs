using System;
using System.Collections.Generic;

namespace Packaging.Installers
{
    /// <summary>
    /// Says in plain words what Windows Installer's own properties do. The source is Microsoft's property reference:
    /// https://learn.microsoft.com/en-us/windows/win32/msi/property-reference
    /// </summary>
    internal static class MsiPropertyGuide
    {
        private static readonly Dictionary<string, string> Meanings = new Dictionary<string, string>
        {
            ["ALLUSERS"] = "1 installs the app for every user of the PC",
            ["MSIINSTALLPERUSER"] = "1 can install the app for one user only",
            ["TARGETDIR"] = "the folder where the install starts",
            ["ROOTDRIVE"] = "the drive to install on",
            ["INSTALLLEVEL"] = "which of the app's parts are installed by default",
            ["REBOOT"] = "whether the PC may restart; the package already prevents a restart",
            ["REBOOTPROMPT"] = "hides the question about a restart",
            ["REINSTALLMODE"] = "which files a repair replaces",
            ["DISABLEADVTSHORTCUTS"] = "1 makes plain shortcuts, which don't repair the app when they are opened",
            ["MSIFASTINSTALL"] = "makes a large install faster",
            ["MSIRESTARTMANAGERCONTROL"] = "whether Windows may close apps that use the files",
            ["MSIDISABLERMRESTART"] = "whether Windows starts closed apps again",
            ["MSIRMSHUTDOWN"] = "how Windows closes apps that use the files",
            ["ARPNOMODIFY"] = "hides the Change button in Windows' list of installed apps",
            ["ARPNOREPAIR"] = "hides the Repair button in that list",
            ["ARPNOREMOVE"] = "hides the Remove button in that list",
            ["ARPSYSTEMCOMPONENT"] = "1 hides the app from that list",
            ["ARPPRODUCTICON"] = "the app's icon in that list",
            ["ARPCOMMENTS"] = "a comment in that list",
            ["ARPCONTACT"] = "the support contact in that list",
            ["ARPHELPLINK"] = "the support website in that list",
            ["ARPHELPTELEPHONE"] = "the support phone number in that list",
            ["ARPINSTALLLOCATION"] = "the app's folder, as shown in that list",
            ["ARPREADME"] = "the readme in that list",
            ["ARPSIZE"] = "the app's size in that list",
            ["ARPURLINFOABOUT"] = "the app's website in that list",
            ["ARPURLUPDATEINFO"] = "the website for updates in that list"
        };

        /// <summary>
        /// True for a property that Windows Installer, or the program that made the MSI, uses itself. A packager
        /// rarely changes these.
        /// </summary>
        public static bool IsStandard(string name)
        {
            return Meanings.ContainsKey(name) || name.StartsWith("ARP", StringComparison.Ordinal)
                || name.StartsWith("WIXUI_", StringComparison.Ordinal)
                || name.StartsWith("_", StringComparison.Ordinal);
        }

        /// <summary>What the property does, or an empty text when only the app's maker knows.</summary>
        public static string GetMeaning(string name) => Meanings.TryGetValue(name, out string text) ? text : "";
    }
}
