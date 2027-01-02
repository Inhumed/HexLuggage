# Dependencies

## PCs that receive a package
Nothing extra. A package needs Windows PowerShell 5.1, which is part of Windows, and carries everything else itself.

A package that waits for a presentation to end also holds a small program of ours, `Packaging.Presentation.exe`. It needs .NET
Framework 4, which is part of Windows too. It isn't signed. Where application control only allows known programs, an administrator
allows this file. Otherwise the package's log warns, and the install goes on ([decision 0015](decisions/0015-small-program-sees-a-presentation.md)).

## The packager's PC
The packager is the person who makes packages with this tool.

| Needed | For | Where it comes from |
|---|---|---|
| .NET Framework 4.8 | Running the tool | Part of Windows 10 (from version 1903) and Windows 11 |
| `Newtonsoft.Json.dll` | Reading and writing settings files | In the tool's folder |
| Microsoft.WinGet.Client 1.30.320, MIT License, only for the plugin Version check | Asking winget for newer versions. winget itself has to be on the PC | In the plugin's folder, with Microsoft's notices. The build gets it from [Microsoft's gallery](https://www.powershellgallery.com/packages/Microsoft.WinGet.Client/) ([decision 0021](decisions/0021-ask-winget-through-its-module.md)) |
| Microsoft.Identity.Client 4.94.0 with its part for Windows, MIT License, only for the plugins News by email and HexHerald | Signing in with a work account through Windows | In the folders of the two plugins. The build gets it from [nuget.org](https://www.nuget.org/packages/Microsoft.Identity.Client.Broker/) ([decision 0023](decisions/0023-send-email-with-windows-sign-in.md)) |
| 7-Zip, optional | Looking inside more kinds of EXE, such as NSIS | [7-zip.org](https://7-zip.org), installed by the packager or IT |
| `IntuneWinAppUtil.exe`, only for Intune | Making `.intunewin` files | [Microsoft](https://github.com/microsoft/Microsoft-Win32-Content-Prep-Tool). A packager packages it once as a tool, and everybody uses that one |
| Windows Sandbox, optional | Testing a package, asking an unknown installer for its help, and letting a maker's program download its files | Part of Windows Pro, Enterprise and Education. An administrator turns it on |

Without 7-Zip, the tool still opens WiX bundles, Windows cabinets, ZIP files, MSI files that are stored as they are and, on
newer versions of Windows, 7z files. When it can't read a part of an EXE, it says so. Keep 7-Zip up to date, because it opens
files from outside. The reasons are in [decision 0006](decisions/0006-look-inside-without-7-zip.md).

## Building the tool from its source
The .NET SDK, and internet access to `api.nuget.org` and `cdn.powershellgallery.com` for the first build. The tests also use xunit, Pester and PSScriptAnalyzer.
