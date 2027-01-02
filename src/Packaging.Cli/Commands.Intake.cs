using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;

namespace Packaging.Cli
{
    /// <summary>Brings installers into Intake, and undoes that.</summary>
    internal sealed partial class Commands
    {
        private int RunIntakeCommand()
        {
            string what = line.Values.FirstOrDefault() ?? "";
            string[] rest = line.Values.Skip(1).ToArray();
            switch (what)
            {
                case "add": return AddToIntake(rest);
                case "find": return FindNewer(rest);
                case "back": return PutBack(rest);
                default: throw new UsageException("intake needs add, find or back");
            }
        }

        private int AddToIntake(IReadOnlyList<string> rest)
        {
            line.Allow("--packages", "--name");
            if (rest.Count != 1) { throw new UsageException("intake add needs an installer or a folder"); }
            string name = line.Get("--name") ?? throw new UsageException("intake add needs --name");
            string added = new IntakeFiles(OpenPackages()).Add(Path.GetFullPath(rest[0]), name);
            output.WriteLine("Copied to " + added);
            string left = settings.Prepared.Delete(Path.GetFullPath(rest[0]));
            if (left.Length > 0) { output.WriteLine("Note: " + left); }
            output.WriteLine("Next: make a package from it with build.");
            return Done;
        }

        private int FindNewer(IReadOnlyList<string> rest)
        {
            line.Allow("--packages", "--yes", "--unpacker");
            if (rest.Count == 0) { throw new UsageException("intake find needs a folder"); }
            PackagesFolder packages = OpenPackages();
            var intake = new IntakeFiles(packages);
            string folder = Path.GetFullPath(rest[0]);
            string problem = intake.GetSearchProblem(folder);
            if (problem.Length > 0) { throw new PackageException(problem); }
            string[] names = rest.Skip(1).ToArray();
            IReadOnlyList<NewerInstaller> all = new BulkUpdate(packages, OpenWrapper(), FindHelper(), Scanner).FindIn(folder);
            string unknown = names.FirstOrDefault(name => !all.Any(entry => IsNamed(entry, name)));
            if (unknown != null) { throw new PackageException("There is no newer installer for " + unknown + "."); }
            List<NewerInstaller> chosen = all.Where(entry => names.Length == 0
                || names.Any(name => IsNamed(entry, name))).ToList();
            bool isAllDone = true;
            foreach (IGrouping<string, NewerInstaller> same in chosen.GroupBy(entry => entry.Path,
                StringComparer.OrdinalIgnoreCase))
            {
                string text = same.First().Problem;
                try { if (line.Has("--yes") && !same.First().IsInIntake) { intake.Replace(same.ToList()); } }
                catch (Exception error) when (error is PackageException || error is IOException
                    || error is UnauthorizedAccessException) { text = LongPath.ShortenAll(error.Message); }
                isAllDone &= text.Length == 0;
                foreach (NewerInstaller installer in same)
                {
                    string version = installer.Version.Length == 0 ? "a version it doesn't say" : installer.Version;
                    Write(installer.Package.Name, installer.Package.AppVersion + " -> " + version + ", "
                        + (text.Length > 0 ? "NOT COPIED" : installer.IsInIntake ? "in Intake already"
                            : line.Has("--yes") ? "copied" : "found"));
                }
                output.WriteLine("    " + (text.Length > 0 ? "Problem: " + text : same.Key));
            }
            output.WriteLine(chosen.Count == 0 ? "There are no newer installers in this folder."
                : line.Has("--yes") ? "Next: build them with updates --build."
                : "Nothing was changed. Add --yes to copy them to Intake.");
            return isAllDone ? Done : DoneWithProblems;
        }

        private int PutBack(IReadOnlyList<string> rest)
        {
            line.Allow("--packages");
            var problems = new List<string>();
            IReadOnlyList<IntakeSwap> all = IntakeSwap.List(OpenPackages(), problems);
            foreach (string problem in problems) { output.WriteLine("Warning: " + problem); }
            if (rest.Count == 0)
            {
                foreach (IntakeSwap swap in all)
                {
                    output.WriteLine(swap.Id);
                    output.WriteLine("    " + swap.By + " put " + swap.Added + " in Intake. Goes back: "
                        + (swap.Old.Count == 0 ? "nothing" : string.Join(", ", swap.Old)));
                }
                if (all.Count == 0) { output.WriteLine("There is nothing to put back."); }
                return problems.Count == 0 ? Done : DoneWithProblems;
            }
            if (rest.Count > 1) { throw new UsageException("intake back needs only one name. Put quotes around it"); }
            IntakeSwap chosen = IntakeSwap.Find(all, rest[0])
                ?? throw new PackageException("There is nothing to put back for " + rest[0] + ". Enter the name of a "
                    + "package, or a name from the list that intake back shows.");
            chosen.PutBack();
            output.WriteLine(chosen.Id);
            string old = chosen.Old.Count == 0 ? "nothing" : string.Join(", ", chosen.Old);
            output.WriteLine("Put back in Intake: " + old);
            output.WriteLine("The newer installer is in Intake Replaced now.");
            return Done;
        }
    }
}
