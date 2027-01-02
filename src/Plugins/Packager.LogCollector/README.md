# Log collector

Shows which packages fail on your PCs, on how many, whether it repeats and whether it gets worse. It can also save a cleaned text that an AI
assistant can read.

## What it does
1. Each package writes a small result file beside its log: package, version, action, code, failed step, duration, version of Windows and time.
2. A script on each PC puts the new ones in a shared folder once a day, in a folder with the name of the PC. For a failure it adds the lines of
   our log around the error, with names replaced.
3. This plugin reads that folder and counts.

An install never waits for this and never fails because of it.

## What it needs
- The packaging tool 0.4.0 or newer. No sign-in, no internet and no administrator rights.
- Packages with wrapper 0.19.0 or newer. Older ones work as before, but write no result.
- A shared folder that the PCs reach, and somebody who may set its rights once.
- BMC or Intune, to run the script on the PCs every day.

## How to use it
1. **Plugins > Get the script for the PCs.** It makes a folder with two scripts and a file with the commands.
2. On the server, run `Set-ResultFolderRight.ps1` with `-WhatIf` first, and then without. In the share's own permissions, the PCs and the
   readers need Change.
3. Let BMC or Intune run `Send-PackageResult.ps1` once a day as SYSTEM. ⚠ **Start with two test PCs.**
4. Enter the shared folder under **Plugins > Manage plugins**, in the settings of this plugin. It counts for everybody.
5. **Plugins > Package results** shows the page. Choose a large number or a bar to see only those failures, and a line to see its details.
6. **Plugins > Count package results for Metrics** gives the numbers to the page Metrics.

| On the page | Means |
|---|---|
| Repeating | The same failure on the same PC at least three times, or on two days |
| Trend | The share of failed runs in the last 7 days against the 7 before. With fewer than 20 runs it says "Too few to tell" |
| New with a version | Earlier versions of the package did not fail like this |
| Tries again | Nothing was changed, because the app was open, for example. That is no failure, but a PC that waits for 7 days stands out |
| Quiet | The script on that PC has not reported for 7 days. Silence is not success |

**No version on the page?** Packages that were built with a wrapper before 0.22.0 don't report one, unless they have scripts of their own or
a firewall rule with a version. Rebuild and publish them once. Everything else on the page works without it, but "New with a version" can't
count those packages.

## A file for an AI assistant
**Plugins > Save failures for an AI assistant** makes a summary (`.md`) and a file with one line for each run (`.jsonl`). Names of PCs become PC 1,
PC 2 and so on, new for each file. You see the whole text first, and a list of what still looks like a name or an address. ⚠ No check finds
everything, so read it. The plugin sends it nowhere. Give it only to an assistant that your company allows.

## What it reads, changes and sends
- **Reads:** the shared folder, and the names of your packages.
- **Changes:** it deletes results that are older than you say, after you saw how many. It writes the two files and the folder with the scripts
  where you choose.
- **Sends:** nothing. The script on the PCs writes to the shared folder.
- **Names of PCs:** the page shows them in the details of a failure. They are only the names of the folders, and the plugin keeps no copy.
  Metrics and other plugins never get them.
- **Stays on the PC:** the whole log, names of people, user folders, account numbers, email and network addresses, and the log of Windows
  Installer, which can hold a license key. Only its error number and the name of the failed action leave.

## Messages
| Message | What to do |
|---|---|
| No shared folder is set | Enter it in the settings of this plugin |
| The shared folder could not be read | Check the network, and whether you may open it |
| No PC has sent a result yet | Check that the script runs on the PCs. Its log is in `Packager.ResultCollector`, beside the logs of the packages |
| … files could not be read | The numbers are too low. The log of this tool names the files |
| … could not be deleted | You may not delete there, or something else lies in that folder |

## Known limits
- ⚠ **The rights on the shared folder were not tested with real PCs yet.** A PC can't read the folder of another one, but it could make a folder
  with the name of a PC that has none yet.
- **A PC that is set up again under the same name** goes on in the same folder, so its history can mix two PCs.
- **PCs that only Intune manages** may not reach the shared folder.
- Cleaning knows the accounts on the PC, its domain, and common forms of addresses. It can't know the name of somebody who is only mentioned in a
  log.
- With many PCs, reading takes a while. Fewer days in the settings make it faster.

## Who helps
The team that gave you the packaging tool.
