# Checklist: Packager.InstallChanges 1.0.0

Filled in on 2027-01-01 by the maker. ⚠ Not ready for approval until every line is ticked.

## What it is
- [x] Names follow the rules, and the version is new. Proof: `tools/Test-Plugin.ps1` finds nothing.
- [x] The change notes name every new address, permission and kind of data first. Proof: they say that it connects to no address, and name the sandbox, its network and the files it keeps.
- [x] `plugin show` lists only files that belong to it, and every address it uses. Proof: `connectsTo` is empty. The installer in the sandbox can go online when the person allows it, and the page says so.

## What it does
- [x] It shows what it will change or send before it does so. Proof: test `Asks_before_it_starts_anything_and_is_offline_at_first`.
- [x] Stop in the middle, and a second run, leave nothing half done or doubled. Proof: nothing on the PC changes but its own files, and a run replaces them. ⚠ After Stop, the window of the sandbox stays open and has to be closed by hand.
- [x] Each kind of failure gives a message with a next step, and the log has the details. Proof: tests for no sandbox, no build, a failed install, a failed uninstall and a damaged result.
- [x] The log and the plugin's files hold no password, token, key or member data. Numbers for Metrics hold no name of a PC or person either. Proof: everything comes from a fresh sandbox, which has none.

## Proof
- [x] All tests pass, and PSScriptAnalyzer finds nothing. Proof: 39 tests in `InstallChangesTests`, 6 in `Remove-Leftovers.Tests.ps1` and 2 new ones in `Invoke-SandboxJob.Tests.ps1`. ⚠ They ran under Wine and on Linux, with a stand-in for the sandbox.
- [x] Broken code was noticed by the tests. Proof: 40 breaks. Four were not noticed at first: one did not build and was repeated, and three tests are stricter now.
- [ ] A real run on the virtual machine passed, without administrator rights. Open: it needs a PC with Windows Sandbox.
- [ ] A network log shows only the addresses in `connectsTo`, or nothing when it connects to nothing. Open: the virtual machine has to log it while the plugin runs.

## Documents
- [x] README, change notes and the lines in `docs/plugins.md` fit this version. Proof: written together with the code.
- [ ] Somebody followed the README from start to end, and it worked. Open: nobody did this yet.
- [x] Parts made by others are listed with their licenses. Proof: it has none.
