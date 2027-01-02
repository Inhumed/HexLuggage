# 0025. See what an installer changes by looking before and after, in Windows Sandbox

- **Date:** 2027-01-01
- **Status:** Accepted

## Context
For detection, cleaning and turning off updaters, a packager has to know what an installer really does. An MSI says some of it, and an EXE nothing.

## Decision
- The package is installed in Windows Sandbox, as SYSTEM, through a task that Windows starts there. So it is the same run as with BMC and Intune.
- A program of ours looks at all files and the registry before and after, and compares. Services, tasks, shortcuts, firewall rules and installed
  apps all come from these two lists.
- What Windows changes by itself is found in the same sandbox: one look, a minute without an installer, and another look. A short fixed list
  names the places that always change.
- The same program runs in the sandbox and for the tool. It refuses to install anything unless it is in the sandbox.
- It only suggests. A cleaning script names only what was new and has the app's own name, without its maker's.
- What comes out of the sandbox is not trusted: it is shown as text, has a size limit, and can't bring a command into the script.

## Alternatives considered
- **Watch the installer while it runs (Process Monitor, Sysmon):** shows each step, but needs a driver, and the tool ships none.
- **A second sandbox without an installer:** cleaner, but twice the time, and Windows does something else each time.
- **Make an MSI from the differences:** that is what repackaging is, and the tool wraps the maker's installer instead.
- **PowerShell for the looks:** nothing to copy into the sandbox, but far slower for hundreds of thousands of files and values.

## Consequences
- It needs Windows Sandbox, and takes about ten minutes.
- What happens only after a restart, or only on a PC with other apps, is not seen.
- This job can have a network too, when a person allows it for that run. Until now only a download had one
  ([decision 0011](0011-download-in-windows-sandbox.md)).
- The sandbox script has a new kind of job, `Program`, that other plugins can use too.
