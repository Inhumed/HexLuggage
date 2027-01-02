# 0004. Build the tool on .NET Framework 4.8

- **Date:** 2026-12-30
- **Status:** Accepted

## Context
The wizard and command line are C# and nothing is signed. They must open on a packager's work PC without an install.

## Decision
The C# code targets .NET Framework 4.8, with WPF for the wizard's windows. It uses C# 7.3, the version that goes with it.

## Alternatives considered
- **.NET 10 with its Desktop Runtime:** newer and handles long paths by itself, but the runtime has to be installed and
  kept up to date on every packager's PC. It was not tested on a work PC.
- **.NET 10 with the runtime inside:** no install, but a much larger program that must be rebuilt for each security fix
  of .NET.

## Consequences
- Windows 11 already has it, and an unsigned test app opened on a work PC from three places.
- 4.8 stops at 260 characters for a path. `LongPath` adds the `\\?\` prefix and all file work goes through `FileStore`.
  Tested on a GitHub Windows machine with Windows' own long path setting on and off, and on a network share.
- Windows Installer can't open an MSI with a longer path, so the tool reads a temporary copy of it.
- Light and dark themes have to be made by us.
- The core has no windows and avoids what only 4.8 has, except for calls to Windows itself. That keeps a later move cheap.
