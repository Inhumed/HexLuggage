# 0011. A maker's program downloads its files in Windows Sandbox

- **Date:** 2026-12-31
- **Status:** Accepted

## Context
Some products, such as SQL Server Management Studio, have no full installer to download. The maker offers a small program that fetches
the files for an offline install. Decision 0010 says that a rule never runs a program.

## Decision
- A rule can have the step `download`. It names the arguments. The program is the file that the packager chose, or one that came in it, as
  with the Office Deployment Tool.
- The program must be signed by a signer that the rule names. It is checked when it is chosen, and again before it starts.
- It only ever runs in Windows Sandbox, which forgets everything when it closes. This is the only sandbox job with internet.
- The page shows the arguments before anything starts.
- Only the downloaded files come out. A link in them to another place stops everything, because reading through it would leave the folder.

## Alternatives considered
- **Run it on the packager's PC:** no Windows Sandbox needed, but such programs install a part of themselves and need administrator rights.
- **Download the files ourselves:** no program at all, but every maker lists files in its own way and changes that at any time.
- **Leave it to the packager:** still possible. A folder that was downloaded before is taken as it is.

## Consequences
- This step needs Windows Sandbox, so not Windows Home, and mostly not a virtual machine.
- Whoever can change rules in a shared folder can choose the arguments. The signer, the sandbox and the page that shows them limit that.
- Whether the downloaded files are right is up to the step `check`.
