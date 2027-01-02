# Checklist: Packager.ImportPackages 1.0.2

Filled in on 2027-01-02 by the maker. ⚠ Not ready for approval until every line is ticked.

## What it is
- [x] Names follow the rules, and the version is new. Proof: `tools/Test-Plugin.ps1` finds nothing.
- [x] The change notes name every new address, permission and kind of data first. Proof: they say that it connects to nothing, what it reads and what it keeps.
- [x] `plugin show` lists only files that belong to it, and every address it uses. Proof: `connectsTo` is empty, and the folder has the plugin and its documents.

## What it does
- [x] It shows what it will change or send before it does so. Proof: the second page lists every value before the file with the choices is written, and a test changes each value of the samples and expects the list to change.
- [x] Stop in the middle, and a second run, leave nothing half done or doubled. Proof: it writes one file, at the very end, and a second run replaces that file. The package itself is made by the tool.
- [x] Each kind of failure gives a message with a next step, and the log has the details. Proof: tests for other files, an unknown form, a file that changed, and a name that is taken or not allowed.
- [x] The log and the plugin's files hold no password, token, key or member data. Proof: test `Neither_copies_nor_shows_a_secret`. ⚠ It finds secrets by how they look, and the README says so.

## Proof
- [x] All tests pass, and PSScriptAnalyzer finds nothing. Proof: 87 tests in `ImportPackagesTests`. It has no script. ⚠ They ran under Wine, with made-up packages.
- [x] Broken code was noticed by the tests. Proof: 75 breaks. Four were not noticed at first, and a test was added or made stricter for each of them.
- [ ] A real run on the virtual machine passed, without administrator rights. Open: 1.0.1 passed there, except for two texts. 1.0.2 fixes them, and both have to be seen again.
- [ ] A network log shows only the addresses in `connectsTo`, or nothing when it connects to nothing. Open: the virtual machine has to log it while the plugin runs.
- [ ] Five packages of the older tool were imported and looked over, and nothing in the old folder changed. Open: needs real packages ([OI-057](../open-items.md)).

## Documents
- [x] README, change notes and the lines in `docs/plugins.md` fit this version. Proof: written together with the code.
- [ ] Somebody followed the README from start to end, and it worked. Open: nobody did this yet.
- [x] Parts made by others are listed with their licenses. Proof: it brings none of its own.
