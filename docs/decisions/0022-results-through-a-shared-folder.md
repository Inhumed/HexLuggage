# 0022. PCs send results through a shared folder

- **Date:** 2027-01-01
- **Status:** Accepted

## Context
Each package writes a good log, but it stays on the PC. Nobody sees that the same step fails on thirty of them. BMC and Intune show a code at
best. Logs hold names of people and PCs, and the log of Windows Installer can hold a license key.

## Decision
- The package writes a small result file beside its log. It holds no name and no path.
- A script on each PC, run by BMC or Intune once a day, puts the new results in a shared folder, in a folder with the name of the PC. The
  package itself never touches the network.
- The script takes only known entries from a result file, each in a fixed form, and reads no link. It runs as SYSTEM, so nobody may use it to
  send something else.
- For a failure it adds the lines around the error from our own log, with names and addresses replaced on the PC. From the log of Windows
  Installer it takes only the error number and the name of the failed action.
- One file holds all results of one collection. Its folder gets its final name when it is complete.
- The plugin reads the shared folder each time. Names of PCs show only in the details of a failure, and never go into numbers for other plugins
  or into the file for an AI assistant.

## Alternatives considered
- **Send from the package:** simpler, but an install would wait for the network, or fail because of it.
- **Read the PCs from the packager's PC:** no script to send out, but it needs administrator rights on every PC.
- **Send whole logs:** more to read, but names and keys would leave the PC.
- **Clean only in the plugin:** one place for the rules, but the names would already be in the shared folder, and only the PC knows its users.
- **Results from BMC or Intune:** they know the code, but not the step or the lines. They can supply the same numbers later.

## Consequences
- Somebody has to keep the shared folder, with rights that let each PC add only its own results.
- The rules for cleaning exist twice: in PowerShell on the PC, and in C# before a file for an AI assistant is shown.
- No cleaning is perfect. A person reads the text for an AI assistant before it is saved.
- A result that a person with administrator rights made up on their own PC can't be told from a real one.
