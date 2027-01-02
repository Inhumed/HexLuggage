using System.Collections.Generic;
using System.Linq;

namespace Packaging.Delivery
{
    /// <summary>The Windows versions an app can ask for, and what Intune's own interface calls them.</summary>
    internal static class WindowsRelease
    {
        // The older ones have another form in Microsoft Graph, and 20H2 is really written as 2H20 there.
        private static readonly Dictionary<string, string> GraphNames = new Dictionary<string, string>
        {
            ["10-1809"] = "1809", ["10-1903"] = "1903", ["10-1909"] = "1909", ["10-2004"] = "2004",
            ["10-20H2"] = "2H20", ["10-21H1"] = "21H1", ["10-21H2"] = "Windows10_21H2",
            ["10-22H2"] = "Windows10_22H2", ["11-21H2"] = "Windows11_21H2", ["11-22H2"] = "Windows11_22H2",
            ["11-23H2"] = "Windows11_23H2", ["11-24H2"] = "Windows11_24H2"
        };

        public static IReadOnlyList<string> Names => GraphNames.Keys.ToList();

        public static string ToGraph(string name) => GraphNames[name];
    }

    /// <summary>What Intune does with each code that the install can end with.</summary>
    internal static class IntuneReturnCodes
    {
        public static readonly string[] Types = { "success", "softReboot", "hardReboot", "retry", "failed" };

        /// <summary>Intune's own table, which every app starts with.</summary>
        public static SortedDictionary<int, string> GetUsual()
        {
            return new SortedDictionary<int, string>
            {
                [0] = "success", [1707] = "success", [3010] = "softReboot", [1641] = "hardReboot", [1618] = "retry"
            };
        }

        /// <summary>
        /// Every code of the wrapper's own. All of them are listed, so nothing depends on what Intune does with a
        /// code it doesn't know.
        /// </summary>
        public static SortedDictionary<int, string> GetWrapper()
        {
            SortedDictionary<int, string> codes = GetUsual();
            // Another run of this package, nobody signed in, the app is open, somebody is busy, or a restart is
            // pending: worth another try.
            foreach (int code in new[] { 70007, 70022, 70027, 70029, 70031 }) { codes[code] = "retry"; }
            int[] failed =
            {
                70001, 70003, 70005, 70006, 70010, 70014, 70020, 70021, 70023, 70024, 70025, 70026, 70028, 70030,
                70099
            };
            foreach (int code in failed) { codes[code] = "failed"; }
            return codes;
        }
    }
}
