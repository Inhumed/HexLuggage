using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Packaging.InstallChanges
{
    /// <summary>
    /// Places that Windows changes all the time by itself, so nobody looks there. The README has them in words. What
    /// else Windows changes comes from the minutes before the install.
    /// </summary>
    internal static class LeftOut
    {
        // From the top of the drive. A star stands for one name.
        private static readonly string[] folders =
        {
            // Ours.
            "Packager", "Install",
            "$Recycle.Bin", "System Volume Information", "Recovery", "pagefile.sys", "swapfile.sys", "hiberfil.sys",
            @"Windows\WinSxS", @"Windows\servicing", @"Windows\Prefetch", @"Windows\SoftwareDistribution",
            @"Windows\Temp", @"Windows\SystemTemp", @"Windows\Logs", @"Windows\CbsTemp", @"Windows\rescache",
            @"Windows\appcompat", @"Windows\Panther", @"Windows\Performance", @"Windows\ServiceProfiles",
            @"Windows\assembly\NativeImages_*", @"Windows\assembly\temp", @"Windows\debug", @"Windows\tracing",
            @"Windows\System32\config", @"Windows\System32\winevt", @"Windows\System32\LogFiles",
            @"Windows\System32\sru", @"Windows\System32\spp", @"Windows\System32\wbem\Repository",
            @"Windows\System32\catroot2", @"Windows\System32\WDI", @"Windows\System32\Tasks\Microsoft",
            @"ProgramData\Microsoft\Windows\WER", @"ProgramData\Microsoft\Windows\AppRepository",
            @"ProgramData\Microsoft\Windows\Caches", @"ProgramData\Microsoft\Windows Defender",
            @"ProgramData\Microsoft\Diagnosis", @"ProgramData\Microsoft\Search", @"ProgramData\Microsoft\Network",
            @"ProgramData\USOShared", @"ProgramData\USOPrivate",
            @"Users\*\NTUSER*", @"Users\*\AppData\Local\Temp", @"Users\*\AppData\Local\Microsoft\Windows",
            @"Users\*\AppData\Local\Microsoft\CLR_*", @"Users\*\AppData\Local\Packages",
            @"Users\*\AppData\Local\ConnectedDevicesPlatform"
        };

        private static readonly string[] keys =
        {
            @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing",
            // Windows Installer's own list of every file of an MSI.
            @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Installer",
            @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\SideBySide",
            @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate",
            @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Appx",
            @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModel",
            @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Diagnostics",
            @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Reliability",
            // The tasks themselves come from their files.
            @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule",
            @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Notifications",
            @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\NetworkList",
            @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Prefetcher",
            @"HKLM\SOFTWARE\Microsoft\Windows Search", @"HKLM\SOFTWARE\Microsoft\Windows Defender",
            @"HKLM\SOFTWARE\Microsoft\RADAR", @"HKLM\SOFTWARE\Microsoft\Tracing", @"HKLM\SOFTWARE\Microsoft\WBEM",
            @"HKLM\SYSTEM\CurrentControlSet\Services\bam",
            @"HKLM\SYSTEM\CurrentControlSet\Services\SharedAccess\Epoch*",
            @"HKU\*\Software\Microsoft\Windows\CurrentVersion\Explorer",
            @"HKU\*\Software\Microsoft\Windows\CurrentVersion\CloudStore",
            @"HKU\*\Software\Microsoft\Windows\Shell", @"HKU\*\Software\Classes\Local Settings",
            @"HKU\*\Local Settings"
        };

        private static readonly Regex files = MakePattern(folders);
        private static readonly Regex registry = MakePattern(keys);

        /// <summary>Under HKEY_LOCAL_MACHINE. The rest of SYSTEM is about drivers and the hardware.</summary>
        public static IReadOnlyList<string> MachineKeys { get; } = new[]
        {
            "SOFTWARE", @"SYSTEM\CurrentControlSet\Services",
            @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment"
        };

        /// <param name="path">Without the drive.</param>
        public static bool IsFile(string path) => files.IsMatch(path);

        public static bool IsKey(string path) => registry.IsMatch(path);

        // LocalService and NetworkService, and another name for the account SYSTEM.
        public static bool IsUser(string name)
        {
            return new[] { "S-1-5-19", "S-1-5-20", ".DEFAULT" }.Contains(name, StringComparer.OrdinalIgnoreCase);
        }

        private static Regex MakePattern(IEnumerable<string> places)
        {
            // Every place, and all that is in it. A star stops at the end of one name.
            return new Regex("^(" + string.Join("|", places.Select(place => Regex.Escape(place)
                .Replace(@"\*", @"[^\\]*"))) + @")(\\|\z)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        }
    }
}
