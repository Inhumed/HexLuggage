# Example: an EXE with a script of your own

**Asked:** "The same app, but it has to bring a settings file to `C:\ProgramData\Sample App`, and take it away again with the
uninstall."

No option of the tool copies an extra file, so this needs a script. ⚠ The folder and the settings file are made up, and the app
in this example doesn't read them. They show how it is done.

Put the installer and the settings file in one folder, and the script in another one:
```text
<work folder>\Installer\npp.8.9.9.1.Installer.x64.exe
<work folder>\Installer\app-settings.json
<work folder>\Scripts\Set-AppSetting.ps1
```

🟦 **NORMAL** · PowerShell 5.1 · packager's PC · makes changes (creates one package) · ✏️ edit first: the two folders
```powershell
.\packager.exe build "<work folder>\Installer" --main npp.8.9.9.1.Installer.x64.exe --name Sample.EditorWithSettings --install-arguments "/S /noUpdater" --updater none --uninstall-name '^Notepad\+\+ \(64-bit x64\)$' --minimum-version 8.9.9.1 --script "after install, uninstall <work folder>\Scripts\Set-AppSetting.ps1"
```
- The folder instead of the file: everything in it goes into the package, so the script finds `app-settings.json`.
- `--main`: the file that starts the install.
- `--script`: runs after the install and after the uninstall. The script asks `PACKAGING_ACTION` which of the two it is.

Try the script alone first. It only says what it would do:

🟦 **NORMAL** · PowerShell 5.1 · packager's PC · read-only · ✏️ edit first: the folder
```powershell
Set-Location '<work folder>'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Scripts\Set-AppSetting.ps1 -Action Install -FilesFolder .\Installer -WhatIf
```

🟩 **SAVE AS FILE** · `<work folder>\Scripts\Set-AppSetting.ps1`
[Set-AppSetting.ps1](Set-AppSetting.ps1) <!-- put in: Set-AppSetting.ps1 -->

**In the test, also check** that the file is there after the install and gone after the uninstall. When the script fails, the
package returns 70021.
