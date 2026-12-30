# Open items

| ID | Found | Item | Evidence | Owner | Status | Answer |
|---|---|---|---|---|---|---|
| OI-001 | 2026-12-27 | How long do package paths get under BMC and Intune? The limits of 150 (warning) and 180 (refused) characters are estimates | "Longest file path" line in the package log | Packaging team | Open | |
| OI-002 | 2026-12-27 | Does BMC show 0, 1641, 1707 and 3010 as success and 70024 as not installed? | Step 1 test on test PCs | Packaging team | Open | |
| OI-004 | 2026-12-27 | Does Uninstall still work after Chrome has updated itself? The package removes by its own MSI, and a newer version may need another way | `samples/Google.Chrome/Package.json` | Packaging team | Open | |
| OI-005 | 2026-12-30 | The BMC and Intune test is postponed. Not proven in either tool: the start folder, the exit codes, the path lengths (OI-001) and running as SYSTEM | `docs/step-1-test.md` | Packaging team | Open | |
| OI-006 | 2026-12-30 | Do steps for the signed-in user work on a normal desktop, without a window that flashes? They worked on a GitHub Windows machine, where nobody can see the screen | `docs/vm-test.md`, part 5 | Packaging team | Open | |
| OI-007 | 2026-12-30 | A secret file is removed after every real run, also one that ends with a retry code such as 1618. Do BMC and Intune send the files again before they retry? If not, the retry stops with 70010 | `Remove-SecretFile` in `src/Package/Invoke-Package.ps1` | Packaging team | Open | |
| OI-008 | 2026-12-30 | Can the signed-in user read the package folder that Intune uses? A step that runs as that user needs it | `Invoke-StepProgram` in `src/Package/Invoke-Package.ps1` | Packaging team | Open | |
| OI-009 | 2026-12-30 | Does the Intune portal keep our install and uninstall commands when the `.intunewin` of an existing app is replaced by hand? Microsoft's pages don't say | `docs/design.md`, "Install and uninstall commands in Intune" | Packaging team | Open | |
| OI-010 | 2026-12-30 | Does an unsigned C# program run on a packager's PC, from a local folder and from a share? If not, the wizard must be signed, allowed by IT or written in PowerShell | `docs/unsigned-app-test.md` | Packaging team | Closed | Yes, on the one work PC tried. The .NET Framework 4.8 test app opened from the Downloads folder, a local folder and a network share (packaging team, 2026-12-30). Test again if the wizard uses another .NET version |
