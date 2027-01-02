# Checklist: Packager.Notifications 1.0.2

Filled in on 2027-01-01 by the maker. ⚠ Not ready for approval until every line is ticked.

## What it is
- [x] Names follow the rules, and the version is new. Proof: `tools/Test-Plugin.ps1` finds nothing.
- [x] The change notes name every new address, permission and kind of data first. Proof: they name both addresses, the permission `Mail.Send`, and what is kept in the Windows profile.
- [x] `plugin show` lists only files that belong to it, and every address it uses. Proof: `connectsTo` has both addresses. ⚠ Windows' own sign-in can use more addresses of Microsoft, and the README says so.

## What it does
- [x] It shows what it will change or send before it does so. Proof: test `Shows_the_whole_message_before_it_sends_exactly_that`.
- [x] Stop in the middle, and a second run, leave nothing half done or doubled. Proof: tests `Sends_everything_only_once`, `Does_not_send_while_another_run_does` and `Asks_when_nobody_knows_whether_it_arrived`.
- [x] Each kind of failure gives a message with a next step, and the log has the details. Proof: tests for a refusal, a busy server, no answer, no sign-in, wrong settings and a damaged file.
- [x] The log and the plugin's files hold no password, token, key or member data. Numbers for Metrics hold no name of a PC or person either. Proof: tests look for the made-up token in the log, the answers and the files. The message has no name of a PC.

## Proof
- [x] All tests pass, and PSScriptAnalyzer finds nothing. Proof: 32 tests in `NotificationsTests` and 3 in `Register-PackageNews.Tests.ps1`. ⚠ They ran under Wine and on Linux, with a stand-in for Microsoft.
- [x] Broken code was noticed by the tests. Proof: 28 breaks. One was not noticed at first, and its test is stricter now.
- [ ] A real run on the virtual machine passed, without administrator rights. Open: also with a real work account, which needs the registration in Microsoft Entra.
- [ ] A network log shows only the addresses in `connectsTo`, or nothing when it connects to nothing. Open: the virtual machine has to log it while the plugin runs.

## Documents
- [x] README, change notes and the lines in `docs/plugins.md` fit this version. Proof: written together with the code.
- [ ] Somebody followed the README from start to end, and it worked. Open: nobody did this yet.
- [x] Parts made by others are listed with their licenses. Proof: Microsoft's sign-in library under the MIT License, in `docs/dependencies.md`.
