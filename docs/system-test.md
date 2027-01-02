# Test on a real PC with only a SYSTEM window

For a test PC where the signed-in user has no administrator rights. Packages are made in a normal window and run in a
SYSTEM window, the account that BMC and Intune use. ⚠ It does not test BMC or Intune themselves. Use a test PC without
Chrome and Notepad++. Another version of either works too: change its file name below.

## 1. Make two packages
Put the tool's folder and these downloads on a local drive. SYSTEM can't see your mapped drives.
- [Chrome Enterprise, 64-bit MSI](https://dl.google.com/chrome/install/googlechromestandaloneenterprise64.msi)
- [Notepad++ 8.9.9.1, 64-bit installer](https://github.com/notepad-plus-plus/notepad-plus-plus/releases/download/v8.9.9.1/npp.8.9.9.1.Installer.x64.exe)

🟦 **NORMAL** · PowerShell 5.1 · test PC · makes changes (creates a Packages folder with two packages) · ✏️ edit first: both folders
```powershell
$tool = '<tool folder>\packager.exe'
$downloads = '<folder with the two downloads>'
& $tool folder "$downloads\Packages" --create
& $tool build "$downloads\googlechromestandaloneenterprise64.msi"
& $tool build "$downloads\npp.8.9.9.1.Installer.x64.exe" --name NotepadPlusPlus.Editor --desktop-shortcut auto --shortcut-on-request
```
Expect two lines that start with `Built:`, and a valid signature for both.

## 2. Open a SYSTEM window
Use the way your company allows, such as your management tool, or from an elevated window
`PsExec.exe -s -i powershell.exe` (Microsoft Sysinternals).

🟧 **SYSTEM** · PowerShell 5.1 · test PC · read-only
```powershell
whoami
```
⚠️ **DON'T RUN** · expected output
```text
nt authority\system
```

## 3. Notepad++, with a desktop shortcut
🟧 **SYSTEM** · PowerShell 5.1 · test PC · makes changes · ✏️ edit first: the folder
```powershell
Set-Location '<folder with the two downloads>\Packages\Generated\Applications\NotepadPlusPlus.Editor\Build\NotepadPlusPlus.Editor'
$wrapper = '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', 'Invoke-Package.ps1'
powershell.exe @wrapper -Action Install; "Dry run: $LASTEXITCODE, expected 70024"
powershell.exe @wrapper -Action Detect; "Detect: $LASTEXITCODE, expected 1"
powershell.exe @wrapper -Action Install -Execute -DesktopShortcut; "Install: $LASTEXITCODE, expected 0"
powershell.exe @wrapper -Action Detect; "Detect: $LASTEXITCODE, expected 0"
```
Check that Notepad++ opens from its shortcut on the desktop. Close it, then remove it.

🟧 **SYSTEM** · PowerShell 5.1 · test PC · makes changes · same window
```powershell
powershell.exe @wrapper -Action Uninstall; "Dry run: $LASTEXITCODE, expected 70024"
powershell.exe @wrapper -Action Uninstall -Execute; "Uninstall: $LASTEXITCODE, expected 0"
powershell.exe @wrapper -Action Detect; "Detect: $LASTEXITCODE, expected 1"
```
Check that the shortcut is gone. Other people who use this PC lose it when they sign in.

## 4. Chrome, from the new tool
🟧 **SYSTEM** · PowerShell 5.1 · test PC · makes changes · same window · ✏️ edit first: the folder
```powershell
Set-Location '<folder with the two downloads>\Packages\Generated\Applications\Google.Chrome\Build\Google.Chrome'
powershell.exe @wrapper -Action Install -Execute; "Install: $LASTEXITCODE, expected 0"
powershell.exe @wrapper -Action Detect; "Detect: $LASTEXITCODE, expected 0"
powershell.exe @wrapper -Action Uninstall -Execute; "Uninstall: $LASTEXITCODE, expected 0"
powershell.exe @wrapper -Action Detect; "Detect: $LASTEXITCODE, expected 1"
```

## 5. A step for the signed-in user
Someone must be signed in on this PC. Watch the screen for a window that flashes. Make the package first, from the
repository's folder on a local drive.

🟦 **NORMAL** · PowerShell 5.1 · test PC · makes changes (creates one package) · ✏️ edit first: both folders
```powershell
Set-Location '<repository folder>'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\New-TestPackage.ps1 -SampleFolder .\samples\Sample.SignedInUser -OutputFolder '<new folder on a local drive>'
```

🟧 **SYSTEM** · PowerShell 5.1 · test PC · makes changes · ✏️ edit first: the folder from the step above
```powershell
Set-Location '<new folder on a local drive>\Sample.SignedInUser'
$wrapper = '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', 'Invoke-Package.ps1'
powershell.exe @wrapper -Action Install -Execute; "Install: $LASTEXITCODE, expected 0"
powershell.exe @wrapper -Action Detect; "Detect: $LASTEXITCODE, expected 0"
```

Read the result in a normal window. In the SYSTEM window, the same variable points to SYSTEM's own folder.

🟦 **NORMAL** · PowerShell 5.1 · test PC · read-only
```powershell
Get-Content "$env:LOCALAPPDATA\PackagingSample\signed-in-user.txt"
```
Expect the signed-in user's own account name, not SYSTEM. Then clean up.

🟧 **SYSTEM** · PowerShell 5.1 · test PC · makes changes · same window
```powershell
powershell.exe @wrapper -Action Uninstall -Execute; "Uninstall: $LASTEXITCODE, expected 0"
powershell.exe @wrapper -Action Detect; "Detect: $LASTEXITCODE, expected 1"
```

## 6. What to send back
- Whether a window flashed in part 5, and that the account name was the user's. Leave the name itself out.
- The lines with `expected` in them, and anything the tool in part 1 said that looks wrong.
- For a wrong code: the last ten lines of the log in `C:\Install\Logs`. Leave out the first line, which holds the computer's
  name.
