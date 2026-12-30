# Package.json

What the wrapper reads. The wizard will write this file (step 3); until then, start from a folder in `samples`. Every path
is relative to the package folder. `Packaging.Settings.psm1` checks the file and is the exact definition.

## Top level
| Name | Holds |
|---|---|
| `schemaVersion` | 1 |
| `packageId` | `Publisher.Product` |
| `actions` | Which of `Install`, `Uninstall`, `Repair` the package allows |
| `detection` | One rule, or a list of rules that must all be true |
| `steps` | What to do. Order counts within Before, Main and After |
| `files` | SHA-256 hash of every file. `New-TestPackage.ps1` fills it in |
| `removeAfterRun` | Optional. Secret files: `{ "file": "Files\\x.json", "neededFor": ["Install"] }` |

## Detection rules
Each rule has exactly one of these:

| Name | True when | Optional |
|---|---|---|
| `file` | The file exists. Windows variables are allowed | `minimumVersion` |
| `registryKey` | The key exists. Starts with `HKLM\` or `HKCU\` | `valueName`, and with it `equals` or `minimumVersion` |
| `productCode` | Windows lists that MSI | `minimumVersion` |
| `script` | The script in `Scripts` returns 0. It returns 1 for not present | |

`HKCU\`, `%LOCALAPPDATA%`, `%APPDATA%` and `%USERPROFILE%` mean the signed-in user. When nobody is signed in, the wrapper
returns 70022.

## Every step
| Name | Holds |
|---|---|
| `kind` | `Msi`, `Exe`, `Script`, `Firewall`, `Shortcut` or `RemoveOldVersions` |
| `when` | `Before`, `Main` or `After`. Main takes `Msi`, `Exe` or `Script` |
| `actions` | For which actions it runs |
| `timeoutMinutes` | 1 to 1440 |
| `runAs` | Optional: `System` (default) or `User`, for `Msi`, `Exe` and `Script` |
| `runIfMainFailed` | Optional, After steps: `true` also runs it when the main step failed |

A Before or After step that fails does not stop the run. It returns 70020 (firewall) or 70021 (anything else).

## Each kind
| Kind | Settings |
|---|---|
| `Msi` | `file`, `transforms`, `patches`, `properties`, `installFolderProperty`, `uninstall` |
| `Exe` | `file`, `arguments` (`Install`, `Repair`), `installFolderArgument` with `{path}` in it, `successCodes`, `restartCodes`, `uninstall` |
| `Script` | `file` in `Scripts`, `arguments`, `successCodes`, `restartCodes` |
| `Firewall` | `rules`: `name`, `direction`, `action`, and at least one of `program`, `localPort`, `remotePort`, `remoteAddress`. Optional `protocol`, `profile`. Uninstall removes them |
| `Shortcut` | `name`, `target`, `arguments`, or `remove: true` to delete one. Uninstall removes it |
| `RemoveOldVersions` | `namePattern`, `belowVersion`, `publisher` |

0 and 1707 always mean success, and 1641 and 3010 always mean a restart. The two code lists add to those.

## Uninstall
An `Msi` step uses its own MSI unless `uninstall.namePattern` is set. An `Exe` step needs exactly one of these:

| Name | Removes the app with |
|---|---|
| `namePattern` | What Windows lists under a matching name. Optional: `publisher`, `highestVersion`, `arguments`, `removeEveryMatch` |
| `path` and `arguments` | A program at a fixed path |
| `file` and `arguments` | A program in `Files` |

🛑 Never put a password or key in `arguments` or `properties`. The log shows them. See
[decision 0003](decisions/0003-hide-values-in-packages.md).
