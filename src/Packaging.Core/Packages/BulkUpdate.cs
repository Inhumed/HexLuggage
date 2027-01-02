using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Packaging.Files;
using Packaging.Installers;

namespace Packaging.Packages
{
    /// <summary>What an update of one package would do, or did.</summary>
    public sealed class UpdateOutcome
    {
        internal UpdateOutcome(NewerInstaller installer) => Installer = installer;

        public NewerInstaller Installer { get; }
        /// <summary>Why the packager should look first. Each one can be allowed.</summary>
        public IReadOnlyList<string> Reasons { get; internal set; } = new string[0];
        /// <summary>Good to know, but no reason to stop.</summary>
        public IReadOnlyList<string> Notes { get; internal set; } = new string[0];
        /// <summary>Why it can't be built at all. Empty when it can.</summary>
        public string Problem { get; internal set; } = "";
        /// <summary>The new build. Null when nothing was built.</summary>
        public BuildResult Result { get; internal set; }
    }

    /// <summary>
    /// Updates packages with the newer installers in Intake. One that fails doesn't stop the others.
    /// </summary>
    public sealed class BulkUpdate
    {
        private readonly PackagesFolder packages;
        private readonly WrapperFiles wrapper;
        private readonly string sevenZip;
        private readonly VirusScanner scanner;

        /// <param name="packages">The Packages folder.</param>
        /// <param name="wrapper">The wrapper for the new builds.</param>
        /// <param name="sevenZip">7z.exe, or null to do without.</param>
        /// <param name="scanner">Looks at every new package. Null scans nothing.</param>
        public BulkUpdate(PackagesFolder packages, WrapperFiles wrapper, string sevenZip, VirusScanner scanner = null)
        {
            this.packages = packages;
            this.wrapper = wrapper;
            this.sevenZip = sevenZip;
            this.scanner = scanner;
        }

        /// <summary>The newest installer in Intake for each package that has one.</summary>
        public IReadOnlyList<NewerInstaller> Find() => ChooseNewest(NewerInstaller.FindAll(packages));

        /// <summary>The newest installer in another folder for each package that has one there.</summary>
        public IReadOnlyList<NewerInstaller> FindIn(string folder)
        {
            return ChooseNewest(NewerInstaller.FindIn(packages, folder));
        }

        private static IReadOnlyList<NewerInstaller> ChooseNewest(IReadOnlyList<NewerInstaller> all)
        {
            return all
                .GroupBy(found => found.Package.Type + "|" + found.Package.Name)
                .Select(NewerInstaller.PickNewest)
                .OrderBy(found => found.Package.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Says what an update would do. Makes nothing.</summary>
        public UpdateOutcome Check(NewerInstaller installer, CancellationToken stop = default(CancellationToken))
        {
            return Run(installer, stop, (outcome, update, build) => { });
        }

        /// <summary>Builds an update in Generated, unless there is a reason to look first.</summary>
        /// <param name="installer">The package and its new installer.</param>
        /// <param name="allowReasons">Build it although there are reasons to look first.</param>
        /// <param name="replace">Replace a build that is already in Generated.</param>
        public UpdateOutcome Build(NewerInstaller installer, bool allowReasons, bool replace)
        {
            return Run(installer, CancellationToken.None, (outcome, update, build) =>
            {
                if (update.Questions.Count > 0 && !allowReasons) { return; }
                if (HasBuild(installer.Package) && !replace) { return; }
                update.Options.Replace = replace;
                outcome.Result = build(update.Options);
            });
        }

        private UpdateOutcome Run(NewerInstaller installer, CancellationToken stop,
            Action<UpdateOutcome, PackageUpdate, Func<PackageOptions, BuildResult>> work)
        {
            var outcome = new UpdateOutcome(installer) { Problem = installer.Problem };
            if (outcome.Problem.Length > 0) { return outcome; }
            try
            {
                Read(installer, stop, (update, build) =>
                {
                    var reasons = new List<string>(update.Questions);
                    if (HasBuild(installer.Package))
                    {
                        reasons.Add("Generated already has a build of it, which would be replaced.");
                    }
                    outcome.Reasons = reasons;
                    outcome.Notes = update.Notes;
                    work(outcome, update, build);
                });
            }
            catch (Exception error) when (error is PackageException || error is InstallerException
                || error is IOException || error is UnauthorizedAccessException)
            {
                outcome.Problem = error.Message;
            }
            return outcome;
        }

        private void Read(NewerInstaller installer, CancellationToken stop,
            Action<PackageUpdate, Func<PackageOptions, BuildResult>> use)
        {
            SavedPackage saved = installer.Package;
            var builder = new PackageBuilder(packages, wrapper, scanner);
            if (saved.Use != PackageUse.Wrapper)
            {
                PlainSource files = PlainSource.Read(installer.Path);
                if (files.Main != null) { ThrowIfNotValid(files.Main); }
                use(PackageUpdate.Create(saved, files), options => builder.BuildPlain(files, options));
                return;
            }
            // In a folder, the file that looked like the old installer starts the install.
            string main = installer.Path == installer.File ? "" : Path.GetFileName(installer.File);
            using (Source source = new SourceInspector(new Unpacker(sevenZip)).Inspect(installer.Path, main, stop))
            {
                ThrowIfNotValid(source.Outer);
                use(PackageUpdate.Create(saved, source),
                    options => builder.Build(source, PackagePlan.Create(source, options), options.Replace));
            }
        }

        private bool HasBuild(SavedPackage saved)
        {
            return FileStore.FolderExists(FileStore.Combine(packages.GetGenerated(saved.Type, saved.Name), "Build"));
        }

        /// <summary>A signature that doesn't match its file can't be allowed.</summary>
        public static void ThrowIfNotValid(InstallerInfo file)
        {
            if (file.Signature.State != SignatureState.NotValid) { return; }
            throw new PackageException("The signature of " + file.FileName + " is not valid. Get it again from its "
                + "maker.");
        }
    }
}
