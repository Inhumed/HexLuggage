# 0010. One plugin prepares installers, with a rule file for each product

- **Date:** 2026-12-31
- **Status:** Accepted

## Context
Some installers need several steps before they can be packaged, such as unpacking and adding an update. The steps are alike, but the
file names, signers and checks are not. More products follow, and packagers should be able to add their own.

## Decision
- One plugin holds the steps. A JSON file for each product says which to do, and with what. Unknown entries are refused.
- These steps never run a program. A rule can't name a command or a path.
- The plugin hands over a folder and a suggested name. The tool shows both and makes the copy in `Intake`.
- The plugin is a C# program that uses the tool's own library, so it opens and reads installers exactly as the tool does.

## Alternatives considered
- **A small program or script for each product:** can do anything, but each one needs its own review, approval and tests.
- **Build it into the wizard:** no approval needed, but every new product would need a new version of the tool.
- **Commands in the rules:** flexible, but then anybody who can edit a rule could run anything as every packager.

## Consequences
- A new product that only needs these steps is one new file, without a new approval. An administrator doesn't look at rules in a
  shared folder, so the page shows the steps each time.
- Products whose maker's own program must download the files, such as SQL Server Management Studio, need one more step. It is planned
  to run in Windows Sandbox: [decision 0011](0011-download-in-windows-sandbox.md).
- The plugin holds its own copy of the tool's library, and gets a new approval with each version.
