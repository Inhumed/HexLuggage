# Checklist: Packager.HexHerald 1.0.1

Filled in on 2027-01-01 by the maker. ⚠ Not ready for approval until every line is ticked.

## What it is
- [x] Names follow the rules, and the version is new. Proof: `tools/Test-Plugin.ps1` finds nothing.
- [x] The change notes name every new address, permission and kind of data first. Proof: they name both addresses, the permission `DeviceManagementApps.Read.All`, the numbers for other plugins, and what is kept with each package.
- [x] `plugin show` lists only files that belong to it, and every address it uses. Proof: `connectsTo` has both addresses, and the folder has the plugin, its documents and Microsoft's sign-in files. ⚠ Windows' own sign-in can use more addresses of Microsoft, and the README says so.

## What it does
- [x] It shows what it will change or send before it does so. Proof: test `Says_what_it_reads_before_it_signs_in`. It changes nothing in Intune, and links are saved only after a person chose them (`Links_what_a_person_chose`).
- [x] Stop in the middle, and a second run, leave nothing half done or doubled. Proof: it only reads, and tests `Supplies_nothing_when_a_later_page_fails` and `Counts_an_app_once_that_comes_twice`.
- [x] Each kind of failure gives a message with a next step, and the log has the details. Proof: tests for a refusal, a busy server, an answer that is no list, pages without an end, no sign-in, no apps and wrong settings.
- [x] The log and the plugin's files hold no password, token, key or member data. Numbers for Metrics hold no name of a PC or person either. Proof: test `Keeps_the_token_out_of_everything`, and `Sends_the_sign_in_to_no_other_place`. The log names the account that signed in.

## Proof
- [x] All tests pass, and PSScriptAnalyzer finds nothing. Proof: 50 tests in `HexHeraldTests`. It has no script. ⚠ They ran under Wine, with a stand-in for Microsoft.
- [x] Broken code was noticed by the tests. Proof: 45 breaks. Two were not noticed at first. One test is stricter now, and one is new.
- [ ] A real run on the virtual machine passed, without administrator rights. Open: also with a real Intune, which needs the test tenant.
- [ ] A network log shows only the addresses in `connectsTo`, or nothing when it connects to nothing. Open: the virtual machine has to log it while the plugin runs.

## Documents
- [x] README, change notes and the lines in `docs/plugins.md` fit this version. Proof: written together with the code.
- [ ] Somebody followed the README from start to end, and it worked. Open: nobody did this yet.
- [x] Parts made by others are listed with their licenses. Proof: Microsoft's sign-in library under the MIT License, in `docs/dependencies.md`.
