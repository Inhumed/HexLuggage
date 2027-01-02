using System;
using System.Collections.Generic;
using System.Linq;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;

namespace Packaging.Cli
{
    /// <summary>The commands for packages that are there already.</summary>
    internal sealed partial class Commands
    {
        private int Update()
        {
            line.Allow("--packages", "--type", "--main", "--unpacker", "--allow-changes", "--replace",
                "--app-version", "--minimum-version", "--script");
            if (line.Values.Count != 2) { throw new UsageException("update needs a package name and an installer"); }
            PackagesFolder packages = OpenPackages();
            return Update(packages, FindSaved(packages, line.Values[0]));
        }

        private int Update(PackagesFolder packages, SavedPackage saved)
        {
            WriteOrigin(saved);
            if (saved.Use != PackageUse.Wrapper)
            {
                line.Allow("--packages", "--type", "--allow-changes", "--replace", "--app-version");
                return UpdatePlain(packages, saved, PlainSource.Read(line.Values[1]));
            }
            using (Source source = ReadSource(line.Values[1]))
            {
                BulkUpdate.ThrowIfNotValid(source.Outer);
                PackageUpdate update = PackageUpdate.Create(saved, source, line.Get("--app-version") ?? "",
                    line.GetAll("--script"));
                if (!WriteUpdate(update)) { return DoneWithProblems; }
                update.Options.MinimumVersion = line.Get("--minimum-version") ?? update.Options.MinimumVersion;
                return BuildAgain(packages, source, update.Options, null);
            }
        }

        private int UpdatePlain(PackagesFolder packages, SavedPackage saved, PlainSource source)
        {
            if (source.Main != null) { BulkUpdate.ThrowIfNotValid(source.Main); }
            PackageUpdate update = PackageUpdate.Create(saved, source, line.Get("--app-version") ?? "");
            if (!WriteUpdate(update)) { return DoneWithProblems; }
            update.Options.Replace = line.Has("--replace");
            return BuildPlain(packages, source, update.Options);
        }

        /// <summary>Says what is different. Returns false when the packager has to look at it first.</summary>
        private bool WriteUpdate(PackageUpdate update)
        {
            foreach (UpdateChange change in update.Changes)
            {
                Write(change.Name, (change.Before.Length > 0 ? change.Before : "(empty)") + " -> " + change.After);
            }
            foreach (string note in update.Notes) { WriteNote(note); }
            foreach (string question in update.Questions) { output.WriteLine("Check: " + question); }
            if (update.MissingScripts.Count > 0)
            {
                output.WriteLine("Add a script with --script \"" + @"After install <folder>\Set-Sample.ps1" + "\".");
            }
            if (update.Questions.Count == 0 || line.Has("--allow-changes")) { return true; }
            output.WriteLine("Nothing was built. If this is all right, add --allow-changes.");
            return false;
        }

        private int Rebuild()
        {
            line.Allow("--packages", "--type", "--replace");
            PackagesFolder packages = OpenPackages();
            SavedPackage saved = FindSaved(packages, GetOnlyValue("a package name"));
            WriteOrigin(saved);
            if (saved.NotUsed.Length > 0) { WriteNote(saved.NotUsed); }
            return Describe(new PackageBuilder(packages, OpenWrapper(), Scanner).Rebuild(saved, line.Has("--replace")));
        }

        private int BuildAgain(PackagesFolder packages, Source source, PackageOptions options, SavedPackage madeFrom)
        {
            PackagePlan plan = PackagePlan.Create(source, options);
            return Describe(new PackageBuilder(packages, OpenWrapper(), Scanner)
                .Build(source, plan, line.Has("--replace"), madeFrom));
        }

        private int Describe(BuildResult result)
        {
            WriteCheck(result.Check);
            output.WriteLine("Built: " + result.PackageFolder);
            output.WriteLine("Next: test it on a test PC, then publish it.");
            return Done;
        }

        private void WriteOrigin(SavedPackage saved) => Write("Choices from", saved.Origin);

        /// <summary>The build in Generated, or else the live version, as SavedPackage.ListNewest does.</summary>
        private SavedPackage FindSaved(PackagesFolder packages, string name)
        {
            string type = line.Get("--type") ?? "";
            SavedPackage[] found = SavedPackage.List(packages)
                .Where(saved => saved.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                    && (type.Length == 0 || saved.Type.Equals(type, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(saved => saved.Problem.Length > 0).ThenBy(saved => saved.Published != null).ToArray();
            if (found.Length == 0) { throw new PackageException("There is no package " + name + "."); }
            if (found.Select(saved => saved.Type).Distinct().Count() > 1)
            {
                throw new PackageException(name + " is there under more than one type. Say which with --type.");
            }
            if (found[0].Problem.Length > 0) { throw new PackageException(found[0].Problem); }
            return found[0];
        }

        private int BuildUpdates()
        {
            var bulk = new BulkUpdate(OpenPackages(), OpenWrapper(), FindHelper(), Scanner);
            IReadOnlyList<NewerInstaller> found = bulk.Find();
            string unknown = line.Values.FirstOrDefault(name => !found.Any(entry => IsNamed(entry, name)));
            if (unknown != null) { throw new PackageException("Intake has no newer installer for " + unknown + "."); }
            NewerInstaller[] chosen = found.Where(entry => line.Values.Count == 0
                || line.Values.Any(name => IsNamed(entry, name))).ToArray();
            int built = 0;
            foreach (NewerInstaller installer in chosen)
            {
                UpdateOutcome outcome = bulk.Build(installer, line.Has("--allow-changes"), line.Has("--replace"));
                bool isBuilt = outcome.Result != null;
                if (isBuilt) { built++; }
                Write(installer.Package.Name, installer.Package.AppVersion + " -> " + installer.Version + ", "
                    + (isBuilt ? "built" : "NOT BUILT"));
                output.WriteLine("    Choices from: " + installer.Package.Origin);
                foreach (string note in isBuilt ? outcome.Notes : new string[0]) { WriteNote(note); }
                if (outcome.Problem.Length > 0) { output.WriteLine("    Problem: " + outcome.Problem); }
                foreach (string reason in outcome.Reasons) { output.WriteLine("    Check: " + reason); }
            }
            output.WriteLine(built + " built, " + (chosen.Length - built) + " not built.");
            if (built > 0) { output.WriteLine("Next: test each one on a test PC, then publish it."); }
            return built == chosen.Length ? Done : DoneWithProblems;
        }

        private static bool IsNamed(NewerInstaller installer, string name)
        {
            return installer.Package.Name.Equals(name, StringComparison.OrdinalIgnoreCase);
        }

        private int ShowDetails()
        {
            line.Allow("--packages", "--type", "--note", "--download-address", "--instructions", "--latest-version");
            PackagesFolder packages = OpenPackages();
            SavedPackage saved = FindSaved(packages, GetOnlyValue("a package name"));
            PackageDetails details = saved.Details;
            if (details.Problem.Length > 0) { throw new PackageException(details.Problem); }
            if (line.Has("--note") || line.Has("--download-address") || line.Has("--instructions")
                || line.Has("--latest-version"))
            {
                details.Note = line.Get("--note") ?? details.Note;
                details.Address = line.Get("--download-address") ?? details.Address;
                details.Instructions = line.Get("--instructions") ?? details.Instructions;
                details.LatestVersion = line.Get("--latest-version") ?? details.LatestVersion;
                string problem = PackageDetails.GetVersionProblem(details.LatestVersion);
                if (problem.Length > 0) { throw new UsageException("--latest-version: " + problem); }
                details.Save(packages, saved.Type, saved.Name);
            }
            Write("Download", details.Address);
            Write("Instructions", details.Instructions);
            Write("Latest version", details.LatestVersion + (saved.HasNewerVersion ? ", newer than the package's "
                + saved.AppVersion : ""));
            Write("Note", details.Note);
            return Done;
        }

        private int Export()
        {
            line.Allow("--packages", "--type", "--replace");
            if (line.Values.Count != 2) { throw new UsageException("export needs a package name and a new file"); }
            SavedPackage saved = FindSaved(OpenPackages(), line.Values[0]);
            string file = line.Values[1];
            if (FileStore.FileExists(file) && !line.Has("--replace"))
            {
                throw new PackageException("This file is already there. Add --replace to replace it: " + file);
            }
            FileStore.WriteText(file, saved.Export());
            output.WriteLine("Saved the choices for " + saved.Name + " in " + file);
            WriteOrigin(saved);
            if (saved.NotUsed.Length > 0) { WriteNote(saved.NotUsed); }
            output.WriteLine("The installer is not in it.");
            return Done;
        }

        private int Import()
        {
            line.Allow("--packages", "--main", "--unpacker", "--allow-changes", "--replace", "--app-version",
                "--minimum-version", "--script");
            if (line.Values.Count != 2)
            {
                throw new UsageException("import needs a file with choices and an installer");
            }
            PackagesFolder packages = OpenPackages();
            SavedPackage saved = SavedPackage.Import(line.Values[0]);
            int result = Update(packages, saved);
            if (result == Done) { saved.Details.CopyTo(packages, saved.Type, saved.Name); }
            return result;
        }

        private int ListUpdates()
        {
            line.Allow("--packages", "--build", "--allow-changes", "--replace", "--unpacker");
            if (line.Has("--build")) { return BuildUpdates(); }
            line.Allow("--packages");
            if (line.Values.Count > 0) { throw new UsageException("updates only takes names with --build"); }
            IReadOnlyList<NewerInstaller> found = NewerInstaller.FindAll(OpenPackages());
            foreach (NewerInstaller installer in found)
            {
                string version = installer.Version.Length == 0 ? "a version it doesn't say" : installer.Version;
                Write(installer.Package.Name, installer.Problem.Length > 0 ? "Can't be read: " + installer.Problem
                    : installer.Package.AppVersion + " -> " + version);
                output.WriteLine("    " + installer.Path);
            }
            if (found.Count == 0) { output.WriteLine("There are no newer installers in Intake."); }
            return found.Any(installer => installer.Problem.Length > 0) ? DoneWithProblems : Done;
        }

        private int List()
        {
            line.Allow("--packages", "--type");
            PackagesFolder packages = OpenPackages();
            if (line.Values.Count > 0) { return ListVersions(packages, GetOnlyValue("a package name")); }
            string type = line.Get("--type") ?? "";
            List<SavedPackage> found = SavedPackage.List(packages)
                .Where(package => type.Length == 0 || package.Type.Equals(type, StringComparison.OrdinalIgnoreCase))
                .OrderBy(package => package.Name, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (SavedPackage package in found)
            {
                string place = package.Published == null ? "In Generated"
                    : package.Published.Id + ", " + package.Published.Status;
                string use = package.Use == PackageUse.Plain ? "Without the wrapper. "
                    : package.Use == PackageUse.Tool ? "A tool. " : "";
                string newer = package.HasNewerVersion ? ". " + package.Details.LatestVersion + " is out" : "";
                Write(package.Name, package.Type + ". " + use
                    + (package.Problem.Length > 0 ? package.Problem : place + newer));
            }
            if (found.Count == 0) { output.WriteLine("There are no packages yet."); }
            return found.Any(package => package.Problem.Length > 0) ? DoneWithProblems : Done;
        }

        private int ListVersions(PackagesFolder packages, string name)
        {
            string type = packages.FindType(packages.GetBuilt, name, line.Get("--type") ?? "");
            foreach (SavedPackage version in SavedPackage.ListVersions(packages, type, name))
            {
                PublishedVersion published = version.Published;
                Write(published.Id + (published.IsLive ? " *" : ""), published.Status + ", "
                    + published.PublishedAt.ToString("yyyy-MM-dd HH:mm") + " by " + published.PublishedBy
                    + (published.Note.Length > 0 ? ". " + published.Note : ""));
            }
            output.WriteLine("* is the live version.");
            return Done;
        }

        private int Publish()
        {
            line.Allow("--packages", "--type", "--note");
            string name = GetOnlyValue("a package name");
            PackagesFolder packages = OpenPackages();
            string type = packages.FindType(packages.GetGenerated, name, line.Get("--type") ?? "");
            WritePublished(name, CreatePublisher(packages).Publish(type, name, line.Get("--note") ?? ""));
            return Done;
        }

        private int Rollback()
        {
            line.Allow("--packages", "--type", "--note", "--to");
            string name = GetOnlyValue("a package name");
            string version = line.Get("--to") ?? throw new UsageException("rollback needs --to and a version");
            PackagesFolder packages = OpenPackages();
            string type = packages.FindType(packages.GetBuilt, name, line.Get("--type") ?? "");
            WritePublished(name, CreatePublisher(packages).Rollback(type, name, version, line.Get("--note") ?? ""));
            return Done;
        }

        private int SetStatus()
        {
            line.Allow("--packages", "--type", "--note", "--to");
            string name = GetOnlyValue("a package name");
            string status = line.Get("--to") ?? throw new UsageException("status needs --to and a status");
            PackagesFolder packages = OpenPackages();
            string type = packages.FindType(packages.GetBuilt, name, line.Get("--type") ?? "");
            PublishedVersion live =
                CreatePublisher(packages).SetStatus(type, name, status, line.Get("--note") ?? "");
            output.WriteLine(name + " " + live.Id + " is now " + live.Status + ".");
            return Done;
        }

        private void WritePublished(string name, PublishResult result)
        {
            foreach (string warning in result.Warnings) { output.WriteLine("Warning: " + warning); }
            output.WriteLine("Live: " + name + " " + result.Version.Id + ", " + result.Version.Status);
            output.WriteLine("  " + result.PackageFolder);
        }
    }
}
