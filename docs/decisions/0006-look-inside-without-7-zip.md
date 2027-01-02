# 0006. Look inside installers without shipping 7-Zip

- **Date:** 2026-12-30
- **Status:** Accepted

Replaces [0005](0005-ship-7-zip.md).

## Context
Some EXE installers hold an MSI, and packaging that MSI is often better. The tool may need something extra on the
packager's PC, but the PCs that receive packages must not. So the question was what we can do without 7-Zip.

## What each kind of file needs
| Inside the EXE | Opened by | Sources |
|---|---|---|
| WiX bundle, Windows cabinet, IExpress | Windows (`setupapi.dll`) | [Extracting files from cabinets](https://learn.microsoft.com/en-us/windows/win32/setupapi/extracting-files-from-cabinets) |
| MSI stored as it is | Our own code | Tested with MSI files of our own |
| ZIP | .NET Framework | [ZIP support in .NET](https://learn.microsoft.com/en-us/dotnet/standard/io/zip-tar-best-practices) |
| 7z | Windows (`tar.exe`), when that version of Windows can | [tar in Windows](https://learn.microsoft.com/en-in/windows/tar/) |
| NSIS | 7-Zip only | [NSIS: can I decompile an installer?](https://nsis.sourceforge.io/Can_I_decompile_an_existing_installer) |
| Inno Setup | Nothing here, 7-Zip neither | Its EXE is always run |
| InstallShield and other makers' own packing | Often nothing | [InstallShield's switches](https://docs.revenera.com/isxhelp30/Content/helplibrary/IHelpSetup_EXECmdLine.htm) |

## Decision
- The tool holds no 7-Zip. It opens the first four rows by itself.
- When 7-Zip is installed on the packager's PC, the tool uses it to look inside an EXE. `--unpacker "<7z.exe>"` names another
  one, and `--unpacker none` leaves it out.
- The tool says when parts could not be read, and when 7-Zip was used.
- 7-Zip never goes into a package.

## Alternatives considered
- **Our own code for NSIS:** NSIS packs with three methods, and its makers never meant its instructions to stay the same
  between versions. It is a lot to keep right, and gains little, because an NSIS installer is always run as an EXE.
- **A C# library such as [SharpCompress](https://www.nuget.org/packages/SharpCompress/0.50.7):** opens ZIP and 7z, but its list has no
  NSIS or cabinets. It adds three files to the tool for what Windows and .NET already do.
- **The makers' own switches,** such as InstallShield's `/a` or [Advanced Installer's `/extract`](https://www.advancedinstaller.com/extract-msi-from-exe.html):
  these start the installer. An installer that doesn't know the switch may install, so this belongs on a test PC.
- **PowerShell:** it would call the same parts of Windows and .NET, so it opens nothing more.

## Consequences
- An MSI in a format that nothing here opens is not found. Then the EXE is run with its own silent arguments, or the
  packager extracts the MSI and chooses it.
- Older versions of Windows may not open 7z files. The tool then says that parts could not be read.
- Whoever installs 7-Zip keeps it up to date, so open item OI-012 is closed.
