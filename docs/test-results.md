# Test results

What was tried by hand or on virtual machines, in short. Never write a computer, account or company name here.

⚠ These tests ran on the code of version 0.4.0 before it was copied here. This copy has another name and icon, and `-HL-` in the
names of its logs. Its unit tests ran again, but not on Windows. The plugin that imports older packages was only tried with made-up ones.

| Date | What | Where | Result |
|---|---|---|---|
| 2026-12-30 | An unsigned .NET Framework 4.8 app, started from the Downloads folder, a local folder and a network share | One work PC | Opened from all three |
| 2026-12-30 | Install, detect and uninstall of Chrome 159 and Notepad++ 8.9.9.1, wrapper 0.2.0 | One real PC, as SYSTEM | Every code as expected: dry run 70024, Detect 1, Install 0, Detect 0, Uninstall 0, Detect 1. Longest path 74 characters |
| 2026-12-31 to 2027-01-02 | The unit tests in C# and PowerShell | Windows 11 virtual machines | All passed |
| 2026-12-31 to 2027-01-02 | The wizard: make, test, publish, update and roll back packages, by mouse and by keyboard, light, dark and high contrast, 100% and 150% scaling | Same | Worked. What was found is fixed |
| 2026-12-31 to 2027-01-02 | Packages with real installers, for one user and for the whole PC, MSI, EXE and Store format | Same, as SYSTEM | Installed, detected and uninstalled. An installer that closes an app, or updates itself, does that here too |
| 2026-12-31 | The BMC rules and the checksum script, with a folder and a zip that stand in for BMC | Same | Worked. ⚠ Nothing ran in BMC itself |
| 2027-01-02 | Two PCs that use one Packages folder on a share at the same moment | Two virtual machines | No work was lost. When one PC lost its connection, a package was free again after 24 to 144 seconds |
| 2027-01-02 | [The script that closes the install folder](install-folder-test.md), by hand, and its unit tests | One virtual machine | In the first try, packages that were in the folder before stayed open. Fixed: 99 of 233 files and folders let users change them before, and none afterwards. All 35 unit tests passed |

Not tried: BMC, Intune, a real Jira site, and mail with a real account.
