using System.Collections.Generic;
using System.IO;
using System.Linq;
using Packaging.Delivery;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Cli
{
    /// <summary>The commands that prepare a published package for Intune and BMC.</summary>
    internal sealed partial class Commands
    {
        private int ShowDeliverySettings(bool isBmc)
        {
            line.Allow("--packages", "--type", "--set", "--clear");
            string name = GetOnlyValue("a package name");
            PackagesFolder packages = OpenPackages();
            string type = packages.FindType(packages.GetBuilt, name, line.Get("--type") ?? "");
            SavedPackage live = DeliveryFiles.FindLive(packages, type, name);
            DeliveryChoices choices = DeliveryChoices.Read(packages, type, name);
            if (ChangeChoices(choices, live, isBmc)) { choices.Save(packages, type, name); }

            var answers = new DeliveryAnswers(live, choices, DeliveryDefaults.Read(packages));
            IEnumerable<DeliveryField> fields = DeliveryField.All.Where(field => field.IsFor(live.Use)
                && field.IsForTarget(isBmc));
            foreach (IGrouping<string, DeliveryField> page in fields.GroupBy(field => field.Page))
            {
                output.WriteLine(page.Key);
                foreach (DeliveryField field in page)
                {
                    string value = answers[field.Key];
                    string source = answers.IsEntered(field.Key) ? "  (you)"
                        : answers.IsForAll(field.Key) ? "  (all packages)" : "";
                    Write("  " + field.Key, value.Length == 0 ? "-" : value + source);
                }
            }
            return Done;
        }

        /// <summary>Returns false when there was nothing to change.</summary>
        private bool ChangeChoices(DeliveryChoices choices, SavedPackage live, bool isBmc)
        {
            foreach (string entry in line.GetAll("--set"))
            {
                DeliveryField field = DeliveryField.Find(SplitSetting(entry, out string value));
                if (!field.IsFor(live.Use))
                {
                    throw new PackageException(field.Key + (field.IsPlainOnly
                        ? " is only for a package without the wrapper. The wrapper takes care of it."
                        : " only works with the wrapper."));
                }
                if (!field.IsForTarget(isBmc))
                {
                    throw new PackageException(isBmc ? "BMC rules don't use " + field.Key + ". It is only for Intune."
                        : "Intune doesn't use " + field.Key + ". It is only for BMC rules.");
                }
                bool isPath = field.IsFile && FileStore.FileExists(value);
                choices.Set(field.Key, isPath ? Path.GetFullPath(value) : value);
            }
            foreach (string key in line.GetAll("--clear")) { choices.Set(key, ""); }
            return line.Has("--set") || line.Has("--clear");
        }

        private static string SplitSetting(string entry, out string value)
        {
            int equals = entry.IndexOf('=');
            if (equals < 1) { throw new UsageException("--set needs name=value"); }
            value = entry.Substring(equals + 1);
            return entry.Substring(0, equals);
        }

        private int ShowIntuneDefaults()
        {
            line.Allow("--packages", "--set", "--clear");
            if (line.Values.Count > 0) { throw new UsageException("intune-defaults takes no package name"); }
            PackagesFolder packages = OpenPackages();
            DeliveryDefaults defaults = DeliveryDefaults.Read(packages);
            foreach (string entry in line.GetAll("--set"))
            {
                string key = SplitSetting(entry, out string value);
                defaults.Set(key, value);
            }
            foreach (string key in line.GetAll("--clear")) { defaults.Set(key, ""); }
            defaults.Save(packages);
            output.WriteLine("For every package without a value of its own");
            foreach (DeliveryField field in DeliveryDefaults.Fields)
            {
                Write("  " + field.Key, defaults.Find(field.Key) ?? "-");
            }
            return Done;
        }

        private int MakeIntuneFiles()
        {
            line.Allow("--packages", "--type", "--packing-tool");
            string name = GetOnlyValue("a package name");
            PackagesFolder packages = OpenPackages();
            string type = packages.FindType(packages.GetBuilt, name, line.Get("--type") ?? "");
            IntuneResult result = new IntuneBuilder(packages, OpenWrapper())
                .Build(type, name, line.Get("--packing-tool") ?? "");
            foreach (string warning in result.Warnings) { output.WriteLine("Warning: " + warning); }
            Write("Made from", name + " " + result.Version);
            Write("Made with", result.Tool);
            output.WriteLine();
            output.WriteLine("Install command");
            output.WriteLine("  " + result.InstallCommand);
            output.WriteLine("Uninstall command");
            output.WriteLine("  " + result.UninstallCommand);
            output.WriteLine();
            output.WriteLine("Files for Intune: " + result.Folder);
            output.WriteLine("Next: add the app in Intune with these files. Compare both commands there before you "
                + "save.");
            return Done;
        }
    }
}
