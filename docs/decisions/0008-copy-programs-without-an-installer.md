# 0008. Copy a program without an installer, and list it in Windows

- **Date:** 2026-12-31
- **Status:** Accepted that such programs can be packaged. The way it is done is our choice, and not yet confirmed

## Context
Some programs are a single EXE, or a folder with several, and have no installer. The Sysinternals tools are the best-known
example. Nothing puts them on the PC, Windows doesn't list them, and nothing removes them. Many also ask each user to accept a
license the first time, so a script that starts one as SYSTEM waits forever.

## Decision
- A main step of the kind `Copy` copies the files of the package to a folder in `%ProgramFiles%`, and nowhere else. Only
  administrators can write there, so nobody can swap a program that others start, also when the folder is in the PATH.
- The package then adds its own entry to Windows' list of installed apps, with the folder and the version. BMC's inventory and
  Intune see it like any other app. The version is written last, so an entry with a version means that all files are there.
- Detection needs both that entry, with this version or a newer one, and the main program's file.
- The entry also says which folder belongs to the package. The package never replaces or removes a folder that it didn't make.
- A new version is copied beside the old one and checked, and only then takes its place. Files that it no longer has are gone.
- While a program in the folder runs, nothing changes and the package returns 70027.
- **When a later version has an installer,** the copy is moved aside until that has worked, and goes back when it fails. Added on
  2027-01-01. Before, the copy was removed first, so a failed install left the PC with neither.
- **PATH** is an option, off at first.
- **The license** is an option, off at first, and only there for programs of which we know how they remember the answer. The person who
  makes the package says yes for the whole organization. Each user gets the answer in their own part of the registry, with Active Setup,
  as in [decision 0007](0007-shortcut-on-own-desktop.md). SYSTEM gets it at once.

## Alternatives considered
- **A script of the packager's own:** works today, but everybody would write the copying, listing, detection and removal again.
- **Without the wrapper:** that is for scripts that do everything themselves. It has no log, no dry run and no detection.
- **Making an MSI around it:** needs another tool, and hides what happens.
- **Starting the tool with its own switch that accepts the license:** only helps the account that starts it, and some tools then
  start to work.

## Consequences
- ⚠ The value that accepts the Sysinternals license for all tools at once is described by others, not by Microsoft. A test
  on 2026-12-31 with the real tools shows that it covers most of them: of 75 started as SYSTEM, only ldmdump and portmon still asked.
  Those two have a value of their own, so the package sets three values. ⚠ notmyfault, livekd, cpustres and testlimit were not tried.
- After an uninstall, users who had the answer keep it. The next user no longer gets it.
- Sysmon is different. It installs a service with a command of its own, so package it as an installer.
- Microsoft lets an organization install the tools on its own devices, but not pass them on. So they are never part of this
  repository or of a build of this tool. See [Microsoft's questions about the license](https://learn.microsoft.com/en-us/sysinternals/license-faq).
