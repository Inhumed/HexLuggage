# 0009. Plugins run beside the tool, and an administrator approves each version

- **Date:** 2026-12-31
- **Status:** Accepted

## Context
Others should be able to add to the tool, such as a report or an upload to Intune, without changing it. Nothing in this project is
signed ([decision 0002](0002-sign-nothing.md)), so a signature can't show that a plugin is the right one. A plugin that hangs or
crashes must not cost somebody a half-made package.

## Decision
- A plugin is a program or a Windows PowerShell 5.1 script that the tool starts. They exchange JSON on standard input and output. The
  tool draws every page.
- An administrator approves the exact files on each PC. The approved copy is in a folder that only administrators can change, and one
  hash for all files is checked before each start.
- Plugins never run with administrator rights, and never change a package or a record themselves. They can ask the tool to keep a
  few values with a version.
- There is no field for a password, and no place to keep one.
- Everything that connects to Intune is one plugin, optional and late. The tool never signs in anywhere.

## Alternatives considered
- **Libraries that the wizard loads,** as many tools do: less work for each call, but a crash ends the wizard, .NET Framework
  can't unload one, and a later change of our own code can break each of them.
- **Checking a signature:** the usual answer, and not possible here.
- **A list of approved plugins in the Packages folder:** every packager can write there, so it would prove nothing.
- **Locking a plugin in,** so that it only reaches what it asked for: Windows has no simple way that also works for PowerShell and for
  signing in. So the page says openly that an approved plugin can do what its user can do.

## Consequences
- Somebody with administrator rights is needed on each PC, once for each version of a plugin.
- Each step starts a program. Windows PowerShell needs about a second for that.
- The addresses in `connectsTo` are a promise of the maker, and nothing checks them.
- ⚠ Rules that a company sets for scripts or programs, such as AppLocker, can still stop a plugin. Not tried yet.
