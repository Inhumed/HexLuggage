# Checklist: Packager.Metrics 1.2.1

Filled in on 2027-01-02 by the maker. ⚠ Not ready for approval until every line is ticked.

## What it is
- [x] Names follow the rules, and the version is new. Proof: `tools/Test-Plugin.ps1` finds nothing.
- [x] The change notes name every new address, permission and kind of data first. Proof: they name the newest versions of apps, which are new in this version, the totals that it saves for everybody, and the web pages that name apps with security holes.
- [x] `plugin show` lists only files that belong to it, and every address it uses. Proof: the folder holds twelve files with the shared module. `connectsTo` is empty.

## What it does
- [x] It shows what it will change or send before it does so. Proof: it shows each total before it saves, and it sends nothing. Test "shows the totals first, and saves them after the button".
- [x] Stop in the middle, and a second run, leave nothing half done or doubled. Proof: the tool saves all totals of an answer at once. Tests "saves the same count only once, and a newer one of that day again" and "never replaces a script that is there".
- [x] Each kind of failure gives a message with a next step, and the log has the details. Proof: test "answers with the page, and with a next step when it gets something that it can not count".
- [x] The log and the plugin's files hold no password, token, key or member data. Numbers for Metrics hold no name of a PC or person either. Proof: the formats for numbers have no entry for a name, and the tool refuses unknown entries.

## Proof
- [x] All tests pass, and PSScriptAnalyzer finds nothing. Proof: `Test-Plugin.Tests.ps1` passes for this folder. ⚠ The tests ran on Linux, not on Windows PowerShell 5.1.
- [x] Broken code was noticed by the tests. Proof: 14 breaks in the script and 17 in the tool, and 69 for this version, each noticed by its own test.
- [ ] A real run on the virtual machine passed, without administrator rights. Open: the virtual machine has to run it.
- [ ] A network log shows only the addresses in `connectsTo`, or nothing when it connects to nothing. Open: the virtual machine has to log it while the plugin runs.

## Documents
- [x] README, change notes and the lines in `docs/plugins.md` fit this version. Proof: changed together with the code.
- [ ] Somebody followed the README from start to end, and it worked. Open: nobody did this yet.
- [x] Parts made by others are listed with their licenses. Proof: it has none.
