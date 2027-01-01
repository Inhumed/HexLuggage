# HexLuggage

> [!WARNING]
> **This project is a work in progress. Don't treat it as finished.** Parts are missing, and anything can change or break without
> notice. Use it on test machines only, never for real deployments.

![HexLuggage banner: a wooden chest walking on brass legs, with parcels rising out of it, inside a brass hexagon](assets/hexluggage-social-preview.png)

Turns installers into standard, silent packages that BMC Client Management and Microsoft Intune can both deploy. Every
package carries the same PowerShell wrapper, its installer and one settings file.

This is build step 2 of 7, the full package wrapper. There is no wizard yet.

| Tested | State |
|---|---|
| Unit tests, and real MSI, Inno Setup and NSIS installers as SYSTEM on a GitHub Windows machine | ✅ Run on every push |
| [By hand on a Windows virtual machine](docs/vm-test.md) | ⚠ Not done yet |
| [Through BMC and Intune](docs/step-1-test.md) | ⚠ Not done yet |
| [Whether an unsigned app runs on a work PC](docs/unsigned-app-test.md), before the wizard is built | ✅ Ran on one work PC on 2026-12-30, as a .NET Framework 4.8 app. Other PCs and .NET versions are not tested |

## Requirements
- 64-bit Windows with Windows PowerShell 5.1
- Administrator rights or SYSTEM to run a package for real
- To run the tests: Pester 5.7.1 and PSScriptAnalyzer 1.24.0

## How to run
Make a test package from the [64-bit Chrome Enterprise MSI](https://dl.google.com/chrome/install/googlechromestandaloneenterprise64.msi).
Dry run first (changes nothing), then again without `-WhatIf`:
```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\New-TestPackage.ps1 -InstallerPath <path to the MSI> -OutputFolder <folder> -WhatIf
```
Then open the new `Google.Chrome` folder on a test machine. Without `-Execute` this is a dry run that returns 70024:
```powershell
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File Invoke-Package.ps1 -Action Install -Execute
```
Run the unit tests:
```powershell
Invoke-Pester -Path tests
```
🛑 `tests\Test-ChromePackage.ps1` and `tests\Test-RealInstallers.ps1` install and remove real software. Run them only on a
machine you can throw away.

## What is where
| Folder | Holds |
|---|---|
| `src/Package` | The wrapper and its modules. A package only ships the modules it uses |
| `samples` | Settings and docs for test packages. No installers |
| `tools` | `New-TestPackage.ps1`, until a C# command line replaces it in step 3, and `Invoke-PackageAsSystem.ps1` |
| `tests` | Pester tests, tests that install real software on a throwaway machine, and a small unsigned test app |
| `docs` | [Design](docs/design.md), [package settings](docs/package-settings.md), [decisions](docs/decisions) and [open items](docs/open-items.md) |

## Output and logs
Each real run and dry run writes a log in `C:\Install\Logs\<package>\`. `-LogRoot` changes the folder.

## Exit codes
See the [Chrome sample](samples/Google.Chrome/README.md#exit-codes), and [the full list in the design](docs/design.md#exit-codes).

## Troubleshooting
The last line of a package's log gives the result, the exit code and the step that failed.

## Support
Open an issue in this repository. Leave out company, computer and user names, because logs can hold them.

## License
[GPL-3.0](LICENSE)
