# Checklist: Packager.JiraTickets 1.0.1

Filled in on 2027-01-01 by the maker. ⚠ Not ready for approval until every line is ticked.

## What it is
- [x] Names follow the rules, and the version is new. Proof: `tools/Test-Plugin.ps1` finds nothing.
- [x] The change notes name every new address, permission and kind of data first. Proof: they name both addresses, the token, what is made in Jira, and where the numbers of tickets are kept.
- [x] `plugin show` lists only files that belong to it, and every address it uses. Proof: `connectsTo` has both addresses.

## What it does
- [x] It shows what it will change or send before it does so. Proof: test `Makes_exactly_the_ticket_that_was_shown`.
- [x] Stop in the middle, and a second run, leave nothing half done or doubled. Proof: tests `A_saved_ticket_is_not_made_again`, `After_Stop_the_ticket_is_still_known`, `An_open_ticket_stops_a_second_one` and `No_answer_is_not_called_a_failure`.
- [x] Each kind of failure gives a message with a next step, and the log has the details. Proof: tests for a refusal, a busy server, no answer, a wrong token, a web filter, a wrong form, wrong settings and a damaged file.
- [x] The log and the plugin's files hold no password, token, key or member data. Numbers for Metrics hold no name of a PC or person either. Proof: a test looks for the made-up token in the log, the answers and the files. A ticket has no name of a PC.

## Proof
- [x] All tests pass, and PSScriptAnalyzer finds nothing. Proof: 43 tests in `JiraTicketsTests`. ⚠ They ran under Wine, with a stand-in for Jira.
- [x] Broken code was noticed by the tests. Proof: 43 breaks. One was not noticed at first, and its test is stricter now.
- [ ] A real run on the virtual machine passed, without administrator rights. Open: also the window for the token in light, dark and high contrast, and a run with a real Jira site for tests.
- [ ] A network log shows only the addresses in `connectsTo`, or nothing when it connects to nothing. Open: the virtual machine has to log it while the plugin runs.

## Documents
- [x] README, change notes and the lines in `docs/plugins.md` fit this version. Proof: written together with the code.
- [ ] Somebody followed the README from start to end, and it worked. Open: nobody did this yet.
- [x] Parts made by others are listed with their licenses. Proof: it has no new ones.
