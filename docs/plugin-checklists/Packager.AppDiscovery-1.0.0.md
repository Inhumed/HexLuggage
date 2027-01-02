# Checklist: Packager.AppDiscovery 1.0.0

Filled in on 2027-01-01 by the maker. ⚠ Not ready for approval until every line is ticked.

## What it is
- [x] Names follow the rules, and the version is new. Proof: `tools/Test-Plugin.ps1` finds nothing.
- [x] The change notes name every new address, permission and kind of data first. Proof: it has no address, and they name what it keeps.
- [x] `plugin show` lists only files that belong to it, and every address it uses. Proof: there is none, and the code has no call to a network.

## What it does
- [x] It shows what it will change or send before it does so. Proof: test `Keeps_four_facts_and_never_a_PC_or_a_user` finds nothing kept before the last page.
- [x] Stop in the middle, and a second run, leave nothing half done or doubled. Proof: the tool keeps the numbers and choices only with the last answer. Test `Remembers_each_choice_and_asks_only_about_the_rest` reads the report twice.
- [x] Each kind of failure gives a message with a next step, and the log has the details. Proof: ten tests, from an empty file to one that changed.
- [x] The log and the plugin's files hold no password, token, key or member data. Numbers for Metrics hold no name of a PC or person either. Proof: test `Keeps_four_facts_and_never_a_PC_or_a_user` looks for them in every page, the log and the numbers. ⚠ A person who chooses a column with such names, and goes on after seeing them, can still keep them.

## Proof
- [x] All tests pass, and PSScriptAnalyzer finds nothing. Proof: 32 tests in `AppDiscoveryTests`. It has no PowerShell. ⚠ They ran under Wine, not on Windows.
- [x] Broken code was noticed by the tests. Proof: 42 breaks. Five were not noticed at first, and the tests are stricter now.
- [ ] A real run on the virtual machine passed, without administrator rights. Open.
- [ ] A network log shows only the addresses in `connectsTo`, or nothing when it connects to nothing. Open: the virtual machine has to log it while the plugin runs.

## Documents
- [x] README, change notes and the lines in `docs/plugins.md` fit this version. Proof: written together with the code.
- [ ] Somebody followed the README from start to end, and it worked. Open: nobody did this yet.
- [x] Parts made by others are listed with their licenses. Proof: Newtonsoft.Json only, which the tool has already, in `docs/dependencies.md`.
