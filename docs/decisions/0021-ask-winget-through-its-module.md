# 0021. winget is asked through Microsoft's module, which the plugin brings along

- **Date:** 2027-01-01
- **Status:** Accepted

## Context
Version check needs the newest version of an app from winget. The command `winget` prints tables for people: in the language of Windows, and cut
off where the window ends. Microsoft also has a PowerShell module that returns real values. It isn't a part of Windows.

## Decision
- The plugin brings its own copy of Microsoft.WinGet.Client, and never uses one that is installed on the PC.
- The repository doesn't hold the copy. The build gets one fixed version from Microsoft's gallery, and stops when its SHA-512 is another one.
- Only the files for Windows PowerShell on a 64-bit Intel or AMD PC are kept, with Microsoft's notices. That is 10 MB instead of 53.
- A small script uses the module, and the plugin's program does the rest. So one script is all that needs winget.
- Only the source `winget` is asked, never the Microsoft Store.
- A package is linked by a person, as with the CVE list ([decision 0014](0014-link-products-by-hand.md)).

## Alternatives considered
- **Read what the command `winget` prints:** nothing to bring along, but it breaks with another language or a long name.
- **Ask each packager to install the module:** smaller, but each PC could have another version, and nobody approved it.
- **Read winget's list without winget:** no need for winget on the PC, but its format isn't documented as something to rely on.

## Consequences
- An administrator approves Microsoft's files together with the plugin. A new version of the module is a new version of the plugin.
- Somebody has to raise the module's version and its SHA-512 now and then, in `src/Packaging.VersionCheck/Packaging.VersionCheck.csproj`.
- The first build needs internet access to `cdn.powershellgallery.com`.
- PCs with an ARM processor can't use the plugin yet.
