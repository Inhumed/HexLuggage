# Checklist: Packager.LogCollector 1.0.2

Filled in on 2027-01-01 by the maker. ⚠ Not ready for approval until every line is ticked.

## What it is
- [x] Names follow the rules, and the version is new. Proof: `tools/Test-Plugin.ps1` finds nothing.
- [x] The change notes name every new address, permission and kind of data first. Proof: it has no address. They name the results that it reads, the rights on the shared folder, and what it keeps.
- [x] `plugin show` lists only files that belong to it, and every address it uses. Proof: `connectsTo` is empty. It only opens the shared folder that somebody chooses in its settings.

## What it does
- [x] It shows what it will change or send before it does so. Proof: `LogCollectorTests` find no file written or deleted before the last page, for the AI file, the scripts, and old results.
- [x] Stop in the middle, and a second run, leave nothing half done or doubled. Proof: the collector writes under another name first, and sends the same result only once. Tests in `Send-PackageResult.Tests.ps1`.
- [x] Each kind of failure gives a message with a next step, and the log has the details. Proof: tests for a missing share, damaged results and results in a wrong place. What can not be read is counted and named on the page.
- [x] The log and the plugin's files hold no password, token, key or member data. Numbers for Metrics hold no name of a PC or person either. Proof: tests look for names, mail addresses and passwords in the sent log, the AI file and the numbers. ⚠ Cleaning finds known forms only, so a person should read the AI file before giving it to anybody.

## Proof
- [x] All tests pass, and PSScriptAnalyzer finds nothing. Proof: 38 tests in `LogCollectorTests` and 42 in `Send-PackageResult.Tests.ps1`. ⚠ They ran on Linux and under Wine, not on Windows.
- [x] Broken code was noticed by the tests. Proof: 35 breaks in C# and 26 in PowerShell. Two were not noticed at first, and their tests are stricter now.
- [ ] A real run on the virtual machine passed, without administrator rights. Open: also with a real share, and with the collector as SYSTEM.
- [ ] A network log shows only the addresses in `connectsTo`, or nothing when it connects to nothing. Open: the virtual machine has to log it while the plugin and the collector run.

## Documents
- [x] README, change notes and the lines in `docs/plugins.md` fit this version. Proof: written together with the code.
- [ ] Somebody followed the README from start to end, and it worked. Open: nobody did this yet.
- [x] Parts made by others are listed with their licenses. Proof: Newtonsoft.Json only, which the tool has already, in `docs/dependencies.md`.
