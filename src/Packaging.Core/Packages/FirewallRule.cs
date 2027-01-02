using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Packaging.Packages
{
    /// <summary>
    /// A Windows firewall rule as one line of text, which is how a packager enters it. For example:
    /// Allow in TCP 8080, or Block out %ProgramFiles%\Sample\sample.exe.
    /// </summary>
    public static class FirewallRule
    {
        // Allow or Block, in or out, then perhaps a protocol with ports, then perhaps a program.
        private const string Shape = @"^(allow|block)\s+(in|out)(?:\s+(tcp|udp)\s+(\d[\d\s,-]*?))?(?:\s+([^\s\d].*))?$";

        /// <summary>Says how to fix the first wrong line, or returns an empty text.</summary>
        public static string GetProblem(IEnumerable<string> lines)
        {
            var seen = new HashSet<string>();
            foreach (string line in lines)
            {
                string problem = GetLineProblem(line);
                if (problem.Length == 0 && !seen.Add(Write(Read(line)).ToUpperInvariant()))
                {
                    problem = "This rule is there twice.";
                }
                if (problem.Length > 0) { return line + ": " + problem; }
            }
            return "";
        }

        /// <summary>True when the line names a program, so the rule only fits one folder.</summary>
        internal static bool HasProgram(string line) => Match(line).Groups[5].Success;

        /// <summary>Stands for the package's version in the path of a program.</summary>
        internal const string Version = "{version}";

        /// <summary>True when the rule holds the package's version, so the package must tell it.</summary>
        internal static bool NeedsVersion(string line) => line.Contains(Version);

        /// <summary>Makes the rule for Package.json from a line that GetProblem accepts.</summary>
        /// <param name="line">The rule as the packager entered it.</param>
        /// <param name="appName">Starts the rule's name, so people recognize it in Windows' list.</param>
        internal static JObject Read(string line, string appName)
        {
            JObject rule = Read(line);
            // Windows refuses a bar in the name of a rule.
            rule["name"] = appName.Replace("|", "") + ": " + Write(rule);
            return rule;
        }

        /// <summary>The line that gives this rule again.</summary>
        internal static string Write(JToken rule)
        {
            bool isIn = (string)rule["direction"] == "Inbound";
            string portName = isIn ? "localPort" : "remotePort";
            string[] known = { "name", "direction", "action", "protocol", portName, "program" };
            string protocol = (string)rule["protocol"] ?? "TCP";
            bool isKnown = rule.Children<JProperty>().All(property => known.Contains(property.Name))
                && (protocol == "TCP" || protocol == "UDP");
            if (!isKnown)
            {
                throw new PackageException("This package has a firewall rule that only Package.json can hold: "
                    + rule.ToString(Newtonsoft.Json.Formatting.None));
            }
            JToken port = rule[portName];
            string ports = port is JArray list ? string.Join(",", list.Values<string>()) : (string)port;
            return rule["action"] + (isIn ? " in" : " out") + (ports == null ? "" : " " + protocol + " " + ports)
                + (rule["program"] == null ? "" : " " + rule["program"]);
        }

        private static string GetLineProblem(string line)
        {
            Match match = Match(line);
            if (!match.Success || !match.Groups[4].Success && !match.Groups[5].Success)
            {
                return "Use Allow or Block, in or out, and then a port, a program or both, such as Allow in TCP 8080, "
                    + "or Allow in %ProgramFiles%\\Sample\\sample.exe.";
            }
            if (match.Groups[4].Success && !SplitPorts(match).All(IsPort))
            {
                return "Ports are numbers from 1 to 65535, such as 80,443 or 5000-5010.";
            }
            return match.Groups[5].Success ? GetProgramProblem(match.Groups[5].Value) : "";
        }

        private static string GetProgramProblem(string program)
        {
            string problem = DetectionRule.GetUserFileProblem(program);
            return problem.Length == 0 ? "" : problem + " For the signed-in user's own folder, start with "
                + "%LOCALAPPDATA%, %APPDATA% or %USERPROFILE%. The program doesn't have to be there yet.";
        }

        private static JObject Read(string line)
        {
            Match match = Match(line);
            bool isIn = match.Groups[2].Value.ToUpperInvariant() == "IN";
            var rule = new JObject
            {
                ["direction"] = isIn ? "Inbound" : "Outbound",
                ["action"] = match.Groups[1].Value.ToUpperInvariant() == "ALLOW" ? "Allow" : "Block"
            };
            if (match.Groups[4].Success)
            {
                rule["protocol"] = match.Groups[3].Value.ToUpperInvariant();
                // An incoming connection arrives at a port of this PC, and an outgoing one goes to another PC's.
                string[] ports = SplitPorts(match);
                rule[isIn ? "localPort" : "remotePort"] = ports.Length == 1 ? (JToken)ports[0] : new JArray(ports);
            }
            if (match.Groups[5].Success) { rule["program"] = match.Groups[5].Value; }
            return rule;
        }

        private static Match Match(string line) => Regex.Match(line.Trim(), Shape, RegexOptions.IgnoreCase);

        private static string[] SplitPorts(Match match)
        {
            return Regex.Replace(match.Groups[4].Value, @"\s", "").Split(',');
        }

        private static bool IsPort(string text)
        {
            int[] ends = text.Split('-').Select(end => int.TryParse(end, out int port) ? port : 0).ToArray();
            return ends.Length <= 2 && ends.All(port => port >= 1 && port <= 65535) && ends[0] <= ends.Last();
        }
    }
}
