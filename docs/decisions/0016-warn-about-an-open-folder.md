# 0016. A package protects its logs and warns about its own folder

- **Date:** 2027-01-01
- **Status:** Accepted for the log folder and the warning. How the folder with the packages gets closed: [decision 0017](0017-close-the-install-folder.md)

## Context
BMC puts packages in a folder such as `C:\Install` and runs them as SYSTEM. A folder made directly in `C:\` lets every signed-in
user create and change files in it. On a virtual machine, a user without administrator rights could add files to a package, open
its log for writing and make a new package folder. With that, a user can make SYSTEM run or overwrite what they want.

## Decision
- **The log folder gets its own permissions,** because only packages use it: SYSTEM and administrators may change it, users may read
  it. A folder that a user made, or a link, is renamed and never used. The log stays open during the run, so nobody can swap the
  folder behind it.
- **The package's own folder is only looked at.** When users can change it, the log gets a warning and the run goes on.
- **Stopping (70032) and closing the folder are settings that are off.** Both can stop work that goes well today, so the people who
  run the PCs have to decide.

## Alternatives considered
- **Always stop.** Safe to look at, but on PCs where the folder is open no package would run any more, not even the one that fixes it.
- **Always close the folder.** Other tools or people may write there. A package shouldn't change what isn't its own without being asked.
- **Look before the first module loads.** A module is code too, so a changed one runs before the check. But whoever can change a
  module can change `Invoke-Package.ps1` beside it in the same way, and the check with it. It would only move the code around.
- **Check the hashes again.** They are in the same folder, so whoever changes a file can change its hash too.
- **Sign the scripts.** [Decision 0002](0002-sign-nothing.md) rules that out.

## Consequences
- The check finds an open door, and not whether somebody went through it. A package that was changed can leave out the check, and
  there is a moment between BMC's copy and the start. Only permissions set before the first package close that gap: one rule per PC
  in BMC or Group Policy, or an install folder in Program Files.
- Files that users could write to in the log folder before are kept in the same folder. Only the permissions change, or the whole
  folder is renamed.
- Every package carries one more module, `Packaging.Rights`. It has the same rules as the tool's check of its folder with plugins
  (`FolderGuard.cs`), except that the account that runs the package counts as trusted.
