# Package.json

What the wrapper reads. The [command line](command-line.md) writes this file. Its [extra steps](command-line.md#extra-steps) cover
the usual cases. For anything else, such as arguments for a script, start from a folder in `samples`. Every path is relative to the package folder. `Packaging.Settings.psm1` checks the file and is the
exact definition.

## Top level
| Name | Holds |
|---|---|
| `schemaVersion` | 1 |
| `packageId` | `Publisher.Product`. 60 characters at most with a shortcut for `EachUser` |
| `actions` | Which of `Install`, `Uninstall`, `Repair` the package allows |
| `detection` | One rule, or a list of rules that must all be true |
| `steps` | What to do. Order counts within Before, Main and After |
| `files` | SHA-256 hash of every file. The tool fills it in |
| `version` | Optional. The app's version, for the result file that the log collector reads, `{version}` in a firewall rule and `PACKAGING_VERSION` in a script. The tool always fills it in, since wrapper 0.22.0 |
| `skipInstallFrom` | Optional. A version: Install changes nothing and returns 0 when detection finds this version or a newer one |
| `refuseWhenOpen` | Optional. Names of programs, such as `["chrome"]`. While one runs, for any user, the package changes nothing and returns 70027 |
| `refuseWhenAppOpen` | Optional. Regular expression for the app's name in Windows' list. While a signed-in user runs any program from that app's own folder, the same happens |
| `wait` | Optional. [How long to look again](#waiting-and-checks) before it gives up, and when somebody counts as busy |
| `checks` | Optional. [What the PC needs](#waiting-and-checks) before Install and Repair |
| `removeAfterRun` | Optional. Secret files: `{ "file": "Files\\x.json", "neededFor": ["Install"] }`. Only administrators can read them from the start of a run, unless a step runs as the signed-in user |

## Waiting and checks
```json
"wait": { "minutes": 60, "thenGoOn": false, "busy": ["Presentation", "Microphone", "Battery"] },
"checks": { "freeSpaceMB": 800, "pendingRestart": "Warn" }
```

| Name | Holds |
|---|---|
| `minutes` in `wait` | From 0 to 1380. The package looks every minute. One wait covers open programs and a busy person |
| `thenGoOn` | `true` installs after the wait although a program is open or somebody is busy. A low battery still stops it, and so does a program in a folder that the package itself replaces |
| `busy` | Any of `Presentation` (or a full-screen program), `Microphone`, and `Battery` (below 30% and no charger). Giving up returns 70029. With nobody signed in, only the battery counts. `Presentation` needs the module `Packaging.Presentation` and its program |
| `freeSpaceMB` | With less free space on the Windows drive, or on the drive of `-InstallPath`, it returns 70030 |
| `pendingRestart` | `Warn` writes a warning in the log. `Stop` returns 70031 |
| `openFolder` | What to do when people without administrator rights can change the package. `Warn`, also when it is left out: a warning in the log. `Stop`: returns 70032, also for Detect and a dry run. `Protect`: lets only administrators change the folder that holds the packages, and returns 70032 if that isn't enough. Only for a package in `<folder>\<type>\<package name>`. Other tools may use that folder, so read [who may change a package](design.md#who-may-change-a-package) first. The wizard and the command line can't set it yet |

## Detection rules
Each rule has exactly one of these:

| Name | True when | Optional |
|---|---|---|
| `file` | The file exists. Windows variables are allowed | `minimumVersion` |
| `registryKey` | The key exists. Starts with `HKLM\` or `HKCU\` | `valueName`, and with it `equals` or `minimumVersion` |
| `productCode` | Windows lists that MSI or WiX bundle | `minimumVersion` |
| `namePattern` | Windows lists an app with a matching name | `publisher`, `minimumVersion` |
| `provisionedApp` | Windows has that app in Store format, such as `MSTeams`, ready for every user. Only an administrator or SYSTEM can look, and for others Detect returns 70005 | `minimumVersion` |
| `script` | The script in `Scripts` returns 0. It returns 1 for not present | |

`HKCU\`, `%LOCALAPPDATA%`, `%APPDATA%` and `%USERPROFILE%` mean the signed-in user. When nobody is signed in, the wrapper
returns 70022.

`productCode` and `namePattern` look in the PC's own lists of installed apps, not in a user's. A user can write anything in
their own list, so an entry there says nothing about the PC.

When the `Main` step has `runAs: User`, `productCode` and `namePattern` only look in that user's own list of installed apps, and
every action needs a signed-in user, also Detect. The uninstall by name of any step that runs as the user does the same.

## Every step
| Name | Holds |
|---|---|
| `kind` | `Msi`, `Exe`, `Copy`, `Script`, `Firewall`, `Shortcut`, `UserSetting`, `Updater`, `RemoveOldVersions` or `RemoveApp` |
| `when` | `Before`, `Main` or `After`. Main takes `Msi`, `Exe`, `Copy` or `Script` |
| `actions` | For which actions it runs |
| `timeoutMinutes` | 1 to 1440 |
| `runAs` | Optional: `System` (default) or `User`, for `Msi`, `Exe`, `Script` and `RemoveOldVersions`. `User` means the signed-in user, without administrator rights |
| `runIfMainFailed` | Optional, After steps: `true` also runs it when the main step failed |

A Before or After step that fails does not stop the run. It returns 70020 (firewall) or 70021 (anything else).

## Each kind
| Kind | Settings |
|---|---|
| `Msi` | `file`, `transforms`, `patches`, `properties`, `installFolderProperty`, `uninstall` |
| `Exe` | `file`, `arguments` (`Install`, `Repair`), `installFolderArgument` with `{path}` in it, `successCodes`, `restartCodes`, `uninstall`. `{files}` in the arguments becomes the full path of `Files` |
| `Copy` | `file` (the main program, inside `Files`), `folder` in `%ProgramFiles%`, `name`, `version`. Optional `publisher` and `addToPath`. Copies everything in `Files`, except secret files, and lists the app in Windows as `Packaging.<packageId>`. Uninstall removes the folder. See [decision 0008](decisions/0008-copy-programs-without-an-installer.md) |
| `Script` | `file` in `Scripts`, `arguments`, `successCodes`, `restartCodes` |
| `Firewall` | `rules`: `name`, `direction`, `action`, and at least one of `program`, `localPort`, `remotePort`, `remoteAddress`. Optional `protocol`, `profile`. Uninstall removes them. The tool makes one step `After` for both actions. For rules before the install it makes two: `Before` for `Install`, and `After` for `Uninstall` with the same rules. If the install then fails, the wrapper takes away the rules that were new. `program` can hold `{version}`, and start with `%LOCALAPPDATA%`, `%APPDATA%` or `%USERPROFILE%` of the signed-in user, who then gets a rule of their own. `replaceOthers: true` removes the PC's other rules for the same program and direction once the install worked |
| `Shortcut` | `name`, and `target` or `appName` (finds the program after the install). Optional `arguments`, `desktop` (`Everyone`, the default, or `EachUser`) and `removeInstallerShortcut`. `remove: true` deletes one instead. Uninstall removes it. With `onRequest: true` Install only creates it when it is started with `-DesktopShortcut` |
| `UserSetting` | `name`, `key` under each user's part of the registry, `valueName`, and `value` (a whole number). Every user gets it once, at sign-in. A package can have more than one, each with another key or value name. Uninstall stops that for later users |
| `Updater` | `name`, `mode` and `values`: each with `key` below `HKLM`, at least two levels under `SOFTWARE`, `name`, and `value` (a whole number or a text). `TurnOff` sets them after the install, and the uninstall takes back what it set. `Check` only looks. A value that somebody else set always stays. `onlyManaged: true` leaves a PC alone that is not joined to a domain or managed |
| `RemoveOldVersions` | `namePattern`, `belowVersion`, `publisher` |
| `RemoveApp` | `namePattern`, `publisher`. Removes one other app that the uninstall leaves behind, in any version. It only takes an app that Windows Installer manages. When more than one fits for the whole PC, it removes none and the run returns 70021. None found is fine. What is there for one user only is removed as that user, now or at their next sign-in ([why](decisions/0018-remove-a-users-app-as-that-user.md)) |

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
