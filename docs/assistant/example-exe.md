# Example: an EXE

**Asked:** "Package Notepad++, 64-bit. Many PCs have an older version. Don't close it while somebody is typing. We update it
ourselves."

The packager ran `.\packager.exe inspect "<Downloads folder>\npp.8.9.9.1.Installer.x64.exe"`. What matters in its output:
```text
  Kind             NSIS
  Name             Notepad++  (from the file's version information)
  Version          8.9.9.1  (from the file's version information)
  Signed by        NOTEPAD++ (valid)
```

| Value | From | Checked |
|---|---|---|
| `/S` for a silent install | The tool knows NSIS | ✅ |
| `/noUpdater` leaves the updater out | [The maker's manual](https://www.npp-user-manual.org/docs/command-prompt) | ✅ |
| Windows lists it as `Notepad++ (64-bit x64)` | A PC that has it | ✅ |
| Windows lists version 8.9.9.1 | A PC that has it. The installer says the same | ✅ |

🟦 **NORMAL** · PowerShell 5.1 · packager's PC · makes changes (creates one package) · ✏️ edit first: the folder
```powershell
.\packager.exe build "<Downloads folder>\npp.8.9.9.1.Installer.x64.exe" --name NotepadPlusPlus.Editor --install-arguments "/S /noUpdater" --updater none --uninstall-name '^Notepad\+\+ \(64-bit x64\)$' --minimum-version 8.9.9.1 --refuse-when-app-open --wait 60
```
- `--install-arguments`: replaces the tool's own switch, so `/S` is in it again.
- `--updater none`: true here, because `/noUpdater` leaves the updater out.
- `--uninstall-name`: the exact name, with a `\` before `+`, `(` and `)`. It finds the app and removes it.
- `--minimum-version`: without it, a PC with an older version would count as installed and never get the update.
- `--refuse-when-app-open --wait 60`: waits up to an hour while the app is open, then changes nothing and returns 70027.

**Next version:** the number in `--minimum-version` goes up with it:

🟦 **NORMAL** · PowerShell 5.1 · packager's PC · makes changes (creates one build) · ✏️ edit first: the file and the version
```powershell
.\packager.exe update NotepadPlusPlus.Editor "<new installer>" --minimum-version <new version>
```
