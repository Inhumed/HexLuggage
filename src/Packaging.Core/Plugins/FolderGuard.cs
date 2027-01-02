using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using Packaging.Files;

namespace Packaging.Plugins
{
    /// <summary>
    /// Keeps the folder with approved plugins in the hands of administrators. The tests replace it, because they don't
    /// run as one.
    /// </summary>
    public class FolderGuard
    {
        private const FileSystemRights Changing = FileSystemRights.WriteData | FileSystemRights.AppendData
            | FileSystemRights.WriteAttributes | FileSystemRights.WriteExtendedAttributes | FileSystemRights.Delete
            | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions
            | FileSystemRights.TakeOwnership;
        // Old programs can still write these two, which mean "everything" and "write".
        private const int GenericAll = 0x10000000;
        private const int GenericWrite = 0x40000000;

        private static readonly SecurityIdentifier Administrators =
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        private static readonly SecurityIdentifier LocalSystem =
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        private static readonly SecurityIdentifier Users =
            new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        // Windows' own installer service. Program Files belongs to it.
        private static readonly SecurityIdentifier TrustedInstaller =
            new SecurityIdentifier("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");

        /// <summary>True when this program runs with administrator rights.</summary>
        public virtual bool IsAdministrator
        {
            get
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
        }

        /// <summary>Says who else can change this file or folder, or gives an empty text.</summary>
        public virtual string GetProblem(string path)
        {
            string full = LongPath.Extend(path);
            FileSystemSecurity security = Directory.Exists(full)
                ? (FileSystemSecurity)new DirectoryInfo(full).GetAccessControl()
                : new FileInfo(full).GetAccessControl();
            var owner = (SecurityIdentifier)security.GetOwner(typeof(SecurityIdentifier));
            // An owner can always give themselves the rights.
            if (!IsTrusted(owner)) { return "it belongs to " + Describe(owner); }
            FileSystemAccessRule wrong = security.GetAccessRules(true, true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>().FirstOrDefault(rule => rule.AccessControlType == AccessControlType.Allow
                    && CanChange(rule.FileSystemRights) && !IsTrusted((SecurityIdentifier)rule.IdentityReference)
                    && !IsOnlyForNewFiles(rule));
            return wrong == null ? "" : Describe((SecurityIdentifier)wrong.IdentityReference) + " can change it";
        }

        /// <summary>Makes a folder that everybody can read and only administrators can change.</summary>
        public virtual void Protect(string folder)
        {
            const InheritanceFlags everything = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.SetOwner(Administrators);
            foreach (SecurityIdentifier trusted in new[] { Administrators, LocalSystem })
            {
                security.AddAccessRule(new FileSystemAccessRule(trusted, FileSystemRights.FullControl, everything,
                    PropagationFlags.None, AccessControlType.Allow));
            }
            security.AddAccessRule(new FileSystemAccessRule(Users, FileSystemRights.ReadAndExecute, everything,
                PropagationFlags.None, AccessControlType.Allow));
            string full = LongPath.Extend(folder);
            // With the rights from the start, so there is no moment at which others can write.
            if (!Directory.Exists(full)) { Directory.CreateDirectory(full, security); }
            else { new DirectoryInfo(full).SetAccessControl(security); }
        }

        /// <summary>Gives a file or folder to the administrators, instead of to the one who made it.</summary>
        public virtual void GiveToAdministrators(string path)
        {
            string full = LongPath.Extend(path);
            if (Directory.Exists(full))
            {
                var folder = new DirectorySecurity();
                folder.SetOwner(Administrators);
                new DirectoryInfo(full).SetAccessControl(folder);
                return;
            }
            var file = new FileSecurity();
            file.SetOwner(Administrators);
            new FileInfo(full).SetAccessControl(file);
        }

        private static bool CanChange(FileSystemRights rights)
        {
            return (rights & Changing) != 0 || ((int)rights & (GenericAll | GenericWrite)) != 0;
        }

        private static bool IsTrusted(SecurityIdentifier account)
        {
            return account == Administrators || account == LocalSystem || account == TrustedInstaller;
        }

        /// <summary>
        /// The usual rule that gives the maker of a new file its rights. The file's own check covers it.
        /// </summary>
        private static bool IsOnlyForNewFiles(FileSystemAccessRule rule)
        {
            return (rule.PropagationFlags & PropagationFlags.InheritOnly) != 0
                && ((SecurityIdentifier)rule.IdentityReference).IsWellKnown(WellKnownSidType.CreatorOwnerSid);
        }

        private static string Describe(SecurityIdentifier account)
        {
            try { return account.Translate(typeof(NTAccount)).Value; }
            // An account that was removed has no name any more.
            catch (IdentityNotMappedException) { return account.Value; }
        }
    }
}
