# 0005. Ship 7-Zip to look inside installers

- **Date:** 2026-12-30
- **Status:** Superseded by [0006](0006-look-inside-without-7-zip.md) on 2026-12-30

## Context
Some installers only start another one. The tool has to find an MSI inside an EXE without running the EXE.

## Decision
The tool's folder holds `7z.exe`, `7z.dll` and their license, unchanged. `tools/New-ToolFolder.ps1` downloads one fixed
version from the 7-Zip project and checks its hash. The repository holds no copy. Our own code only finds the cabinets of
a WiX bundle, because 7-Zip does not open those.

## Alternatives considered
- **Our own unpacking code:** many formats, each with its own mistakes to make.
- **Use the 7-Zip that is on the PC:** not every PC has it, and the version would differ.
- **Run the EXE and watch it:** changes the PC. The design keeps that for a test PC, when nothing else works.

## Consequences
- The license (GNU LGPL, with a restriction on unRAR code and parts under BSD) allows this when the license text goes along.
- 7-Zip opens files from outside, and each version of 2026 fixed weak spots. A new version means changing the version and
  two hashes in one script. Who does that is open item OI-012.
- 7-Zip can't open files made with Inno Setup. The tool says so.
- Without 7-Zip in the folder everything else works, and the tool says that nobody looked inside.
