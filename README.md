# HexLuggage

> [!WARNING]
> **This project is a work in progress. Don't treat it as finished.** Parts are missing, and anything can change or break without
> notice. Use it on test machines only, never for real deployments.

![HexLuggage banner: a wooden chest walking on brass legs, with parcels rising out of it, inside a brass hexagon](assets/hexluggage-social-preview.png)

Turns installers into standard, silent packages that BMC Client Management and Microsoft Intune can both deploy. Every
package carries the same PowerShell wrapper, its installer and one settings file.

This is version 0.4.0: a wizard, a command line and plugins. Steps 1 to 6 of [the plan](docs/design.md#build-steps) are built. A pilot and
tutorials come next.

| Tested | State |
|---|---|
| On Windows 11 virtual machines: unit tests, the wizard, and real installers as SYSTEM | ✅ Passed, [what was tried](docs/test-results.md) |
| The ready-made tool in `download`, exactly as it is here | ⚠ Never started on Windows yet. Its code is what passed above, with another name and icon |
| Chrome and Notepad++ on one real PC, as SYSTEM | ✅ Passed with an earlier version |
| [Through BMC and Intune](docs/step-1-test.md) | ⚠ Not done yet |
| [The script that closes `C:\Install`](docs/install-folder-test.md) | ✅ Worked by hand on one virtual machine. ⚠ Not with BMC yet. Try it on a test PC first |

## Requirements
- Windows 11, 64-bit. It has Windows PowerShell 5.1 and .NET Framework 4.8, and the tool needs nothing else
- For Intune files, Microsoft's packing tool. [Everything else is optional](docs/dependencies.md)
- To build the tool: the .NET SDK. To run the tests also Pester 5.7.1 and PSScriptAnalyzer 1.24.0

## How to run
Download [HexLuggage-0.4.0.zip](download/HexLuggage-0.4.0.zip) and check it. The result must be the same as in
[its .sha256 file](download/HexLuggage-0.4.0.zip.sha256):

🟦 **NORMAL** · PowerShell 5.1 · test PC · makes changes (unpacks the tool) · ✏️ edit first: both folders
```powershell
$zip = '<Downloads folder>\HexLuggage-0.4.0.zip'
Get-FileHash -LiteralPath $zip
Unblock-File -LiteralPath $zip
Expand-Archive -LiteralPath $zip -DestinationPath '<new folder>'
```
Then open `Packager\PackagerWizard.exe` in the new folder. Nothing is signed, so Windows may ask whether you trust it. The first time it
asks where to keep the packages: choose a new, empty place. [The wizard, step by step](docs/wizard.md).

The same on the command line, in the folder `Packager`:

🟦 **NORMAL** · PowerShell 5.1 · test PC · makes changes (creates a Packages folder and one package) · ✏️ edit first: the folder and the file
```powershell
.\packager.exe folder '<new folder for packages>' --create
.\packager.exe build '<installer>'
```
Try a finished package on a test PC [with administrator rights](docs/vm-test.md) or [with only a SYSTEM window](docs/system-test.md).

Build the tool yourself, or run the tests:

🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (creates one folder) · ✏️ edit first: the folder
```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\New-ToolFolder.ps1 -OutputFolder '<new folder>'
dotnet test tests\Packaging.Core.Tests
Invoke-Pester -Path tests
```
🛑 These scripts in `tests` install and remove real software, or break files on purpose: `Test-ChromePackage.ps1`,
`Test-RealInstallers.ps1`, `Test-Tool.ps1` and `Test-BrokenCode.ps1`. Run them only on a machine you can throw away.

## With an AI assistant
Give an assistant, such as the one in your office apps, [the guide as one file](docs/assistant/guide-one-file.md) and ask it for a package. It
holds the rules, the options and three examples: an MSI, an EXE and a script of your own. ⚠ Not tried in an office app yet. Only give it
to an assistant that your company allows, and leave names and passwords out.

The file is made from [the guide](docs/assistant/guide.md) and its examples by `tools\New-AssistantGuide.ps1`.

## What is where
| Folder | Holds |
|---|---|
| `download` | The tool, ready to run |
| `src/Package` | The wrapper and its modules. A package only ships the modules it uses |
| `src/Packaging.Core` | Reads installers, builds and checks packages. Has no windows |
| `src/Packaging.Cli`, `src/Packaging.Wizard` | The command line, `packager.exe`, and the wizard, `PackagerWizard.exe` |
| `src/Plugins`, `src/Packaging.*` | [The plugins](docs/plugins.md) and their programs |
| `src/Updaters` | The rules that turn off an app's own updater, one file per product |
| `src/Bmc` | The script that finds BMC's checksums, and [the one that closes the install folder](docs/install-folder-test.md) |
| `samples` | Settings and docs for test packages, and two sample plugins. No installers |
| `tools` | Scripts that build the tool, test a package as SYSTEM and make the guide for assistants |
| `tests` | The automatic tests, tests that install real software, a small unsigned test app and [files to test updates through BMC](tests/bmc-updates) |
| `docs` | [Wizard](docs/wizard.md), [command line](docs/command-line.md), [messages and fixes](docs/messages.md), [glossary](docs/glossary.md), [package settings](docs/package-settings.md), [design](docs/design.md), [decisions](docs/decisions), [open items](docs/open-items.md) and [what waits for later](docs/rollout.md) |

## Output and logs
Each real run and dry run of a package writes a log in `C:\Install\Logs\<package>\`. `-LogRoot` changes the folder. The wizard and the command
line keep their own log: **Help**, **Open log folder**.

## Exit codes
[Every code, with what to do](docs/exit-codes.md).

## Troubleshooting
The last line of a package's log gives the result, the exit code and the step that failed.

## Support
Open an issue in this repository. Leave out company, computer and user names, because logs can hold them.

## License
[GPL-3.0](LICENSE). The zip also holds [libraries by others](download/THIRD-PARTY-NOTICES.txt), each under the MIT License.
