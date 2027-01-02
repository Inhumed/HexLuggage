# 0001. C# wizard, PowerShell wrapper in every package

- **Date:** 2026-12-24
- **Status:** Accepted

## Context
The tool has two halves: a wizard that builds packages, and code that runs on every PC the package is sent to.

## Decision
The wizard and command line are C#. Every package carries the same Windows PowerShell 5.1 wrapper, which reads its
settings from `Package.json`. No code is generated per app.

## Alternatives considered
- **C# throughout:** adds a program of our own to every package, which nobody can read or fix on the PC.
- **PowerShell throughout:** a large wizard with builders and plugins is harder to test and maintain in PowerShell.
- **Do nothing:** keeps the existing build, which this rebuild replaces.

## Consequences
- Windows already has what the wrapper needs, and support can read what a package does.
- One fix to the wrapper fits every package, but a published package keeps its old wrapper until it is rebuilt.
- The team maintains two languages.
