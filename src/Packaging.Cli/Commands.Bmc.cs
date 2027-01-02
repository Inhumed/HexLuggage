using System;
using System.Linq;
using Packaging.Delivery;
using Packaging.Packages;

namespace Packaging.Cli
{
    /// <summary>The commands that make rules for BMC.</summary>
    internal sealed partial class Commands
    {
        private int SetUpBmc()
        {
            line.Allow("--packages", "--install-folder", "--closed-folder", "--checksum-folder");
            if (line.Values.Count > 0) { throw new UsageException("bmc-setup takes no package name"); }
            BmcSettings bmc = BmcSettings.Read(OpenPackages());
            if (line.Has("--install-folder") || line.Has("--closed-folder") || line.Has("--checksum-folder"))
            {
                bmc.Save(line.Get("--install-folder") ?? bmc.InstallFolder,
                    line.Get("--closed-folder") ?? bmc.ClosedFolder,
                    line.Get("--checksum-folder") ?? bmc.ChecksumFolder);
            }
            Write("Packages go to", bmc.InstallFolder + "\\<type>\\<package name>");
            Write("With a secret", bmc.ClosedFolder + "\\<type>\\<package name>");
            Write("Checksums", bmc.ChecksumPath);
            return Done;
        }

        private int MakeBmcRules()
        {
            line.Allow("--packages", "--type");
            string name = GetOnlyValue("a package name");
            PackagesFolder packages = OpenPackages();
            string type = packages.FindType(packages.GetBuilt, name, line.Get("--type") ?? "");
            BmcResult result = new BmcBuilder(packages).Build(type, name);
            foreach (string warning in result.Warnings) { output.WriteLine("Warning: " + warning); }
            Write("Made from", name + " " + result.Version);
            Write("Destination path", result.Target + ". BMC needs the same one");
            Write("Checksum", result.Checksum.State + ". " + result.Checksum.Text);
            if (!result.IsMade)
            {
                output.WriteLine();
                output.WriteLine("No rules were made, because they need the checksum. It was asked for.");
                output.WriteLine("Next: publish the package in BMC, wait until the script has found the checksum, and "
                    + "run this again.");
                return DoneWithProblems;
            }
            foreach (BmcRule rule in result.Rules)
            {
                output.WriteLine();
                output.WriteLine(rule.Name);
                output.WriteLine("  " + rule.Command);
                output.WriteLine("  Success codes: " + string.Join(", ", rule.Codes));
            }
            output.WriteLine();
            output.WriteLine("Rules for BMC: " + result.Folder);
            output.WriteLine("Next: import them in BMC. Tick \"update operational rule\" only, never \"update "
                + "package\".");
            foreach (string link in result.Links)
            {
                output.WriteLine("Then add this on the rule's Dependencies tab: " + link);
            }
            if (result.Schedule.Length > 0) { output.WriteLine("In the rule's schedule: " + result.Schedule + "."); }
            return Done;
        }
    }
}
