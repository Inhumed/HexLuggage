# Virtual machine test

Tests the packages on a Windows virtual machine (VM) that you can throw away. It covers build steps 1 and 2, and grows
with each step. It needs an account with administrator rights. Without one, use the
[test with only a SYSTEM window](system-test.md). ⚠ It does not test BMC or Intune: running as SYSTEM here is only the closest stand-in.

## 1. Make the VM
You need about 70 GB of free disk space and 8 GB of memory in the PC.

1. Get the 64-bit ISO from the [Windows 11 Enterprise evaluation page](https://www.microsoft.com/en-us/evalcenter/evaluate-windows-11-enterprise).
   It asks you to register, needs no product key and works for 90 days.
2. In VirtualBox 7 or newer, make a VM for Windows 11 (64-bit) with 2 processors, 4 GB of memory and a 64 GB disk.
3. Under **Settings > System > Motherboard**, check that the TPM version is 2.0 and that **Enable EFI** and
   **Enable Secure Boot** are on.
4. Install Windows with a local or test account that is an administrator. Use nothing from work on it.
5. Install the Guest Additions from the **Devices** menu, so you can copy files in with a shared folder.
6. Take a snapshot and name it `Clean`. Go back to it before each part below that says so.

🛑 Don't use a real credential, a work account or a work installer in the VM.

## 2. Put the test files in the VM
Unpack the repository, or the zip you were given, to `C:\HexLuggage` in the VM. Download these into `C:\Installers`:
- [Chrome Enterprise, 64-bit MSI](https://dl.google.com/chrome/install/googlechromestandaloneenterprise64.msi)
- [Notepad++ 8.9.9.1, 64-bit installer](https://github.com/notepad-plus-plus/notepad-plus-plus/releases/download/v8.9.9.1/npp.8.9.9.1.Installer.x64.exe)

Open PowerShell with **Run as administrator**. Keep this one window for everything below.

🟪 **ELEVATED** · PowerShell 5.1 · VM · makes changes (creates three package folders)
```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
Get-ChildItem -Path C:\HexLuggage -Recurse | Unblock-File
Set-Location C:\HexLuggage
.\tools\New-TestPackage.ps1 -OutputFolder C:\Test -SampleFolder .\samples\Google.Chrome -InstallerPath C:\Installers\googlechromestandaloneenterprise64.msi
.\tools\New-TestPackage.ps1 -OutputFolder C:\Test -SampleFolder .\samples\NotepadPlusPlus.Editor -InstallerPath C:\Installers\npp.8.9.9.1.Installer.x64.exe
.\tools\New-TestPackage.ps1 -OutputFolder C:\Test -SampleFolder .\samples\Sample.SignedInUser
```
Each one prints its folder, and the first two print who signed the installer. Expect `(Valid)` for both.

Take a second snapshot and name it `Packages ready`.

## 3. By hand: Chrome
🟪 **ELEVATED** · PowerShell 5.1 · VM · makes changes · same window
```powershell
Set-Location C:\Test\Google.Chrome
$wrapper = '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', 'Invoke-Package.ps1'
powershell.exe @wrapper -Action Install; "Dry run: $LASTEXITCODE, expected 70024"
powershell.exe @wrapper -Action Detect; "Detect: $LASTEXITCODE, expected 1"
powershell.exe @wrapper -Action Install -Execute; "Install: $LASTEXITCODE, expected 0"
powershell.exe @wrapper -Action Detect; "Detect: $LASTEXITCODE, expected 0"
```
Open Chrome from the Start menu, then remove it.

🟪 **ELEVATED** · PowerShell 5.1 · VM · makes changes · same window
```powershell
powershell.exe @wrapper -Action Uninstall -Execute; "Uninstall: $LASTEXITCODE, expected 0"
```

## 4. As SYSTEM: Chrome and Notepad++
BMC and Intune run packages as SYSTEM. This uses a one-time scheduled task, so no extra tool is needed. It shows no
window; wait for the exit code.

🟪 **ELEVATED** · PowerShell 5.1 · VM · makes changes (runs the packages as SYSTEM) · same window
```powershell
Set-Location C:\HexLuggage
foreach ($package in 'Google.Chrome', 'NotepadPlusPlus.Editor') {
    foreach ($arguments in '-Action Install -Execute', '-Action Detect', '-Action Uninstall -Execute') {
        "$package $arguments"
        .\tools\Invoke-PackageAsSystem.ps1 -PackageFolder "C:\Test\$package" -Arguments $arguments
    }
}
```
Expect 0 six times. To look at Notepad++ and its shortcut, run only its install line first.

## 5. A step for the signed-in user
This worked on a GitHub Windows machine, but nobody can see the screen there. Watch for a window that flashes.
In a SYSTEM window the second line below looks in the wrong folder: use [this test](system-test.md), part 5, instead.

🟪 **ELEVATED** · PowerShell 5.1 · VM · makes changes · same window
```powershell
.\tools\Invoke-PackageAsSystem.ps1 -PackageFolder C:\Test\Sample.SignedInUser -Arguments '-Action Install -Execute'
Get-Content "$env:LOCALAPPDATA\PackagingSample\signed-in-user.txt"
.\tools\Invoke-PackageAsSystem.ps1 -PackageFolder C:\Test\Sample.SignedInUser -Arguments '-Action Uninstall -Execute'
```
Expect 0, then your own account name (not SYSTEM), then 0. If a window flashes, write that down.

## 6. Chrome after it updated itself
Go back to `Packages ready`. Install Chrome, open **Help > About Google Chrome** and let it update if it can. Then run the
uninstall from part 3. Expect 0, and Chrome gone. If there was no update, write that down: the question stays open.

## 7. What to send back
- The exit codes that were not as expected.
- The logs in `C:\Install\Logs`. Each package has its own folder. ✅ They hold no passwords, but they do hold the VM's
  computer name and account name.

| Part | Passes when |
|---|---|
| 3 | All five codes are as expected, and Chrome opened |
| 4 | Six times 0 |
| 5 | 0, your account name, 0 |
| 6 | 0 and Chrome gone, after a real update |
