# Checklist: Packager.VersionCheck 1.0.2

Filled in on 2027-01-02 by the maker. ⚠ Not ready for approval until every line is ticked.

## What it is
- [x] Names follow the rules, and the version is new. Proof: `tools/Test-Plugin.ps1` finds nothing.
- [x] The change notes name every new address, permission and kind of data first. Proof: they name the address, what is sent and what is kept.
- [ ] `plugin show` lists only files that belong to it, and every address it uses. Open: the address of winget's list is from Microsoft's documentation and has to be seen in a network log.

## What it does
- [x] It shows what it will change or send before it does so. Proof: tests `Shows_what_it_asks_for_and_never_sends_a_version` and `Searches_only_for_the_words_that_are_left`.
- [x] Stop in the middle, and a second run, leave nothing half done or doubled. Proof: it saves only with its last answer. Each check replaces the numbers of the one before.
- [x] Each kind of failure gives a message with a next step, and the log has the details. Proof: tests for no module, no internet, a broken answer, one failed question and an app that is gone.
- [x] The log and the plugin's files hold no password, token, key or member data. Numbers for Metrics hold no name of a PC or person either. Proof: it needs no sign-in, and the format for numbers has no entry for a name.

## Proof
- [x] All tests pass, and PSScriptAnalyzer finds nothing. Proof: `VersionCheckTests` and `Find-WingetApp.Tests.ps1`. ⚠ They ran with stand-ins on Linux and Wine, not with winget.
- [x] Broken code was noticed by the tests. Proof: 25 breaks in the program and 5 in the script. For 1.0.1, 9 more and 3 more, all noticed. For 1.0.2, 2 more and 1 more, all noticed. One was not noticed at first (another app in the answer), and the test is stricter now.
- [ ] A real run on the virtual machine passed, without administrator rights. Open: 1.0.0 ran there and took an old list for a new one without internet. 1.0.1 fixed that and passed there, except for the reason that a new user without internet sees. 1.0.2 fixes that, and step 6 has to run again.
- [ ] A network log shows only the addresses in `connectsTo`, or nothing when it connects to nothing. Open.

## Documents
- [x] README, change notes and the lines in `docs/plugins.md` fit this version. Proof: written together with the code.
- [ ] Somebody followed the README from start to end, and it worked. Open: nobody did this yet.
- [x] Parts made by others are listed with their licenses. Proof: Newtonsoft.Json and Microsoft.WinGet.Client, in `docs/dependencies.md`.
