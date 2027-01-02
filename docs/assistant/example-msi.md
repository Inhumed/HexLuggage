# Example: an MSI

**Asked:** "Package 7-Zip for every user, 64-bit. Some PCs may have this version already."

The packager ran `.\packager.exe inspect "<Downloads folder>\7z2607-x64.msi"`. What matters in its output:
```text
  Kind             MSI
  Name             7-Zip 26.07 (x64 edition)  (from the MSI)
  Version          26.07.00.0  (from the MSI)
  Publisher        Igor Pavlov  (from the MSI)
  Signed by        nobody
  Product code     {23170F69-40C1-2702-2607-000001000000}
```

| Value | From | Checked |
|---|---|---|
| Silent install | The tool: an MSI needs no switches | ✅ |
| Detection: the product code | The tool's output | ✅ |
| No signature | The tool's output. Compare the hash with the maker's download page | ⚠ for the packager |
| It doesn't update itself | The packager knows the app. Look in its options on the test PC | ⚠ until the test |
| Older versions are removed by the new MSI | Not known from the output | ⚠ until the test of the update |

🟦 **NORMAL** · PowerShell 5.1 · packager's PC · makes changes (creates one package) · ✏️ edit first: the folder
```powershell
.\packager.exe build "<Downloads folder>\7z2607-x64.msi" --name IgorPavlov.7-Zip --skip-if-installed --updater none
```
- `--name`: publisher and product, without the version.
- `--skip-if-installed`: nothing changes on a PC that has this version or a newer one.
- `--updater none`: says that the app has no updater of its own.

**Not needed:** `--uninstall-name`, because the same MSI removes the app.
