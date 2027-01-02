# Notepad++ (sample EXE package)

## What it does
Installs Notepad++ 8.9.9.1 for all users, blocks its updater in the firewall and adds a desktop shortcut. Uninstall finds
the app by its name only.

## How to run
See `docs/vm-test.md` in the repository. It does not support `-InstallPath`, because the firewall rule and the shortcut
point at the default folder.

## Exit codes
The same as for the Chrome sample, and:

| Code | Meaning | What to do |
|---|---|---|
| 70020 | Installed, but the firewall rule failed | Read the log |
| 70021 | Installed, but another step failed | Read the last line of the log |
| 70026 | Several apps match the name, or no silent uninstall is known. Nothing was removed | Read the log |

## Support
Packaging team
