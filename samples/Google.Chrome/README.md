# Google.Chrome

Installs, removes and detects Google Chrome (64-bit) for every user of a PC. First test package of the new wrapper.

## Requirements
- 64-bit Windows with Windows PowerShell 5.1
- Administrator rights or SYSTEM for a real run

## How to run
Dry run first (changes nothing, returns 70024):
```powershell
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File Invoke-Package.ps1 -Action Install
```
Real run:
```powershell
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File Invoke-Package.ps1 -Action Install -Execute
```
Parameters: `Get-Help .\Invoke-Package.ps1 -Full`

## Deployment
| Item | Value |
|---|---|
| Deploy folder | Any. BMC default: `C:\Install\Applications\Google.Chrome\` |
| Install | `powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File Invoke-Package.ps1 -Action Install -Execute` |
| Uninstall | `powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File Invoke-Package.ps1 -Action Uninstall -Execute` |
| Repair | Not allowed |
| Runs as | SYSTEM |
| Reboot | Never restarts the PC. Returns 3010 if Windows Installer asks for a restart |
| Detection | File exists: `C:\Program Files\Google\Chrome\Application\chrome.exe` |

Chrome updates itself, so detection does not check the version. Uninstall finds Chrome by its name. ⚠ Whether that still
works after Chrome has updated itself is an open item in the project.

## Output and logs
- Logs: `C:\Install\Logs\Google.Chrome\`, one file per run, with the Windows Installer log beside it (`-msi`).
- `-Action Detect` writes no log file.

## Exit codes
| Code | Meaning | What to do |
|---|---|---|
| 0 | Success. With Detect: Chrome is there | Confirm with the detection method |
| 1 | Detect only: Chrome is not there | None |
| 1618 | Another install is running | Try again later |
| 1641, 3010 | Success, restart needed | Schedule the restart |
| 70001 | `Package.json` is damaged | Send the package again |
| 70003 | Wrong or misspelled argument | Correct the command |
| 70005 | No administrator rights | Run as SYSTEM or administrator |
| 70006 | 64-bit PowerShell did not start | Check PowerShell on the PC |
| 70007 | This package is already running | Wait, then try again |
| 70010 | A package file is missing or changed | Send the package again |
| 70014 | This package does not allow the action | Use Install or Uninstall |
| 70023 | Stopped after the time limit | Read the `-msi` log |
| 70024 | Dry run, nothing changed | Add `-Execute` for a real run |
| 70025 | Success was reported, but detection disagrees | Read both logs |
| 70026 | More than one app is named Google Chrome. Nothing was removed | Read the log |
| 70099 | Unexpected error | Send both logs to support |

Any other code comes from Windows Installer unchanged.

## Troubleshooting
- The last line of the log gives the result, the code and the step that failed. No last line means the run was cut off.

## Support
Packaging team
