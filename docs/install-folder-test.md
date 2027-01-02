# Test the script that closes `C:\Install`

Windows lets every user change files in a folder such as `C:\Install`, and packages there run as SYSTEM. This script closes the folder.
[Why, and how it was decided](decisions/0017-close-the-install-folder.md).

For one test PC or a virtual machine, never a PC that others use. Parts 1 to 3 went as expected on one Windows virtual machine on
2027-01-02. ⚠ Nothing ran in BMC yet. Take the newest copy of the script: earlier ones leave older packages open.

You need two things, and about ten minutes, or twenty with the part about secrets:
- **The folder `src\Bmc\InstallFolder`** of this repository, copied to `C:\Temp\InstallFolder`. The ready-made tool has it as `Packager\Bmc\InstallFolder`.
- **Two accounts:** one with administrator rights, and one without.

## 1. Look, without changing anything
🟪 **ELEVATED** · PowerShell 5.1 · test PC · read-only · step 1
```powershell
$script = 'C:\Temp\InstallFolder\Invoke-RM.InstallFolder.ps1'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $script -WhatIf; "Code $LASTEXITCODE"
```
Expect code 1, and lines that say what is open or missing.

## 2. Close both folders
The first line saves the old permissions, for part 5.

🟪 **ELEVATED** · PowerShell 5.1 · test PC · makes changes (permissions of `C:\Install`, makes `C:\Program Files\InstallClosed`) · step 2, same window
```powershell
icacls C:\Install /save C:\Temp\install-before.txt
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $script; "Code $LASTEXITCODE"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $script; "Code $LASTEXITCODE"
icacls C:\Install
icacls 'C:\Program Files\InstallClosed'
Get-ChildItem C:\Install\Logs\Remediations\InstallFolder | Get-Content
```
Expect code 0 twice, the second time with `Healthy`. The log says how many files and folders had older permissions. Code 1 is right when the log names files that a user made. In the lists, only
`C:\Install` has a line for Users, with `(RX)`. Neither has Authenticated Users.

## 3. As the user without administrator rights
Sign in as that user, and open a normal PowerShell window.

🟦 **NORMAL** · PowerShell 5.1 · test PC · tries to make two small text files
```powershell
Get-ChildItem C:\Install
Set-Content C:\Install\test.txt 'test'
Get-ChildItem 'C:\Program Files\InstallClosed'
Set-Content 'C:\Program Files\InstallClosed\test.txt' 'test'
```
Expect: the first works. The other three say that access is denied.

## 4. A file with a secret
Make a folder `C:\Temp\Secret` with a copy of `C:\Windows\System32\where.exe` and a text file `credentials.txt` that says
`not a real secret`. Then, in the folder `Packager` of the tool:

🟦 **NORMAL** · PowerShell 5.1 · test PC · makes changes (builds a package) · ✏️ edit first: `<packages>`, a new folder · untested
```powershell
.\packager.exe folder '<packages>' --create
.\packager.exe build C:\Temp\Secret --main where.exe --name Sample.Secret --app-name 'Sample Secret' --copy-to '%ProgramFiles%\Sample Secret' --app-version 1.0 --remove-after-run credentials.txt --refuse-when-open notepad --wait 5
```
Copy `<packages>\Generated\Applications\Sample.Secret\Build\Sample.Secret` to `C:\Install\Applications\Sample.Secret`. The user without
rights opens Notepad. That makes the package wait. Then start it:

🟪 **ELEVATED** · PowerShell 5.1 · test PC · makes changes (installs a harmless sample as SYSTEM) · ✏️ edit first: the folder of this repository · untested
```powershell
& '<repository>\tools\Invoke-PackageAsSystem.ps1' -PackageFolder C:\Install\Applications\Sample.Secret -Arguments '-Action Install -Execute'
```
🟦 **NORMAL** · PowerShell 5.1 · test PC, the user without rights, while the package waits · read-only · untested
```powershell
Get-Content C:\Install\Applications\Sample.Secret\Files\credentials.txt
```
Expect: access is denied. Close Notepad. The package ends with 0, and `credentials.txt` is gone.

## 5. Put it back, if you want to
🟪 **ELEVATED** · PowerShell 5.1 · test PC · makes changes (the old permissions of `C:\Install`) · untested
```powershell
icacls C:\ /restore C:\Temp\install-before.txt
```
`C:\Program Files\InstallClosed` can stay, or be removed when it is empty.

## What to write down
The codes of parts 1 and 2, and whether parts 3 and 4 went as expected. Leave out computer and user names.
