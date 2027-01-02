# Checklist before approval

Fill in a copy and keep it beside the plugin's folder, not in it: every file in the folder is part of what gets approved.
Write the proof behind each line, such as the output of the tests. When a line doesn't apply, say why.

**Plugin and version:**
**Filled in on:**

## What it is
- [ ] Names follow the rules, and the version is new. Proof:
- [ ] The change notes name every new address, permission and kind of data first. Proof:
- [ ] `plugin show` lists only files that belong to it, and every address it uses. Proof:

## What it does
- [ ] It shows what it will change or send before it does so. Proof:
- [ ] Stop in the middle, and a second run, leave nothing half done or doubled. Proof:
- [ ] Each kind of failure gives a message with a next step, and the log has the details. Proof:
- [ ] The log and the plugin's files hold no password, token, key or member data. Numbers for Metrics and files for an AI hold
  no name of a PC or person either. Proof:

## Proof
- [ ] All tests pass, and PSScriptAnalyzer finds nothing. Proof:
- [ ] Broken code was noticed by the tests. Proof:
- [ ] A real run on the virtual machine passed, without administrator rights. Proof:
- [ ] A network log shows only the addresses in `connectsTo`, or nothing when it connects to nothing. Proof:

## Documents
- [ ] README, change notes and the lines in `docs/plugins.md` fit this version. Proof:
- [ ] Somebody followed the README from start to end, and it worked. Proof:
- [ ] Parts made by others are listed with their licenses. Proof:
