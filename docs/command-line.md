# Command line

`packager.exe` turns an installer into a package. It never runs the installer. Nothing has to be installed: copy the tool's
folder anywhere, also to a network share.

## Get it
[The zip](../download/HexLuggage-0.4.0.zip) holds it, ready to run. To make it yourself with the .NET SDK:

🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (creates one folder) · ✏️ edit first: the folder
```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\New-ToolFolder.ps1 -OutputFolder "<new folder>"
```

## First time
🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (creates the Packages folder) · ✏️ edit first: the folder
```powershell
.\packager.exe folder "<any location>\Packages" --create
```
The tool remembers this folder for you. To use one that is already there, leave out `--create`.

## Make a package
🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (creates one package) · ✏️ edit first: the file
```powershell
.\packager.exe build "<Downloads folder>\googlechromestandaloneenterprise64.msi"
```
The new package is in `Generated\Applications\Google.Chrome\Build\Google.Chrome`, with its README. Each value shows where it
came from. Look at the ones marked `suggested`, then test the package on a test PC.

Look at an installer first, without making anything:

🟦 **NORMAL** · PowerShell 5.1 · your PC · read-only · ✏️ edit first: the files
```powershell
.\packager.exe inspect "<file or folder>"
.\packager.exe arguments "<file>"
```
`packager help` lists every option.

**Start with saved choices.** A template fills in the options that you don't give yourself:

🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (a template and a package) · ✏️ edit first: the names and the file
```powershell
.\packager.exe template save Sample.App --name "Office apps" --leave-out owner
.\packager.exe template list
.\packager.exe build "<file>" --template "Office apps"
```
Without `--template`, the command line uses no template. Only the wizard starts with the one from `template standard`. The names in
the first column of `template list` are the ones for `--leave-out`. [The wizard's page](wizard.md#templates) says what a template
holds. An option counts more than that part of the template: with `--wait`, its minutes and `--install-after-wait` come from you.

**Each build is scanned** by Microsoft Defender on your PC. A threat stops it. [The wizard's page](wizard.md#the-virus-scan) says
what happens when Defender can't scan.

**A program without an installer,** such as a Sysinternals tool, is copied to the PC instead of run:

🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (creates two packages) · ✏️ edit first: the paths and the version
```powershell
.\packager.exe build "<folder>\procexp64.exe" --copy-to auto --accept-license
.\packager.exe build "<folder>\SysinternalsSuite" --main procexp64.exe --name Sysinternals.Suite --app-name "Sysinternals Suite" --app-version 2026.12.15 --copy-to auto --add-to-path --accept-license
```
`--accept-license` accepts the license for every user, so your organization has to agree with it.
[The wizard's page](wizard.md#a-program-without-an-installer) says what the package does.

## Publish it, and go back
After the test, make the build the live version. BMC and Intune use the package in `Built\<Type>\<Name>\Current`.

🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (moves the build to Built) · ✏️ edit first: the name and note
```powershell
.\packager.exe publish Google.Chrome --note "What changed"
.\packager.exe list Google.Chrome
```
Every version stays in `Archive`, as `<version>-b<build>`. Go back to one with its name from the list:

🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (replaces the live version) · ✏️ edit first: the name and version
```powershell
.\packager.exe rollback Google.Chrome --to 1.2.3-b1 --note "Why"
```
- **When something goes wrong halfway,** the version that was live stays live. A publish that was cut off is cleaned up by the next one.
- **A damaged live version:** roll back to the same version, and its copy from `Archive` replaces it.
- **Status:** `status <name> --to Validated`, then `Deployed`. `Legacy` retires a package, `Published` starts again.
- **At the same time:** only one person can change a package. The second one sees who is busy, also when the package is open in
  that person's wizard.

## Use a newer installer, or build it again
🟦 **NORMAL** · PowerShell 5.1 · your PC · read-only
```powershell
.\packager.exe updates
```
This lists the files in `Intake` that are named like the installer of a package you have, unless they are older.

🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (creates one build) · ✏️ edit first: the name and file
```powershell
.\packager.exe update Google.Chrome "<new installer>"
```
- **What stays:** everything you entered, such as arguments, properties, the uninstall name and the shortcut.
- **Which build it goes on from:** the one in `Generated`, because it is the newest work, or the live version when nothing is there.
  The line "Choices from" says which one. When the other one has different choices, a note names them, because they are not used.
- **What is read again:** the app's name, version, product code and silent arguments, unless you entered them.
- **When it stops:** another signer, another kind of installer or platform, an older version, a new major version, another file
  with the same version, an entry that has the old version in it, or an MSI property that the new MSI no longer has. It says why. Add `--allow-changes` when that is all right.
  A signature that is not valid always stops it.
- **PCs with the older version** can still count as installed. The tool says so, and `--minimum-version` changes it.
  It must be the version that Windows lists after the install, so test it on one PC. A higher one makes every install end with 70025.

To get installers into `Intake`, use `intake`. The originals always stay where they are:

🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (copies files) · ✏️ edit first: the paths and the name
```powershell
.\packager.exe intake add "<installer or folder>" --name Google.Chrome
.\packager.exe intake find "<folder>" --yes
.\packager.exe intake back
```
- **`add`** copies it to a new folder in `Intake` with that name.
- **`find`** looks for newer installers for your packages. Without `--yes` it only lists them. With it, they are copied to `Intake`,
  and the older ones move to `Intake Replaced`.
- **`back`** lists what can be put back. Add the name of a package to undo its last one, or a name from that list, in quotes.

To build every newer installer in `Intake` at once, or only some packages, use `updates --build`:

🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (creates builds) · ✏️ edit first: the names, or leave them out for all
```powershell
.\packager.exe updates --build Google.Chrome NotepadPlusPlus.Editor
```
It skips a package that needs a look first, or that already has a build in `Generated`, and says why. The others are still built.
`--allow-changes` and `--replace` build those too. A signature that is not valid is always skipped.

`rebuild Google.Chrome` builds a package again with the installer it already has, for example after a new wrapper. Both start from
the build in `Generated`, or from the live version when nothing is there. Add `--replace` when `Generated` already has a build.
The live version doesn't change until you publish.

`update` with the installer that the package already has stops with "Nothing was built". Use `rebuild` for that. It needs no
`--allow-changes`. [Build it again](wizard.md#build-it-again) says which packages need it, and what happens on PCs that have the app.

## Remember where an installer comes from
🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (saves notes) · ✏️ edit first: the values
```powershell
.\packager.exe details Google.Chrome --download-address "https://example.com" --instructions "Take the x64 MSI" --latest-version 1.3
```
Without options it shows what is saved. The details are kept in `Details.json` beside the package, so they never need a new build.
When `--latest-version` is newer than the package, `list` says that it is out. Clear a value with, for example, `--note=""`.

## Take the choices to another Packages folder
🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (creates a file, then a build) · ✏️ edit first: the names and files
```powershell
.\packager.exe export Google.Chrome "<new file>.json"
.\packager.exe import "<that file>.json" "<installer>"
```
The file holds everything you chose and the details, but not the installer. `import` works like `update`: it stops when something
important differs from the installer that the choices were made with. The file is plain text, so check it before you share it.

Your own scripts aren't in the file either. `import` names the ones it misses. Add each one again with its file name, such as
`--script "After install <folder>\Set-Sample.ps1"`, or build without them with `--allow-changes`. `update` takes `--script` too,
for a new version of a script or one more: it replaces the script with the same file name.

## Tools, and packages without the wrapper
🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (creates one build) · ✏️ edit first: the paths, names and version
```powershell
.\packager.exe build "<folder with scripts>" --without-wrapper --name Sample.Scripts --app-version 1.0
.\packager.exe build "<program>" --tool --name Sample.Tool
```
The files go into the package exactly as they are, and nothing is added. Publishing, versions, rollback and `update` work the same.
A script doesn't say its version, so `--app-version` is needed. A tool goes under the type Tools and can't become Deployed.
Without the wrapper there is no dry run, no log and no check after the install, unless your files do that themselves.

## Make the files for Intune
First package Microsoft's packing tool once. Its license doesn't let us bring it along, so get `IntuneWinAppUtil.exe` from
[Microsoft's page](https://github.com/microsoft/Microsoft-Win32-Content-Prep-Tool) and read the license there.

🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (publishes one tool) · ✏️ edit first: the folder
```powershell
.\packager.exe build "<Downloads folder>\IntuneWinAppUtil.exe" --tool --name Microsoft.Win32ContentPrepTool
.\packager.exe publish Microsoft.Win32ContentPrepTool
```
Then, for each published package:

🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (saves settings, makes files) · ✏️ edit first: the names and values
```powershell
.\packager.exe intune-settings Google.Chrome --set owner="IT" --set featured=yes
.\packager.exe intune Google.Chrome
```
- **`intune-settings`** shows everything that goes into Intune, page by page. What you entered is marked `(you)`, and the rest comes
  from the package. `--clear owner` goes back to that. The next version uses the same settings.
- **`intune-defaults`** sets what every package uses without a value of its own, for example `--set owner="IT"`. It works for the
  owner, categories, scope tags, oldest Windows, featured and uninstall in the Company Portal, and counts for every packager.
- **`intune`** makes a folder beside the live package: the `.intunewin` file, `Intune.json` with every value, and sometimes
  `Detect.ps1`. It never changes the package. A copy goes to the version's folder in Archive, so a rollback brings it back.
- **After you publish a new version,** run `intune` again. The old files are in Archive with the old version.
- **Detection** is the package's own. A file, a registry key or an MSI becomes a rule in Intune. For an app that is found by its
  name, Intune gets `Detect.ps1`, which has the same code as the wrapper.
- **The commands** always start our wrapper. The tool opens the finished file and refuses it when Intune would replace them.
- **Packages that this one needs:** `--set "dependencies=Sample.Runtime"`. Those must be published. `Sample.Runtime=check` only
  checks for it. `replaces` works the same, with `=uninstall` to remove the old app first.
- **Logo and script:** give a file, such as `--set "logo=<picture>.png"`. The tool keeps a copy beside the package, so the next
  version has it too, and you can move or delete your own.
- **Extra rules** decide whether a PC gets the app: `requireFile`, `requireRegistry` and `requireScript`, one of each. The script
  writes one value and ends with 0. Intune compares that value with `requireScriptValue`. The tool doesn't run your script, so try it on a test PC.
- **Groups:** `--set "assignRequired=<test group>;<other group>=exclude"`. `assignAvailable` and `assignUninstall` work the same.
- **Settings of a group** go behind its name, with commas between them:
  `--set "assignRequired=<test group>=only:<filter>,notify:restarts,deadline:2027-01-31 18:00"`. What you leave out stays as Intune
  has it.

  | Setting | Takes |
  |---|---|
  | `only`, `except` | The name of a filter. Only the PCs that it finds get the app, or all others. One filter for each group |
  | `notify` | `all`, `restarts` or `none` |
  | `priority` | `background` or `foreground` |
  | `start`, `deadline` | A time such as `2027-01-31 18:00`. `assignAvailable` has no deadline |
  | `time` | `pc` for the PC's own time, or `utc`. Counts for both times |
  | `grace`, `countdown`, `snooze` | Minutes before a restart, for the countdown, and to put the message off. Only when `restart` is `codes` or `force` |
  | `update` | `yes` updates the older app by itself for people who chose it. Only for `assignAvailable`, and only when the app replaces one |
- **Its own older version:** `--set replacesOlder=update` or `uninstall` lets a new version replace the one before it. Otherwise both
  stay separate apps in Intune.
- **Without the wrapper** you also enter `installCommand`, `uninstallCommand`, and `detectFile` or `detectName`.
- **Keep the `.intunewin` file as safe as the package.** It is encrypted, but the key is in it, says Microsoft.

⚠ Set a date as a rule by hand in Intune for now. Nothing has been uploaded to Intune with these files yet.

## Make the rules for BMC
BMC packs a published package into a zip itself, and its rules need the checksum of that zip. So a small script beside BMC looks it
up. ⚠ Nothing here has been tried with a real BMC server yet.

**Once, by whoever manages BMC:**

🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (saves three settings for all packagers) · ✏️ edit first: the folders
```powershell
.\packager.exe bmc-setup --install-folder "C:\Install" --closed-folder "C:\Program Files\InstallClosed" --checksum-folder "<shared folder>"
```
- **`--install-folder`** is where BMC puts packages on a PC. Each one goes to `<type>\<package name>` below it, so that is also the
  destination path of the package in BMC. Packages run as SYSTEM, so only administrators should be able to change that folder. A
  folder directly in `C:\` is open to every user until somebody changes its permissions:
  [who may change a package](design.md#who-may-change-a-package).
- **`--closed-folder`** is the same for packages that users must not read, because they hold a secret. Without it, that is
  `InstallClosed` in Program Files. Nothing in it can run as the signed-in user.
- **`--checksum-folder`** is where the tool and the script exchange three small files. Without it, that is `Checksums` in Packages.

Then copy the folders `Bmc` and `Package` from the tool, side by side, to a machine that can read BMC's package folder. Let a
scheduled task run this every 5 minutes, with an account that may read BMC's folder and write in the checksum folder:

🟦 **NORMAL** · PowerShell 5.1 · BMC's master server · makes changes (writes in the checksum folder) · ✏️ edit first: the folders
```powershell
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "<folder>\Bmc\Update-BmcChecksum.ps1" -BmcFolder "<BMC>\Master\data\Vision64Database\packages" -ExchangeFolder "<shared folder>"
```
It only reads BMC's folder, looks once and stops. It returns 0 when it found everything, 1 when something wasn't there yet, and 2
when it couldn't run. Its logs are in `Logs` in the checksum folder.

**For each published package:**

🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (asks for the checksum, makes files) · ✏️ edit first: the name
```powershell
.\packager.exe bmc Google.Chrome
```
1. The first time it returns 1: the checksum isn't known yet, and now the script is asked for it.
2. Publish the package in BMC, with the name `Google.Chrome.cst`, and wait for the script.
3. Run the same command again. It makes one rule for Install, Uninstall and Detect each, in a folder beside the live package.
4. Import them in BMC. Tick "update operational rule" only, never "update package". BMC recognizes rules by their names.

- **`bmc-settings`** works like `intune-settings`, for more arguments, more exit codes and packages that this one needs.
- **The destination path** that it shows is the one that the package needs in BMC. A package with a secret file goes to the closed
  folder. `--set closedFolder=no` changes that, and `yes` puts another package there. An app that installs as the signed-in user
  can't go there, because that user has to read the package.
- **Packages that this one needs:** the tool lists the links. Add them in BMC on the rule's Dependencies tab, because we don't know
  how an exported rule holds them.
- **Success** is 0, 1641, 1707 and 3010, and for Detect only 0. Add others with `returnCodes`.
- **After a rollback** make the rules again. BMC packs the package again, so the old checksum no longer fits.
- **Without the wrapper** enter `installCommand`. The rule runs it in the package's folder.

### Close the install folder
Windows lets every user change files in a folder such as `C:\Install`, and packages there run as SYSTEM. A script in the tool's folder
closes it: `Bmc\InstallFolder\Invoke-RM.InstallFolder.ps1`. It also makes the closed folder.

| Folder | SYSTEM and administrators | Users |
|---|---|---|
| The install folder, `C:\Install` | Everything | Read and run |
| The closed folder, `C:\Program Files\InstallClosed` | Everything | Nothing |

🛑 Nothing runs it by itself. [Try it on a test PC first](install-folder-test.md), and see [the list for later](rollout.md) before you use it on more PCs.
Tried by hand on one Windows virtual machine, see [test results](test-results.md). ⚠ Not tried with BMC yet.

🟧 **SYSTEM** · PowerShell 5.1 · test PC · read-only · ✏️ edit first: the folder · untested
```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<tool folder>\Bmc\InstallFolder\Invoke-RM.InstallFolder.ps1" -WhatIf
```
It says what is open and what it would change. Without `-WhatIf` it makes the change, also for the packages that are in the folder already.
Running it again does no harm, and also closes a package that somebody moved there from an open folder.

| Code | Meaning | What to do |
|---|---|---|
| 0 | Both folders are closed | Nothing |
| 1 | Something is open. Without `-WhatIf`, a person has to look | Read the log. It names each file that a user made or can still change, and each link. Remove what nobody knows, and send the package again for the rest |
| 2 | It could not check | The last line says why, for example no administrator rights |

Its log is in `Logs\Remediations\InstallFolder` in the install folder, or in the closed folder when the first isn't safe. There is no
log when nothing had to change.

**Make the rule for BMC:**

🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (builds and publishes a package, asks for the checksum) · ✏️ edit first: the folder
```powershell
.\packager.exe build "<tool folder>\Bmc\InstallFolder" --without-wrapper --type Fixes --name Packaging.InstallFolder --app-version 1.0
.\packager.exe publish Packaging.InstallFolder
.\packager.exe bmc-settings Packaging.InstallFolder --set closedFolder=yes --set "installCommand=powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File Invoke-RM.InstallFolder.ps1"
.\packager.exe bmc Packaging.InstallFolder
```
- Then go on as for any package: publish it in BMC, and run the last command again.
- **The package goes to the closed folder,** because in an open one a user could change the script before it runs.
- **Other folders than the usual ones:** add `-InstallFolder "<path>"` and `-ClosedFolder "<path>"` to the command in the third line.
- **Only look:** make a second package with another name, and add `-WhatIf` to its command.

## What it fills in
| Installer | Install | Uninstall | Detection |
|---|---|---|---|
| MSI | Windows Installer, silent | The same MSI | Product code |
| WiX bundle | `/quiet /norestart` | The same file with `/uninstall` | The bundle's code |
| Inno Setup | `/SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART` | By the app's name | By the app's name |
| NSIS | `/S` | By the app's name | By the app's name |
| Anything else | You enter it with `--install-arguments` | By the app's name | By the app's name |

- **Other arguments for the uninstall:** `--uninstall-arguments` replaces the ones in the table for a WiX bundle. For an app that is
  removed by its name, they are for an uninstaller that has no quiet command of its own. An MSI takes them only together with
  `--uninstall-name`.
- **A property of an MSI** has a name in capital letters, such as `--property ALLUSERS=1`. Windows Installer takes no others from outside.
- **One MSI inside an EXE:** the package runs that MSI. `--run-exe` runs the EXE instead.
- **A patch inside an EXE,** as in the installer of Adobe Acrobat: the version comes from the patch (`.msp`), and the package installs the
  patch with the MSI. When `setup.ini` in the EXE names the MSI but there are other MSI files too, the EXE is run, because one of them may
  have to go first. `--run-msi` runs only the named MSI with its patch.
- **An MSI it can't find:** the tool opens the usual kinds of EXE by itself, and uses 7-Zip for more when that is installed on
  your PC ([dependencies](dependencies.md)). It says when a part could not be read. If you know there is an MSI, extract it and
  choose it or its folder. `--unpacker none` leaves 7-Zip out. The [wizard](wizard.md)'s settings can choose another 7-Zip.
- **A folder:** everything in it goes into the package. With a `setup.ini`, as Adobe Acrobat has, the MSI, patch and
  transform it names are used, and the version is the patch's. Without one, the only MSI in it starts the install, or else the
  only EXE. Name another file with `--main`.
- **Your own transform:** put the `.mst` file in the folder with the MSI, choose the folder, and add `--transform own.mst`. Repeat
  it for more; they are used in that order, instead of the ones in `setup.ini`. `--transform none` uses none.
- **A wrong name or version** in the installer: `--app-name` and `--app-version` replace it.
- **The app's name** comes from the installer and can differ from what Windows lists. The package also finds it with its maker's
  name in front, such as "Microsoft Visual Studio Code (User)". After the name only a version, a platform or something in brackets
  may follow, so "Git" doesn't also find "Git LFS". When it still doesn't find the app after an install, the log names every app
  that is new in Windows' list. Then use `--uninstall-name`. Detection by name does not check the version unless you add
  `--minimum-version`.
- **A package from before** found every app whose name starts the same way. An update or a rebuild says so when it now looks more
  strictly. Test the install and the uninstall once more, because Windows may list the app with another word behind its name.
- **An app that opens by itself after the install:** the tool prevents that for Visual Studio Code. Another installer made with
  Inno Setup may need `/MERGETASKS=!name` behind its silent arguments. Each maker picks its own name for that task.
- **An app that updates itself**, such as Chrome, gets a new product code. Give its name with `--uninstall-name`: the package
  then uses that name to remove the app and to detect it. `--detect-file` detects it by a file instead.
- **A file with a secret** in the folder: `--remove-after-run credentials.xml` removes it from the PC after each real run, also
  after a failed one. It stays when nothing was changed and the package has to be tried again later, for example because the app was
  open. Uninstall works without it. To install again on the same PC, the package has to be sent again.
- **A password that a script needs** is hidden in the wizard, under Tools > Secret files ([how](wizard.md#hidden-values)). The
  command line has no option for it, because a command stays in the history. It does use the two files: they go into the package
  and are always removed from the PC after each real run.
- **An app with more than one part:** `--also-detect` names a file or registry key that must be there too. Repeat it for more.
  The app counts as installed only when all of them are true. A rule is a path, `HKLM\key`, or `HKLM\key | value`, and can end
  with `>= version`. A registry value can also end with `= text`.

## Install as the signed-in user
Some installers put an app in one person's own folder, and not in `%ProgramFiles%`. Run as SYSTEM, as BMC and Intune do, they
would install it for SYSTEM itself. With `--install-as-user` **the package still runs as SYSTEM**, and only the installer runs as
the user who is signed in. Keep "System" as the install behavior in Intune.

- **Detection and uninstall** look in that user's own list of installed apps, also when they start as SYSTEM. The same app
  installed for the whole PC doesn't count, and is never removed. `--detect-file` can then start with `%LOCALAPPDATA%`,
  `%APPDATA%` or `%USERPROFILE%`, and `--also-detect` can use `HKCU\`.
- **Nobody signed in:** every action, also Detect, changes nothing and returns 70022. Intune tries again by itself. BMC does when
  you set that in the operational rule or the schedule.
- **More than one person on the PC:** the app is for the one who is signed in, and the one at the screen goes first. Intune finds
  it missing when somebody else signs in, and then installs it for them too. BMC runs the package as often as its schedule says.
- **No administrator rights:** the installer gets none, even when that person has them. If it can't work without, the package
  returns 70028, or the installer's own code such as 1603, and the log says why.
- **An MSI** is told to install for one user (`MSIINSTALLPERUSER=1`). One that is made for the whole PC (`ALLUSERS=1`) is refused
  when you build. Windows Installer writes its log in that user's Temp folder, and the package's log says where.
- **An EXE** needs an installer that its maker offers for one user, often called "user installer". For Inno Setup the package adds
  `/CURRENTUSER`, which helps when the installer can do both. Other kinds may need an argument of their own. One that asks Windows
  for administrator rights is refused when you build. Inno Setup asks only after it has started, so the tool can't see it and warns
  you: for Visual Studio Code take `VSCodeUserSetup`, not `VSCodeSetup`. With the wrong one the user gets a question for an
  administrator's password, and the install fails after a while.
- **Some user installers show windows** although they install silently. PowerToys, for example, opens its own welcome pages, shows a
  command window when it is removed, and is listed twice in Windows: once for the user and once for the whole PC.
- **Older versions** (`--remove-older`) are removed as that user too, and only that user's own.
- **Your own scripts** still run as SYSTEM. They get the user's folder in [a variable](#extra-steps).
- **Not possible together:** a desktop shortcut from the package, and a program without an installer.

The wizard has the same choice on step 3.

## When the app is there already
Without an option, Install runs the installer again. With `--skip-if-installed` it first looks with the package's own
detection. When this version or a newer one is there, it changes nothing, returns 0, and the log says "Already installed".

- **Works the same in BMC and Intune.** Intune also looks by itself before a required install. BMC doesn't.
- **An older version, or no version found:** it installs as usual. The log says when detection showed no version.
- **Nothing else runs either,** such as a desktop shortcut or an extra step.
- **The version** is the package's own. If the test shows that Windows lists another one, correct it with `--app-version`.

## When somebody has the app open
Some installers close the app without asking, as Chrome's does, and people can lose work. The log always names what was closed.
With `--refuse-when-open "chrome"` the package changes nothing while that program runs, and returns 70027. This counts for
Install, Uninstall and Repair, and for every user on the PC.

- **The name** is what Task Manager shows under Details. Use `;` between several.
- **`--refuse-when-app-open`** needs no names: it counts every program that a signed-in user runs from the app's own folder. An
  app with a helper that always runs never counts as closed. Then name its main program instead.
- **`--wait 60`** lets the package look again every minute for up to an hour, and start as soon as the app is closed. When
  it gives up, nothing was changed. A restart of the PC during the wait ends the package, also with nothing changed.
- **`--install-after-wait`** installs anyway after the wait. ⚠ The installer may then close the app, and unsaved work can be lost.
- **`--refuse-when-busy`** with `presentation`, `microphone` or `battery` does the same for a person who should not be disturbed,
  and returns 70029. The log never names the app that uses the microphone. Nobody signed in: only the battery counts.
- **The log** says when the wait began, what it waited for and how it ended.

### Trying again
A package can't start itself again, so the next try comes from BMC or Intune.

- **BMC:** enter it in the schedule of the rule. `--try-again-hours` and `--try-again-days` (4 hours and 7 days) don't change the
  package. The tool shows them again when you make the rules. With `--try-again-hours 0` it says to run the rule once.
- **Intune** tries a "retry" code up to three times, five minutes apart, and then again about a day later. That can't be set. The
  tool adds the wait to Intune's own time limit, which is a day at most. A shorter wait suits Intune.
- **Somebody who never closes the app** never gets the update. So use this where lost work matters more than a late update.

## Before the install
- **Free disk space** is checked for Install and Repair. The package suggests three times the size of its files, and at least
  500 MB. `--free-space 2000` asks for another amount and `--free-space 0` for none. With less, nothing changes and it returns
  70030. Intune gets the same number as its own requirement.
- **A pending restart** only gives a warning in the log, because many PCs wait for one and most installs work anyway. With
  `--stop-for-restart` the package changes nothing and returns 70031.
- **Packages from before these checks** keep working as they did, also after an update.

## The app's own updates
Apps such as Firefox update themselves. Then PCs run versions that nobody tested, and the package's version means little. So every
package has an answer to the question what happens with the app's own updates.

| `--updater` | The package |
|---|---|
| `off` | Sets the values that the app's maker documents, after each install. The uninstall takes back only those |
| `none` | Does nothing. The app has no updater |
| `policy` | Changes nothing. The log says whether Group Policy has set the values |
| `on` | Does nothing. Needs `--updater-reason`, which goes in the README |

Without it, the package turns the updates off when the tool has a rule for the app. ⚠ **From then on, the app only gets security
fixes when you deploy a newer package.**

- **Rules come with the tool** for Mozilla Firefox, Google Chrome, Adobe Acrobat and Adobe Acrobat Reader. Google advises against it,
  and Chrome only listens on PCs that are joined to a domain or managed. On another PC the package leaves Chrome alone and warns
  in its log. The Classic versions of Acrobat have no rule.
- **Group Policy always wins.** A value that is there already and is not the package's own stays as it is, also after the
  uninstall. The log says so, with a warning when the app still updates itself.
- **A rule of your own** is a file in the folder `Updaters` of your Packages folder, such as `sample-app.json`. It counts more than
  the tool's rule for the same app. The tool names a file that it can't use, and goes on without it:

```json
{
  "schemaVersion": 1,
  "name": "Sample App",
  "product": "^Sample App",
  "maker": "^Sample",
  "source": "https://example.com/how-to-turn-off-updates",
  "values": [ { "key": "SOFTWARE\\Policies\\Sample\\App", "name": "Update", "value": 0 } ]
}
```

`product` and `maker` are regular expressions for the installer's product name and publisher, and both must match. `source` is the
maker's own page about it. Keys are below `HKLM`. Optional: `architecture` (`x86`, `x64` or `arm64`), `onlyManaged` and a `note` for
the packager. Settings that are not in the registry, such as a file or a scheduled task, need a script of your own.

## Repair
`--allow-repair` lets a package with an MSI also repair the app: `-Action Repair -Execute` puts missing and damaged files back.
BMC then gets a rule for it. Intune has no repair of its own.

## Desktop shortcut
`--desktop-shortcut auto` adds a shortcut to each user's own desktop, where they can delete it without administrator rights.
The package looks for the program after the install, so it also works with `-InstallPath`.

| Option | What it changes |
|---|---|
| `--desktop-shortcut "%ProgramFiles%\Sample\sample.exe"` | Always opens this program. Then `-InstallPath` does not work |
| `--shortcut-name "Our editor"` | Another name than the app's |
| `--shortcut-for-everyone` | One shortcut on the public desktop, which only administrators can delete |
| `--keep-installer-shortcut` | Leaves the shortcut that the installer itself put on the public desktop |
| `--shortcut-on-request` | Only when the package is started with `-DesktopShortcut` |

🟫 **PASTE IN APP** · BMC and Intune · install command with a shortcut on request
```text
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File Invoke-Package.ps1 -Action Install -Execute -DesktopShortcut
```
A package without a shortcut setting returns 70003 for this argument.

- **How it finds the program:** a shortcut with the app's name in the Start menu, then a shortcut that this install made, then
  the app's icon in Windows' list of installed apps. When that isn't exactly one program, the package returns 70021 and the log
  lists what it found. Enter the program's path then.
- **Who gets it when:** the signed-in user at once, everyone else at their next sign-in. A shortcut that somebody deleted stays
  away after an update, or after Windows repairs the app. Uninstall takes it away in the same way. One that a user renamed stays.
- **When a later version has no shortcut,** or one with another name or place, its install removes the old one. See
  [what an earlier version left behind](#what-an-earlier-version-left-behind).
- [Decision 0007](decisions/0007-shortcut-on-own-desktop.md) explains how this works and its limits.

## What an earlier version left behind
There is nothing to choose here. When a package is installed or uninstalled and that worked, it also removes what an earlier
version of the same package added and this version doesn't have any more:

| Added by the earlier version | What happens |
|---|---|
| A desktop shortcut, on the public desktop or on each user's own | Removed. One that the installer has replaced since stays |
| An accepted license for every user | Users who sign in later don't get it any more. Who has it keeps it |
| Firewall rules | Removed |
| A program without an installer, and the new version has an installer | Removed before the installer runs. While the program is open, the package returns 70027 and changes nothing. If the new installer then fails, the PC has neither |

- **When something can't be removed,** the package returns 70021, or 70020 for a firewall rule. The app itself is installed.
- **Limits:** a shortcut on the public desktop is only known when wrapper 0.11.0 or newer made it. And the tool must still have
  the earlier version in `Generated` or `Built` when it builds the new one. If not, the log names what stays behind.

## Extra steps
These run around the installer. They run in this order, whatever the order of the options:

| Order | Option | What it does |
|---|---|---|
| 1 | `--remove-older auto` | Removes installed apps with the same name as for the uninstall and a version below the package's. Give a pattern such as `"^Old App$"` for another name |
| 2 | `--script "before install C:\Work\Stop-Sample.ps1"` | Runs a PowerShell script of your own. `before uninstall` runs it before the uninstall |
| 3 | `--firewall-before-install` | Adds the firewall rules here and not at 6 |
| 4 | | The installer itself, or the uninstall |
| 5 | `--desktop-shortcut` | See above |
| 6 | `--firewall "Allow in TCP 8080"` | Adds a Windows firewall rule. Uninstall removes it |
| | `--replace-firewall-rules` | Also removes the rules that Windows or others made for the same programs |
| 7 | `--script "after install, uninstall C:\Work\Clear-Sample.ps1"` | Runs a script afterwards, here for both |

`--script` and `--firewall` can be repeated. Scripts run in the order of the options.

- **A firewall rule** is `Allow` or `Block`, `in` or `out`, and then ports, a program or both, such as
  `Block out UDP 5000-5010 %ProgramFiles%\Sample\sample.exe`. Ports are the PC's own for `in`, and the other computer's for `out`.
  A rule with a program only fits the usual folder, so `-InstallPath` does not work then. A new version of the package replaces
  the rules that it still has. Once its install worked, it removes the ones that it no longer has. The uninstall removes every rule
  that any version of the package made, also when this version has none. Only packages built with wrapper 0.8.0 or newer do that.
- **Firewall rules before the install** are for an app that must be allowed, or blocked, from its first start. The path of its program
  is known then, but the file doesn't have to be there yet. If the install fails, the package takes away the rules that this run
  added. A rule that the PC had already stays, because an older version may need it. If a rule can't be added, the install still
  goes on and the package returns 70020. The uninstall removes the rules at its end.
- **A program in the signed-in user's own folder** starts with `%LOCALAPPDATA%`, `%APPDATA%` or `%USERPROFILE%`, and `{version}` in a
  path is the package's version: `Allow in %LOCALAPPDATA%\Sample\bin\{version}\sample.exe`. The package fills both in when it runs,
  so an update needs no new rule. Without ports the rule covers every protocol, so TCP and UDP need no rules of their own. Each user
  who is signed in during an install gets a rule, and the uninstall removes them all. When nobody is signed in, the install goes on
  without the rule and returns 70020. When an update fails, the rule is for the older version again.
- **Rules that others made** can get in the way. When a program without a rule listens for the first time, Windows makes rules of its
  own. For a user without administrator rights they
  [always block](https://learn.microsoft.com/en-us/windows/security/operating-system-security/network-security/windows-firewall/rules),
  and a rule that blocks wins over one that allows. `--replace-firewall-rules` turns off the PC's other rules for exactly the same
  program and direction. It removes them when the install worked, and turns them on again when it failed. Rules from a policy stay.
- **A script** must not ask anything, runs as SYSTEM, and may take as long as the time limit. It returns 0 for success, or 3010
  when the PC has to restart. The package gets a copy, so you can change or delete yours afterwards. Its folder in the package is
  `Scripts`. Put files that it needs in the folder with the installer: from the script they are in `..\Files`.
- **What a script can ask for** is in environment variables. They are empty where the package doesn't know them, and a script that
  you make run as the signed-in user in Package.json doesn't get them.

  | Variable | Holds |
  |---|---|
  | `PACKAGING_ACTION` | `Install`, `Repair` or `Uninstall` |
  | `PACKAGING_FILES` | The folder with the installer |
  | `PACKAGING_VERSION` | The package's version |
  | `PACKAGING_USER`, `PACKAGING_USER_SID` | The signed-in user. On a PC with several, the one at the screen goes first |
  | `PACKAGING_USER_FOLDER` | That user's folder, such as `C:\Users\sample` |

  A script with a parameter of its own can use one as its default: `param([string]$Action = $env:PACKAGING_ACTION)`.
- **When an extra step fails,** the rest still runs, also the installer after a failed script. The package then returns 70020 for a
  firewall rule and 70021 for anything else. When the installer itself fails, nothing after it runs.
- **Removing older versions** is only for installers that leave the old one there. If the new version then fails to install, the PC
  has none. The package's version must be numbers, such as 8.7.1.

## Plugins
`packager plugin list` shows the approved plugins with their actions, and `packager plugin run <plugin> <action>` starts one. How to
approve, use and write them: [plugins](plugins.md).

## Logs and exit codes
Logs: `%LOCALAPPDATA%\Packager\Logs`, the newest 50 runs.

| Code | Meaning |
|---|---|
| 0 | Done |
| 1 | `check` or `list` found problems, `bmc` still waits for a checksum, or a plugin has problems |
| 2 | Could not run. The message says why |
