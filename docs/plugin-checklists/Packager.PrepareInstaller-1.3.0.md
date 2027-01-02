# Checklist: Packager.PrepareInstaller 1.3.0

Filled in on 2027-01-01 by the maker. ⚠ Not ready for approval until every line is ticked.

## What it is
- [x] Names follow the rules, and the version is new. Proof: `tools/Test-Plugin.ps1` finds nothing.
- [x] The change notes name every new address, permission and kind of data first. Proof: the notes of 1.1.0 start with the three addresses.
- [x] `plugin show` lists only files that belong to it, and every address it uses. Proof: `connectsTo` has the three addresses. ⚠ Microsoft's own program can use others, and the README says so.

## What it does
- [x] It shows what it will change or send before it does so. Proof: the page lists each step, and the arguments of Microsoft's program.
- [ ] Stop in the middle, and a second run, leave nothing half done or doubled. Open: copies get their final place only when complete, by test. Stop during a download in Windows Sandbox was not tried.
- [x] Each kind of failure gives a message with a next step, and the log has the details. Proof: `PreparerTests`.
- [x] The log and the plugin's files hold no password, token, key or member data. Numbers for Metrics hold no name of a PC or person either. Proof: it logs the rule, the signers and the program that it started.

## Proof
- [x] All tests pass, and PSScriptAnalyzer finds nothing. Proof: `PreparerTests` and `StorePackageTests` pass. It is a C# program, so PSScriptAnalyzer doesn't apply.
- [x] Broken code was noticed by the tests. Proof: the breaks for 1.3.0 (wrong app in the package, unsigned package, damaged package, rule mistakes, lost settings) were each noticed by a test. Earlier versions had their own.
- [ ] A real run on the virtual machine passed, without administrator rights. Open: version 1.0.0 passed there with Adobe's real files. 1.3.0 has to run there again, with the real files for Teams.
- [ ] A network log shows only the addresses in `connectsTo`, or nothing when it connects to nothing. Open: the download needs a PC with Windows Sandbox.

## Documents
- [x] README, change notes and the lines in `docs/plugins.md` fit this version. Proof: changed together with the code.
- [ ] Somebody followed the README from start to end, and it worked. Open: nobody did this yet.
- [x] Parts made by others are listed with their licenses. Proof: Newtonsoft.Json, in `docs/dependencies.md`.
