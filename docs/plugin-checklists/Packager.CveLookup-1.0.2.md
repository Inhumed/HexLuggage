# Checklist: Packager.CveLookup 1.0.2

Filled in on 2027-01-02 by the maker. ⚠ Not ready for approval until every line is ticked.

## What it is
- [x] Names follow the rules, and the version is new. Proof: `tools/Test-Plugin.ps1` finds nothing.
- [x] The change notes name every new address, permission and kind of data first. Proof: they name both addresses, what is sent and what is kept.
- [x] `plugin show` lists only files that belong to it, and every address it uses. Proof: `connectsTo` has both addresses, and the code has no others.

## What it does
- [x] It shows what it will change or send before it does so. Proof: tests `Shows_the_words_before_anything_is_sent` and `Says_what_it_will_send_and_asks_nothing_before`.
- [x] Stop in the middle, and a second run, leave nothing half done or doubled. Proof: it keeps each answer as it gets it, and a damaged one is asked again (test `Asks_once_for_two_packages_and_not_again_the_same_day`). Links are saved at the end, or when the internet goes away.
- [x] Each kind of failure gives a message with a next step, and the log has the details. Proof: seven tests, from no internet to an answer of a web filter.
- [x] The log and the plugin's files hold no password, token, key or member data. Numbers for Metrics hold no name of a PC or person either. Proof: it needs no sign-in, and the format for numbers has no entry for a name.

## Proof
- [x] All tests pass, and PSScriptAnalyzer finds nothing. Proof: the tests in `CveLookupTests`. It has no PowerShell. ⚠ They ran under Wine, not on Windows.
- [x] Broken code was noticed by the tests. Proof: 48 breaks. Three were not noticed at first, and the tests are stricter now.
- [ ] A real run on the virtual machine passed, without administrator rights. Open: 1.0.1 ran there, and ticked wrong products. 1.0.2 fixes that, and has to run once more.
- [ ] A network log shows only the addresses in `connectsTo`, or nothing when it connects to nothing. Open: the virtual machine has to log it while the plugin runs.

## Documents
- [x] README, change notes and the lines in `docs/plugins.md` fit this version. Proof: written together with the code.
- [ ] Somebody followed the README from start to end, and it worked. Open: nobody did this yet.
- [x] Parts made by others are listed with their licenses. Proof: Newtonsoft.Json only, which the tool has already, in `docs/dependencies.md`.
