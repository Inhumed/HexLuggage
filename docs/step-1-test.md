# Step 1 test: Chrome through BMC and Intune

⚠ **Postponed on 2026-12-30, not passed.** Until it passes, treat the start folder, the exit codes, the path lengths and running as
SYSTEM as unproven in both tools. The other build steps went ahead without it, and build step 5 deploys through both. What the vendors' documentation settles is in the [design](design.md#what-the-vendors-documentation-settles).
The [virtual machine test](vm-test.md) covers the package itself. Use test PCs only.

## 1. Make the package
Download the 64-bit Chrome Enterprise MSI:
https://dl.google.com/chrome/install/googlechromestandaloneenterprise64.msi

🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (creates one folder) · ✏️ edit first: both paths
```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\New-TestPackage.ps1 -InstallerPath "<Downloads folder>\googlechromestandaloneenterprise64.msi" -OutputFolder "<any folder>"
```
It prints the package folder and who signed the MSI. Expect `CN=Google LLC` and `Valid`. Stop if you see anything else.

## 2. Try it by hand on a test PC
No administrator rights on that PC? Run the same commands in a SYSTEM window, see [this test](system-test.md), part 2.

Copy the `Google.Chrome` folder to the test PC and open the window in that folder.

🟪 **ELEVATED** · PowerShell 5.1 · test PC · makes no changes, writes a log · step 1 of 2
```powershell
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File Invoke-Package.ps1 -Action Install
$LASTEXITCODE
```
Expect 70024.

🟪 **ELEVATED** · PowerShell 5.1 · test PC · makes changes · step 2 of 2, same window
```powershell
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File Invoke-Package.ps1 -Action Install -Execute
$LASTEXITCODE
```
Expect 0. Remove Chrome again before the next part: the same command with `-Action Uninstall -Execute`.

## 3. Settings for BMC and Intune
Send the whole contents of the `Google.Chrome` folder. For Intune, make the `.intunewin` from that folder with
`Invoke-Package.ps1` as the setup file. 🛑 Never choose the MSI as the setup file: Intune would then fill in its own commands.
Check that Intune shows exactly the two commands below, also after you replace the file of an existing app.

🟫 **PASTE IN APP** · BMC and Intune · install command
```text
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File Invoke-Package.ps1 -Action Install -Execute
```
🟫 **PASTE IN APP** · BMC and Intune · uninstall command
```text
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File Invoke-Package.ps1 -Action Uninstall -Execute
```

| Setting | Value |
|---|---|
| Runs as | SYSTEM |
| Detection | File `chrome.exe` exists in `C:\Program Files\Google\Chrome\Application` |
| Success codes, BMC | 0, 1641, 1707, 3010 |
| Return codes, Intune | Keep the defaults. Do not add 70024 |

⚠ If BMC can't find `Invoke-Package.ps1`, it isn't starting in the package folder. Use the full path and note that here.

## 4. What to deploy
Do each row in BMC and in Intune, on a PC without Chrome.

| # | Deploy | Passes when |
|---|---|---|
| 1 | The install command without `-Execute` | Shown as not installed or failed, and Chrome is not there |
| 2 | The install command | Shown as success, and Chrome opens |
| 3 | The uninstall command | Shown as success, and Chrome is gone |
| 4 | The restart test below | Shown as success with a restart needed |

Chrome never asks for a restart, so row 4 uses a small stand-in that only makes an empty folder and returns 3010. Detection
for it: folder `RestartTest` exists in `C:\Install`. Delete that folder afterwards.

🟫 **PASTE IN APP** · BMC and Intune · install command for row 4 · untested
```text
powershell.exe -NoProfile -NonInteractive -Command "New-Item -Path $env:SystemDrive\Install\RestartTest -ItemType Directory -Force; exit 3010"
```

## 5. What to report back
1. Pass or fail for each row, for BMC and for Intune, with the code each one shows.
2. The "Longest file path" line from one BMC log and one Intune log in `C:\Install\Logs\Google.Chrome\`.
3. For anything that failed: the log's last ten lines.
