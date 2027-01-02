# 0015. A small program sees whether somebody presents

- **Date:** 2027-01-01
- **Status:** Accepted

## Context
A package can wait while somebody presents or uses the full screen. Windows only
[answers that question](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/nf-shellapi-shqueryusernotificationstate)
in the user's own session, and a package runs as SYSTEM. So something has to run as the user, every minute for up to an hour,
and nothing may show on the screen. We tried three ways on Windows 11, with a user without administrator rights.

| Way | A window appeared | Took the focus | Saw a full-screen browser |
|---|---|---|---|
| Windows PowerShell, hidden | Every time, for 1.5 to 4 seconds | Yes | No |
| Windows PowerShell in `conhost.exe --headless` | No | No | Yes |
| A small program of our own | No | No | Yes |

All three saw a full-screen video and a locked screen.

## Decision
The package carries a program of 5 KB, `Packaging.Presentation.exe`. It asks Windows one question and answers with its exit code.
It reads no files, writes nothing and doesn't use the network.

- **Only packages that wait for a presentation carry it.**
- **The same source always gives the same file,** whatever the commit. So an administrator can allow this one file by its hash.
- **When it can't start,** the log gets a warning and the install goes on.

## Alternatives considered
- **`conhost.exe --headless`** needs no program of ours. But attackers use it to hide PowerShell, so security products look for
  exactly this: [Sigma](https://detection.fyi/sigmahq/sigma/windows/process_creation/proc_creation_win_conhost_headless_powershell)
  rates it medium and [Elastic](https://www.elastic.co/docs/reference/security/prebuilt-rules/rules/windows/defense_evasion_indirect_exec_conhost)
  high. A package that waits an hour would cause up to 60 alerts on each PC. It also needs a file that the user may write and
  SYSTEM reads.
- **Starting PowerShell without a window through Windows' own functions** needs much more code that runs as SYSTEM, and wasn't
  tried.
- **No check for presentations.** It is off at first, but a package that restarts the PC or closes an app needs it most.

## Consequences
- Like everything here, the program isn't signed ([0002](0002-sign-nothing.md)). Application control at a company may refuse it. Then
  an administrator allows the file, or the check does nothing but warn. Open item OI-037.
- It is checked like every file of a package. If an antivirus removes it, the package stops with 70010 and changes nothing.
- It needs .NET Framework 4, which is part of Windows 10 and 11.
