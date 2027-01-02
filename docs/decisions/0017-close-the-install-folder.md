# 0017. One script closes two folders, and packages with a secret go to the second

- **Date:** 2027-01-01
- **Status:** Accepted and built. Rolling it out waits until the tool is in active use ([the list](../rollout.md))

## Context
[Decision 0016](0016-warn-about-an-open-folder.md): only permissions that are set before the first package really protect a package.
And a file with a secret can be read by every user of the PC while the package is there, which can be hours when it waits for an app
or for the next try. Hiding the value doesn't help, because the key is in the same package.

## Decision
- **One script, `Invoke-RM.InstallFolder.ps1`, closes both folders.** A BMC rule runs it. In the install folder, users may read and
  run. The second folder they can't open at all. It makes a folder that is missing.
- **It removes and takes over nothing.** What a user made in the folder before is named in the log, and the run ends with 1 until
  somebody has looked at it.
- **Everything in the folder gets the folder's permissions,** one by one where Windows didn't do it. Added on 2027-01-02, because
  97 files and folders kept the old ones in a test. A moved package does too. What an item has of its own stays, and nothing changes
  in a folder that a user owns.
- **Packages with a secret go to the closed folder,** unless the packager says otherwise. Its usual place is in Program Files, so
  nobody but administrators can write there, also on a PC where the script never ran. The package with the script goes there too.
- **Not when a part of it runs as the signed-in user,** who has to read the package. The tool refuses that and says why.
- **The wrapper takes the users' read access off secret files as soon as it starts,** for Intune and for an open folder. Not when
  a step runs as the signed-in user. Then the log says that they can be read.

## Alternatives considered
- **Close the install folder to readers too, and use one folder.** Apps that install as the signed-in user would stop working.
- **Commands in the rule instead of a script.** One line can set permissions, but can't find links or what users made, or say why
  it failed.
- **Use the wrapper's module for permissions.** The script would need more than one file, and would have to trust a module in the
  folder that it closes. So about a hundred lines exist twice: here and in `Packaging.Rights.psm1`.
- **Let the script take over what users made.** It can't know whether somebody changed it on purpose.

## Consequences
- The script changes the permissions of a folder that other tools may use. Without administrator rights, they can't write there any more.
- There is a short moment between BMC's copy and the start of the wrapper when users can read a secret, unless the folder is closed.
- The check for a presentation runs as the signed-in user, so a package in the closed folder leaves it out.
- The rules of a package with a secret name another folder than before. Change its destination path in BMC too.
