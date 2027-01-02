using System;
using System.IO;
using System.Text;
using System.Threading;
using Packaging.Files;

namespace Packaging.Packages
{
    /// <summary>
    /// Keeps two people from changing the same package at once. Windows drops the lock when the tool closes or
    /// crashes, also on a share, so an old lock never has to be removed by hand.
    /// </summary>
    public sealed class PackageLock : IDisposable
    {
        private const string LockName = "Package.lock";

        private readonly FileStream stream;
        private readonly string path;

        private PackageLock(FileStream stream, string path)
        {
            this.stream = stream;
            this.path = path;
        }

        /// <summary>
        /// Reserves the build of a package in Generated, from opening it until it is built again. Others can still
        /// read it.
        /// </summary>
        public static PackageLock Edit(PackagesFolder packages, string type, string name)
        {
            return Take(GetEditPath(packages, type, name), " is changing " + name + " right now, so others "
                + "have to wait.");
        }

        /// <summary>Reserves the published versions, for the short time that one of them goes live.</summary>
        internal static PackageLock Publish(string home)
        {
            return Take(FileStore.Combine(home, LockName), " is publishing or changing this package right now. Try "
                + "again in a few minutes.");
        }

        /// <summary>True when this lock, taken with Edit, is the one for this package.</summary>
        public bool IsFor(PackagesFolder packages, string type, string name)
        {
            return path.Equals(GetEditPath(packages, type, name), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Takes the edit lock, unless the caller has it already. Then it returns null.</summary>
        internal static PackageLock EditUnlessHeld(PackageLock held, PackagesFolder packages, string type, string name)
        {
            if (held == null || !held.IsFor(packages, type, name)) { return Edit(packages, type, name); }
            if (held.IsHeld) { return null; }
            throw new PackageException("The connection to the Packages folder was cut off for a while, so somebody "
                + "else may have changed " + name + ". Nothing was changed. Open it again.");
        }

        /// <summary>
        /// False when the connection to the share was cut off since. Then Windows gave the lock up, and somebody else
        /// can have had it in the meantime.
        /// </summary>
        public bool IsHeld
        {
            get
            {
                try
                {
                    WriteOwner(stream);
                    return true;
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException
                    || error is ObjectDisposedException)
                {
                    return false;
                }
            }
        }

        /// <summary>Changes a file that others change too. Waits a few seconds when somebody is busy with it.</summary>
        internal static void Wait(string file, Action work)
        {
            // The work is outside the loop in there, so it is never done twice.
            using (WaitFor(file)) { work(); }
        }

        /// <summary>The same, for work that isn't all in one place. The caller gives it back.</summary>
        internal static PackageLock WaitFor(string file)
        {
            const int attempts = 20;
            for (int attempt = 1; ; attempt++)
            {
                try { return Take(file + ".lock", " is changing " + Path.GetFileName(file) + ". Try again."); }
                catch (PackageException) when (attempt < attempts) { Thread.Sleep(250); }
            }
        }

        // Beside the package's folder and not in it, because publishing removes that folder.
        private static string GetEditPath(PackagesFolder packages, string type, string name)
        {
            return packages.GetGenerated(type, name) + ".lock";
        }

        private static PackageLock Take(string path, string message)
        {
            FileStore.CreateFolder(Path.GetDirectoryName(path));
            string file = LongPath.Extend(path);
            const int attempts = 5;
            for (int attempt = 1; ; attempt++)
            {
                try { return new PackageLock(Open(file), path); }
                catch (IOException error) when (File.Exists(file))
                {
                    throw new PackageException(ReadOwner(file) + message, error);
                }
                // Somebody is just giving it up. For a moment, the file is then neither there nor can it be made.
                catch (Exception error) when (attempt < attempts
                    && (error is IOException || error is UnauthorizedAccessException))
                {
                    Thread.Sleep(100);
                }
            }
        }

        private static FileStream Open(string file)
        {
            // Others may read who has it, but not take it.
            var stream = new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 4096,
                FileOptions.DeleteOnClose);
            try
            {
                WriteOwner(stream);
                return stream;
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        /// <summary>The PC too, because one person can have the tool open on two of them.</summary>
        private static void WriteOwner(FileStream stream)
        {
            byte[] owner = Encoding.UTF8.GetBytes(Environment.UserName + " on " + Environment.MachineName);
            stream.Position = 0;
            stream.Write(owner, 0, owner.Length);
            stream.Flush(flushToDisk: true);
        }

        public void Dispose()
        {
            try { stream.Dispose(); }
            // The connection is gone, and the lock with it.
            catch (IOException) { }
        }

        private static string ReadOwner(string file)
        {
            try
            {
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream))
                {
                    string owner = reader.ReadToEnd();
                    return owner.Length > 0 ? owner : "Someone";
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                // The name is only a help. That the package is in use is already known.
                return "Someone";
            }
        }
    }
}
