# Checklist: Packager.StatusReport 1.1.1

Filled in on 2027-01-01 by the maker. ⚠ Not ready for approval until every line is ticked.

## What it is
- [x] Names follow the rules, and the version is new. Proof: `tools/Test-Plugin.ps1` finds nothing.
- [x] The change notes name every new address, permission and kind of data first. Proof: there are none new.
- [x] `plugin show` lists only files that belong to it, and every address it uses. Proof: the folder holds five files with the shared module. `connectsTo` is empty.

## What it does
- [x] It shows what it will change or send before it does so. Proof: it only writes one new file, in the folder that the page shows.
- [x] Stop in the middle, and a second run, leave nothing half done or doubled. Proof: tests "removes what a stopped run left behind" and "never replaces a file".
- [x] Each kind of failure gives a message with a next step, and the log has the details. Proof: test "writes to the log what it made, and says what to do when it can not write".
- [x] The log and the plugin's files hold no password, token, key or member data. Numbers for Metrics hold no name of a PC or person either. Proof: it logs the name of the file and the number of rows.

## Proof
- [x] All tests pass, and PSScriptAnalyzer finds nothing. Proof: `Test-Plugin.Tests.ps1` passes for this folder. ⚠ The tests ran on Linux, not on Windows PowerShell 5.1.
- [x] Broken code was noticed by the tests. Proof: 15 breaks in the shared module and the script, each noticed by its own test.
- [ ] A real run on the virtual machine passed, without administrator rights. Open: the virtual machine has to run it.
- [ ] A network log shows only the addresses in `connectsTo`, or nothing when it connects to nothing. Open: the virtual machine has to log it while the plugin runs.

## Documents
- [x] README, change notes and the lines in `docs/plugins.md` fit this version. Proof: changed together with the code.
- [ ] Somebody followed the README from start to end, and it worked. Open: nobody did this yet.
- [x] Parts made by others are listed with their licenses. Proof: it has none.
