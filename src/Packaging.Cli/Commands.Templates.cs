using System;
using System.Collections.Generic;
using System.Linq;
using Packaging.Installers;
using Packaging.Packages;

namespace Packaging.Cli
{
    /// <summary>Templates: saved choices for new packages.</summary>
    internal sealed partial class Commands
    {
        /// <summary>The options that count more than a part of the template.</summary>
        private static readonly Dictionary<string, string[]> TemplateOptions = new Dictionary<string, string[]>
        {
            ["type"] = new[] { "--type" },
            ["when-open"] = new[] { "--refuse-when-app-open" },
            ["wait"] = new[] { "--wait", "--install-after-wait" },
            ["busy"] = new[] { "--refuse-when-busy" },
            ["try-again"] = new[] { "--try-again-hours", "--try-again-days" },
            ["space"] = new[] { "--free-space" },
            ["pending-restart"] = new[] { "--stop-for-restart" },
            ["updater"] = new[] { "--updater" },
            ["shortcut"] = new[] { "--desktop-shortcut" },
            ["repair"] = new[] { "--allow-repair" },
            ["already-installed"] = new[] { "--skip-if-installed" },
            ["older-versions"] = new[] { "--remove-older" },
            ["time-limit"] = new[] { "--timeout" },
            ["scripts"] = new[] { "--script" }
        };

        private void ApplyTemplate(PackagesFolder packages, PackageOptions options, Source source, UpdaterRule rule)
        {
            string name = line.Get("--template");
            if (name == null) { return; }
            bool runsMsi = source.Main.Kind == InstallerKind.Msi && options.CopyTo.Length == 0;
            PackageTemplate.Find(packages, name).ApplyTo(options, runsMsi, rule,
                part => !TemplateOptions[part].Any(line.Has));
        }

        private int RunTemplateCommand()
        {
            switch (line.Values.FirstOrDefault()?.ToLowerInvariant() ?? "")
            {
                case "list": return ListTemplates();
                case "save": return SaveTemplate();
                case "standard": return SetStandardTemplate();
                default: throw new UsageException("template needs one of: list, save, standard");
            }
        }

        private int ListTemplates()
        {
            line.Allow("--packages");
            GetTemplateValue("list", "", 0);
            PackagesFolder packages = OpenPackages();
            string usual = PackageTemplate.GetUsual(packages);
            var problems = new List<string>();
            foreach (PackageTemplate template in PackageTemplate.List(packages, problems))
            {
                bool isUsual = template.Name.Equals(usual, StringComparison.OrdinalIgnoreCase);
                output.WriteLine(template.Name + (isUsual ? " (new packages in the wizard start with it)" : ""));
                WriteLines(template);
                output.WriteLine();
            }
            foreach (string problem in problems) { output.WriteLine(problem); }
            return problems.Count == 0 ? Done : DoneWithProblems;
        }

        private void WriteLines(PackageTemplate template)
        {
            foreach (TemplateLine entry in template.Lines)
            {
                output.WriteLine("  " + entry.Key.PadRight(18) + entry.Title + ": " + entry.Value);
            }
        }

        private int SaveTemplate()
        {
            line.Allow("--packages", "--name", "--leave-out", "--replace");
            string package = GetTemplateValue("save", "the name of a package", 1);
            string name = line.Get("--name") ?? throw new UsageException("template save needs --name");
            PackagesFolder packages = OpenPackages();
            PackageTemplate template = PackageTemplate.From(packages, FindSaved(packages, package))
                .Without(line.GetAll("--leave-out"));
            template.Save(packages, name, line.Has("--replace"));
            output.WriteLine("Saved the template " + name.Trim() + " with:");
            WriteLines(template);
            return Done;
        }

        private int SetStandardTemplate()
        {
            line.Allow("--packages");
            string name = GetTemplateValue("standard", "the name of a template", 1);
            PackageTemplate.SetUsual(OpenPackages(), name);
            output.WriteLine("New packages in the wizard now start with the template " + name + ".");
            return Done;
        }

        private string GetTemplateValue(string command, string what, int count)
        {
            if (line.Values.Count == count + 1) { return line.Values.Last(); }
            throw new UsageException("template " + command + (count == 0 ? " needs nothing behind it"
                : " needs " + what + ", only one. Put quotes around a name with spaces"));
        }
    }
}
