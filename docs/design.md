# HexLuggage design

> This is the design the tool is built from. Parts marked ⚠ are not proven yet. Most of it is not built yet: see
> [Build steps](#build-steps). Propose a change in an issue or a pull request.

Started 2026-12-24 · Last changed 2026-12-30

## Summary

HexLuggage turns an installer into a self-contained folder. That folder holds a fixed PowerShell wrapper, the installer files and one settings file. BMC and Intune both start the wrapper with one command, and nothing is signed.

- **Wizard and command line:** C#, on the packager’s PC.
- **Wrapper:** Windows PowerShell 5.1, the same script in every package, started with the bypass switch.
- **Always silent.** Users are never prompted.
- **First release:** make a package, test it, publish it, roll it back, and prepare it for BMC and Intune.
- **Later, as plugins:** importing packages made with other tools, Intune upload, finding installer updates online, status reports and environment transfer.

This design and the answers below were approved on 2026-12-27. ⚠ The wrapper has only run on GitHub’s Windows test machines. Nothing has run in BMC or Intune yet.

### Scope

**Goal:** a packager turns an installer into a tested package that BMC and Intune can both deploy, without editing a file.

**Out of scope for the first release:** Intune upload, importing existing packages, finding installer updates online, status reports, environment transfer and signing.

**Worth building?**

- **If we do nothing:** packages keep being made from templates, with the same facts typed in several places.
- **Smallest change that helps:** the fixed wrapper with one app, which is build step 1.

## Decided on 2026-12-27

| Subject | Decision |
| --- | --- |
| Names | Modules start with `Packaging`, as in `Packaging.Logging.psm1`. The wrapper is `Invoke-Package.ps1`. |
| New builds | They wait in `Generated` until tested, and reach `Current` only when the packager presses Publish. |
| Package names | Publisher, dot, product, like `Google.Chrome`, in the Packages folder, on the device and in the logs. |
| BMC extras | There is no publication index file and no script that marks packages Deployed. A packager marks a package Deployed in the catalog view. |
| Packages published as is | Left out. Every package uses the wrapper. |
| New exit codes | 70025 when the installer reports success but the app is not there, and 1 when `Detect` does not find the app. |
| Secrets exception | Owned by the packaging team and reviewed by 2027-06-27, six months after approval. |

## How it fits together

The package folder is the one thing every delivery system uses. BMC publishes its contents under the folder’s own name, and Intune’s file is made from the same contents.

```mermaid
flowchart TD
    input["Installer file or folder<br>MSI, EXE, scripts, transforms, patches"] --> describe
    subgraph tool["HexLuggage wizard or command line (C#)"]
        direction LR
        describe["Step 1: Describe<br>Read metadata, choose steps and detection"] --> build["Step 2: Build and test<br>Copy files, write settings, hash everything, try it"]
        build --> publish["Step 3: Publish<br>Archive the old version, put the new one live"]
    end
    publish --> package["Package folder<br>Wrapper script, settings file, installer files, hook scripts"]
    package --> bmc["BMC<br>Publishes the folder and rules"]
    package --> intune["Intune<br>.intunewin and settings .json"]
    package --> later["Later plugins<br>Other delivery systems"]
    bmc --> pc["User PC<br>The wrapper runs the steps, checks the app, logs and returns one code"]
    intune --> pc
    later --> pc
```

### Catalog folders

⚠️ **DON’T RUN** · example layout

```
<wizard folder>\                 the wizard, command line, wrapper, modules and plugins

<any location>\Packages\
  Intake\                         installers not processed yet
  Generated\<Type>\<Folder>\      a package being made, changed or tested
    Definition.json                the packager's choices while working
    Build\<Folder>\               the new build
  Built\<Type>\<Folder>\
    Definition.json                the saved choices, for updating and rebuilding
    Record.json                    versions, statuses, hashes, who and when
    Current\<Folder>\             the live package: BMC and Intune use this
    Current\<Folder>_bmc\         files only BMC needs, such as operational rules
    Current\<Folder>_intune\      .intunewin and settings .json
    Archive\<version>-b<build>\   a copy of the current and every past version
```

Changed on 2026-12-29: the wizard and the packages are fully separate, and the subfolders are Intake, Generated and Built. For Chrome, the live package is `Packages\Built\Applications\Google.Chrome\Current\Google.Chrome`. `Definition.json` and `Record.json` hold what the tool needs to rebuild and roll back.

1. **Intake:** put new installers here, loose or in a folder of their own. The wizard lists what is waiting.
2. **Generated:** the wizard copies the installer here, builds the package and tests it. BMC never reads this folder.
3. **Built:** pressing Publish moves the finished package here, under its type and name.

The wizard never deletes from Intake by itself. After Publish, it offers to clear the installer that was used.

Give the tool a Packages folder of its own. Don’t point it at a catalog that another tool manages.

There are six types: Applications, Dependencies, Tools, Configurations, Fixes and Provisioning.

Archive holds a copy of the live version as well as the past ones. If something in Current is damaged or deleted, the wizard can put it back. The cost is disk space: the live version is stored twice.

`<Folder>` is one name used everywhere for a package: Packages folder, device, log folder and package ID. It is the publisher and product joined by a dot, like `Google.Chrome`. The wizard refuses spaces, versions and underscores, because `_bmc` and `_intune` mark the builder’s folders.

On a device, BMC places the package in `C:\Install\<Type>\<Folder>\`. Only administrators and SYSTEM may write there, because the wrapper runs as SYSTEM. Intune uses its own temporary folder, so the wrapper finds its files relative to itself.

### No fixed paths

The Packages folder can be on any drive or share, and the wizard can run from anywhere. Moving either one breaks nothing inside it.

- **Finding the Packages folder:** each person chooses it once, and can change it under Settings, Packages folder. This is the only full path the tool saves. It sits in that person’s own settings, never in a package. The command line can use another folder for one run.
- **Saved paths:** every path in `Definition.json`, `Record.json`, `Package.json` and the Intune `.json` is relative. Two packagers with different drive letters can open the same package.
- **Chosen files:** an installer picked from somewhere else is copied into `Generated`, so nothing points outside the Packages folder.
- **On the device:** the wrapper finds its files from its own location. Windows locations use variables such as `%ProgramFiles%`. The install and log folders are settings that default to a `C:\Install` layout, using the Windows system drive instead of a typed `C:`.

### Changing the Packages folder

- **First start:** the wizard asks where the folder is, or creates `Packages` with its three subfolders in a location you pick.
- **Changing it later only points the wizard somewhere else.** It never moves or copies packages. BMC and other packagers would still use the old location, so a move is a separate, planned job.
- **Before it switches,** it checks that the folder can be reached, that you can write to it, that it has the three subfolders and that its path isn’t too long. If a check fails, the old choice stays.
- **Unsaved work:** the item is unavailable while a package is being built or edited.
- **Different wizard versions:** since packagers may run different versions, the Packages folder records the oldest wizard version that may change it. An older wizard can only read it, and says why.

### Long paths

Many Windows programs still stop at [260 characters for a full path](https://learn.microsoft.com/en-us/windows/win32/fileio/maximum-file-path-limitation). Robocopy [supports longer paths](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/robocopy), but it only solves the copying. BMC, the Intune packing tool or the installer may still fail to open the file afterwards. So the design keeps paths short and also copes with long ones.

- **Inside a package:** the wizard warns when a file’s path within the package passes 150 characters, and refuses to build past 180. Intune unpacks into a [folder under `C:\Windows\IMECache`](https://patchmypc.com/blog/how-the-ime-cleans-up-the-imecache-folder/) that uses about 60 characters, so 180 leaves about 20 spare.
- **In the Packages folder:** before publishing, the wizard also checks the full path in `Current`, because BMC and the Intune packing tool read it there. A short location for Packages leaves the most room.
- **Our own copying:** the C# tool copies, checks and archives files with long-path support built in. It does not need robocopy, so there is one way of copying and one set of errors.
- **When a path is too long:** the message names the file, its length and the limit, and suggests a shorter folder name.

⚠ The 150 and 180 limits are estimates. BMC may add its own folders while it copies, so the postponed BMC and Intune test records the longest path they really use. If a real installer cannot be shortened, we can add a step that carries its folder as one zip file and unpacks it on the device.

## The package

⚠️ **DON’T RUN** · example layout

```
Google.Chrome\
  Invoke-Package.ps1      the wrapper; identical in every package
  Package.json            what to do for this app
  README.md               commands, detection, logs and exit codes for support
  CHANGELOG.md            one line per change a user would notice, newest first
  Files\                  installers, transforms, patches, extra files
  Scripts\                hook and action scripts
  Modules\                the shared modules this package uses
```

The wizard writes the README and change notes from what the packager entered. The README lists only the exit codes that package can return, and names a support team, never a person.

### Modules

Every module is written fresh, with a generic name and one job. None of them knows about a specific app.

| Module | Does | Ships in |
| --- | --- | --- |
| `Packaging.Logging.psm1` | Writes the log | Every package |
| `Packaging.Process.psm1` | Runs a program or script with a time limit, as SYSTEM or the signed-in user | Every package |
| `Packaging.Detection.psm1` | Checks whether the app is there | Every package |
| `Packaging.Installer.psm1` | Installs, uninstalls and repairs MSI and EXE files, and removes old versions | Packages with an MSI or EXE |
| `Packaging.Firewall.psm1` | Adds and removes firewall rules | Only packages that use it |
| `Packaging.Shortcut.psm1` | Creates and removes desktop shortcuts | Only packages that use it |
| `Packaging.Secrets.psm1` | Reads hidden values | Only packages that use it |

The wrapper reads the settings, runs the steps in order and picks the exit code. The modules do the work. One more module, Packaging.Settings.psm1, checks Package.json and ships in every package.

Every app uses the same command. Only the action changes: `Install`, `Uninstall`, `Repair` or `Detect`.

⚠️ **DON’T RUN** · example command

```
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File Invoke-Package.ps1 -Action Install -Execute
```

Without `-Execute` the wrapper does a dry run: it checks everything, changes nothing and returns 70024. The generated BMC and Intune commands always include it. `Detect` never changes anything, so it does not need it.

The preview is the default on purpose, so nothing is installed by mistake. 70024 never goes on a BMC or Intune success list, because nothing was installed.

### Extra arguments at run time

Added on 2026-12-27. Built in step 2, only for Install. Most deployments need neither, because the package already holds its settings.

| Argument | Does | Example |
| --- | --- | --- |
| `-InstallPath` | Installs the app in another folder. The package knows how its installer takes a folder, so the argument is the same for every app | `-InstallPath "D:\Apps\Sample"` |
| `-InstallerArguments` | Passes extra arguments to the installer, on top of those set at build time | `-InstallerArguments "LANG=1033 DESKTOPICON=0"` |

- **Same setting twice:** for an MSI, the run-time value replaces the build-time value of the same property.
- **Main step only:** extra arguments never go to hook scripts, firewall rules or other steps.
- **Always silent:** arguments that would show windows, change the action, move the log or force a restart are refused with 70003. So is `-InstallPath` when the package does not support it. For an EXE of an unknown type, the wrapper can’t recognize every such argument.
- **Detection:** a file rule with a fixed path would miss an app installed elsewhere. The wizard therefore allows `-InstallPath` only when detection uses the registry or the MSI product code.
- **Logged:** the log records which run-time arguments were used. 🛑 Never pass a password or key this way, because other programs on the PC can read a command line.

### Settings file

This example is shortened. No code is generated per app, so two packages differ only in this file and their contents.

⚠️ **DON’T RUN** · example `Package.json`

```
{
  "schemaVersion": 1,
  "packageId": "Google.Chrome",
  "actions": ["Install", "Uninstall"],
  "detection": { "file": "%ProgramFiles%\\Google\\Chrome\\Application\\chrome.exe" },
  "steps": [
    { "kind": "Msi", "when": "Main", "actions": ["Install", "Uninstall"],
      "file": "googlechromestandaloneenterprise64.msi", "timeoutMinutes": 60 },
    { "kind": "Script", "when": "After", "actions": ["Install"],
      "file": "Remove-DesktopShortcut.ps1", "timeoutMinutes": 5 }
  ],
  "files": { "Files\\googlechromestandaloneenterprise64.msi": "<SHA-256 hash>" }
}
```

### Kinds of step

| Kind | Does |
| --- | --- |
| MSI | Installs, uninstalls or repairs, with transforms, patches and properties |
| EXE | Runs with silent arguments and a list of success codes. Uninstall needs only a name pattern to search for; a fixed path or a bundled uninstaller also works |
| Script | Runs a hook or a packager’s own install script |
| Firewall | Adds or removes the package’s firewall rules |
| Shortcut | Creates or removes a desktop shortcut |
| Remove old versions | Uninstalls earlier versions, only where a silent uninstall is certain |

Every step says when it runs (before, main or after), for which actions, for how long, and whether it still runs if the main step failed. A step can run as SYSTEM or as the signed-in user.

### Uninstall by search

Added on 2026-12-27. Built in step 2. For an EXE, the packager only has to set a pattern (a regular expression) for the app’s name. The wrapper finds the app on the PC and works out the silent uninstall.

⚠️ **DON’T RUN** · example uninstall setting in `Package.json`

```json
"uninstall": { "namePattern": "^Sample App \\d+(\\.\\d+)*$" }
```

1. **Search:** the wrapper compares the pattern with the names in Windows’ list of installed apps, 64-bit and 32-bit. A step that runs as the signed-in user also searches that user’s list. Upper and lower case count as the same.
2. **Choose the method:** the first of these that the app offers.
   1. An MSI: its product code with /qn /norestart.
   2. Inno Setup or a WiX bundle: its registered uninstaller with the known silent arguments. This goes before the app’s own quiet command, which can leave out the argument that prevents a restart.
   3. Its own quiet uninstall command, then for NSIS its registered uninstaller with the silent argument.
   4. Its registered uninstaller with silent arguments the packager entered.
3. **Run and check:** it runs with a time limit, then the wrapper searches again and runs detection. Some uninstallers end before their work is done, so the check waits for the app to go.

| Case | What the wrapper does |
| --- | --- |
| Nothing matches | Success if detection also finds no app. Otherwise 70025, because the pattern missed an app that is there |
| More than one app matches | Remove nothing, return 70026 and log every match. The packager can turn on “remove every match”, for example to clear several old versions |
| No known silent uninstall | Run nothing, return 70026 and log the uninstall command the app registered, so the packager can add the arguments |

- **Optional limits:** publisher and highest version narrow a pattern that matches too much.
- **In the wizard:** it suggests a pattern from the app’s name with the version left open, and shows what the pattern matches on the test PC. It refuses an empty pattern or one that matches every app.
- **Same search elsewhere:** the “Remove old versions” step uses it too.

Stopping on several matches, with the new code 70026, was approved on 2026-12-27.

### Run order

1. Switch to 64-bit PowerShell if needed, check the command and load the modules.
2. Read `Package.json` and start the log, so every later refusal is logged.
3. Refuse actions the package does not allow, and check administrator rights. A dry run works without them.
4. Take the lock, so one package never runs twice at once.
5. Check the hash of every listed file. A dry run then logs what each step would do, and stops.
6. Run the before steps, then the main step. Check each program against its own success codes.
7. Run detection to confirm the app is really installed or gone. Uninstalling an app that is already gone counts as success.
8. Run the after steps.
9. Remove secret files marked for removal, even if an earlier step failed. Then work out one exit code, log it and release the lock.

### Logs

Each install or uninstall writes one new log in `C:\Install\Logs\<Folder>\`, named like `Google.Chrome-HL-Install-20261225_140500.log`. A parameter can change the log root. The installer’s own log sits beside it, with `-msi` added to the name. `Detect` writes no log file, because BMC may run it on a schedule.

- **Start:** wrapper version, computer, account, PowerShell version and options.
- **Every change:** what, where, and before and after. A dry run writes “would” lines instead.
- **End:** result, exit code, duration, and how many steps were done, failed and skipped, with failed steps named.
- **Never logged:** passwords, keys or personal data.

A missing logging module stops the run with 70010. Packages run once, so the wrapper does not delete old logs. It changes nothing inside the package folder, except removing secret files marked for removal.

### Exit codes

These numbers don’t change. 70004, 70008 and 60000 to 68999, which PSADT uses, are never used.

| Code | Meaning |
| --- | --- |
| 0, 1707 | Success |
| 1 | Detect only: the app is not installed |
| 1641, 3010 | Success, restart started or needed |
| 1618, 70007, 70022 | Try again later: another install, another run, or no signed-in user |
| 70001, 70003, 70010, 70014 | Bad settings file, bad command, missing or changed file, action not allowed |
| 70005, 70006 | Not administrator, or 64-bit restart failed |
| 70020, 70021 | The app installed, but a firewall or other step failed |
| 70023 | Time limit passed |
| 70024 | Dry run finished |
| 70025 | The installer reported success, but detection disagrees |
| 70026 | Uninstall search found several apps, or no known silent uninstall; nothing was removed |
| 70099 | Unexpected error |

Other codes come straight from the installer. When several things go wrong, the order is:

1. A failed main step always decides the final code.
2. A restart code comes next, even if a firewall or hook step failed, so the restart still happens. BMC and Intune then show success, so the log ends with a warning that names the failed step.
3. A firewall failure (70020) comes before any other failed step (70021).

## The wizard

The wizard fills in what it can from the installer and shows where each value came from. Everything it does is also available on the command line.

1. **Source:** choose a file or folder. The wizard looks for the real package inside or beside it, then reads the kind of installer, name, version, publisher, architecture, signer, MSI product code, hash and icon.
2. **Details:** confirm the type, folder name, package ID and version.
3. **Install, uninstall, repair:** arguments, and signed-in user or SYSTEM. Transforms and patches sit on optional tabs.
4. **Steps:** firewall rules, shortcuts, hook scripts and extra files, in the order they run.
5. **Detection:** file, registry, MSI product code or script. Defined once and used by the wrapper and both builders.
6. **Review:** every setting on one page, defaults included, but never a password or key. Until the packager presses **Build**, only their draft is saved.
7. **Build and test:** build the folder in Generated, then test it on a test PC or in Windows Sandbox. The test shows the name and version the app really registers, which can differ from the installer’s.
8. **Publish:** shows the version going live and the one it replaces. Nothing changes in the live catalog until the packager presses **Publish**.
9. **Result:** Success, Warning, Error or Info, with what happened, what to do next, any code, and buttons to open the log, copy the details or start the BMC and Intune builder.

Closing the wizard never loses unsaved work.

### Finding the install and uninstall method

Added on 2026-12-27. The wizard recognizes the kind of installer from the file itself, then fills in the silent install, uninstall, log and install-folder arguments. The packager can change any of them.

| Installer | Install | Uninstall | Install folder |
| --- | --- | --- | --- |
| MSI | `/qn /norestart` | By product code or its MSI | A property that differs per MSI; the wizard suggests one from the MSI’s own tables |
| WiX bundle (EXE) | `/quiet /norestart` | The same file with `/uninstall /quiet /norestart` | Differs per bundle; the packager enters it |
| Inno Setup | `/SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART` | Its registered uninstaller, with the same silent arguments | `/DIR="…"` |
| NSIS | `/S` | Its registered uninstaller, with `/S` | `/D=…`, always last and without quotes |
| InstallShield | A suggestion only: `/s`, often with `/v"/qn"` or a recorded answer file | Taken from the test install | Differs per installer |
| Anything else | The packager enters it | Found by name pattern, with arguments entered if it has no quiet command | The packager enters it |

1. **Recognize:** each value is marked as recognized, suggested or missing. The wizard won’t build while the install method is missing.
2. **Prove:** the test on a test PC or in Windows Sandbox runs the silent install with a time limit, since a hidden prompt looks like a hang.
3. **Learn the uninstall:** after that install, the wizard reads the uninstall entry the app registered and prefers its quiet version. It then tests the uninstall too.
4. **Never guess on a real PC:** the wrapper uses the method stored in the package, or the uninstall search with its fixed order of known methods. If no silent uninstall is proven, the package does not offer Uninstall.

The silent install arguments for the first four match [the defaults in Microsoft’s winget](https://github.com/microsoft/winget-cli/blob/master/src/AppInstallerCommonCore/Manifest/ManifestCommon.cpp), except that an MSI uses `/qn`, which means the same as `/quiet`. Microsoft’s own package tool also recognizes MSI, WiX bundles, Inno Setup and NSIS, and treats every other EXE as unknown. ⚠ The uninstall and InstallShield entries come from general knowledge, and step 3 tests them on real installers.

### Finding the real package inside an installer

Added on 2026-12-27. Some installers only start another one. The wizard looks for that inner package and takes the name, version, publisher and product code from it, not from the outer file.

1. **Look beside it:** the wizard searches the chosen folder for MSI files, patches (`.msp`), transforms (`.mst`) and a `setup.ini`.
2. **Look inside it:** the wizard unpacks a copy of the EXE without running it, and repeats this for installers found inside, up to three levels deep.
3. **Watch it, only if nothing was found:** with the packager’s approval, it runs the installer in Windows Sandbox or on a test PC and records which MSI it starts. Never on the packager’s own PC.
4. **Confirm:** the Source page shows the outer file and everything found under it, and marks the likely real package. The packager confirms or picks another. The package record keeps both versions.

**Adobe Acrobat:** Adobe’s `setup.ini` names the MSI on its `msi=` line and an update on its `PATCH=` line ([Adobe’s guide](https://www.adobe.com/devnet-docs/acrobatetk/tools/DesktopDeployment/bootstrapper.html)). When there is a patch, the real version is the patch’s, not the MSI’s. Windows can read it from the patch file: it lists an updated version [when the patch changes the version](https://learn.microsoft.com/en-us/windows/win32/msi/extracting-patch-information-as-xml).

| What the wizard finds | It suggests running |
| --- | --- |
| One MSI, with or without a patch or transform | The MSI directly, with its patch and transform |
| Several packages, or parts that must be installed first | The outer installer, with its silent arguments |
| Nothing inside | The outer installer |

- **Uninstall and detection** use the inner MSI’s product code when there is one.
- **Final check:** the test install shows the name and version the app really registers. If they differ from what the wizard read, it warns and suggests the registered ones.
- ⚠ Some EXE files can’t be unpacked, and some makers don’t support running the inner MSI on its own. The packager can always switch to the outer installer.
- Which unpacking tool we ship, and whether its license allows it, is decided in step 3.

### Choosing what to use the inner MSI for

Added on 2026-12-27. When an EXE holds or starts an MSI, the Source page shows a symbol with the words **Contains an MSI** next to the file. An **Inner MSI** tab then appears on the install page, with one checkbox per use:

| Use the MSI for | At first |
| --- | --- |
| Name, version and publisher | On |
| Detection by product code | On |
| Uninstall: find the app in Windows’ list of installed apps by product code, or by the MSI’s product name | On |
| Extra arguments: offer the MSI’s properties under **Find arguments** | On |
| Install: run the MSI instead of the EXE | On for a single MSI, off when the EXE holds several packages or parts that must go first |

- Any mix works. To use the MSI only for the uninstall lookup, leave that box on and turn the others off. The EXE then does the install, and the name and version come from the EXE.
- When a box is off, its fields go back to what the EXE offers, and the packager can type over them.
- The tab works with nothing changed, and the review page lists every choice.
- With several inner MSIs, the tab lists them, and the packager marks the main one.

### Finding the available arguments

Added on 2026-12-27. A **Find arguments** button on the install page lists what the installer accepts. Each argument shows where it came from, and the packager picks the ones to use.

| Source | Finds | Runs the installer? | How sure |
| --- | --- | --- | --- |
| Known installer type | The standard arguments for MSI, WiX bundle, Inno Setup and NSIS | No | High |
| The MSI itself | Its public properties, features and default values | No | High that they exist; their meaning may need the maker’s documentation |
| Text inside the EXE | Words that look like arguments, such as `/silent` | No | Low, shown as possible |
| The installer’s own help | The text or window shown for `/?`, `/help` or `-h` | ⚠ Yes | Good, when it answers |

- ⚠ **Asking for help can start an install,** because an installer may ignore an argument it doesn’t know. The wizard therefore does this only in Windows Sandbox or on a test PC, only when the packager presses the button, and with a time limit.
- **Nothing found** is shown as “none found”, never as “none exist”. The packager can always type arguments.
- An argument from the last two rows counts as proven only after the test install.

### BMC and Intune builder

This is a separate tool inside the wizard. It works from a package already in `Current` and never changes that package.

1. **Choose:** pick a package, then BMC, Intune or both.
2. **Details:** fill in what that system needs, such as Intune store details. The answers are kept for the next version.
3. **Review:** see every file it will create or replace.
4. **Build:** it writes `Current\<Folder>_bmc`, `Current\<Folder>_intune` or both, adds a copy to that version’s Archive folder, and records which package version they were made from.

When a new version is published, the old BMC and Intune files move to the archive with the old package. The builder then has to run again, so files from an old version never sit beside a new package.

### How it looks and behaves

Every window follows the same rules for layout, themes, messages and codes.

- **Before the first page:** it checks that it can reach the Packages folder and has the rights it needs.
- **Entries:** Next always works. Problems show under their field with how to fix them, and Back keeps every entry. Errors block, warnings inform.
- **Long work:** it runs in the background with a progress bar and the current item. Stop finishes that item, then says what was and wasn’t done.
- **Codes:** a failed installer or package shows its own code unchanged, after a plain explanation. The log records the same code. The wizard never invents a code.
- **Themes:** System, Light and Dark, and Windows high contrast overrides them. Everything works by keyboard.

### Catalog view

The catalog view is a table of every package. Each row shows the name, type, version, status, who published and approved it and when, whether its BMC and Intune files are ready, and what it depends on. Statuses use an icon and a word. Tick several rows to act on all of them. Rollback happens here too, after a confirmation that names the package and both versions. The view says so when it is empty, loading or can’t reach the catalog.

### Main window and menus

Added on 2026-12-29. The main window is the catalog view with a menu bar. Making or changing a package opens the wizard steps in the same window.

| Menu | Items |
| --- | --- |
| **File** | New package… (Ctrl+N), Open package… (Ctrl+O), Save (Ctrl+S) · Import definition…, Export definition… · Add installers to Intake…, Open Packages folder · Recent packages · Exit |
| **Edit** | Undo, Redo · Cut, Copy, Paste, Select all · Find package (Ctrl+F) |
| **View** | Intake, Generated, Built · Filter by type, Filter by status, Show past versions · Refresh (F5) |
| **Package** | Edit, Update with a new installer…, Rebuild · Test…, Publish…, Build BMC and Intune files… · Change status, Roll back… · Notes…, Open folder, Copy commands |
| **Tools** | Inspect an installer…, Find arguments… · Find newer installers in Intake…, Check packages for damage, Rebuild several… · Secret files… · Activity log |
| **Settings** | Packages folder…, Organization defaults…, Theme, Options |
| **Plugins** | One item per plugin · Manage plugins |
| **Help** | Help (F1), Exit codes, Messages and fixes, Open log folder · About |

A dot marks a line between groups, and … means the item asks for something before it acts.

- **Based on:** [Microsoft’s menu guide](https://learn.microsoft.com/en-us/windows/win32/uxguide/cmd-menus) for File, Edit, View, Tools and the shortcuts, and [Notepad++](https://npp-user-manual.org/docs/user-interface) for Settings and Plugins as their own menus. Package is ours, because Microsoft advises menus named after the task. It also advises ten menus at most.
- **Left out:** Encoding, Language and Macro are for text editors. Search is one item, so it sits under Edit. Repeating work is covered by Rebuild several and the command line.
- **Behavior:** an item that can’t be used right now stays visible but unavailable, so menus don’t jump around. Everything in Package is also on the right-click menu of the list. Every item works by keyboard.
- **Copy commands** copies the install, uninstall and detect commands for BMC or Intune.
- **Inspect an installer** shows what is inside a file without making a package.
- **Nothing deletes a package.** Setting it to Legacy retires it.

### Features for updating and delivery

Added on 2026-12-29. None of this is built yet.

| Feature | How it works | Step |
| --- | --- | --- |
| Newer installers | Each package remembers its installer’s file name with the version left open, such as `SampleApp.*.x64.msi`. The wizard lists newer matches in Intake with the current and new version, what will happen and why, and the packager ticks which packages to update. Folder installers are included, not skipped | 4 |
| Reasons to hold an update back | Another signer, architecture or installer type, an older version, a new major version, the same version in a different file, or a detection rule with a version typed in by hand. The packager can allow each one, except a signature that isn’t valid | 4 |
| Notes | One for the package and one for each archived version, so the reason for a rollback is recorded | 4 |
| Export and import a definition | Saves one package’s choices to a file and reads it back, without the installer | 4 |
| Where to get it | Download address, instructions and latest known version, saved with the package | 4 |
| BMC checksum | The wizard writes the request, reads the answer, and shows Current, Stale or Missing. See “BMC checksums” under Delivery | 5 |
| Organization defaults | Owner, categories, scope tags, minimum Windows version, featured and available uninstall, used when a package sets none. A package’s own list replaces the default list and is never added to it. Each field shows the value that will apply and where it comes from | 5 |
| Intune fields | Every Win32 app setting. See “Intune settings” under Delivery | 5 |
| Return codes | The full table is filled in and can be edited, with a button to restore it | 5 |
| Installation time | Intune’s time limit is worked out from the time limits of the steps | 5 |
| Folder installers | Choose a folder, then the file in it that starts the install | 6 |
| Several detection rules | File and registry rules can be combined, and all must be true | 6 |
| Needs attention | A filter in the catalog view: not approved yet, no detection, stale checksum, or a newer version is known | 6 |
| Searchable help | How-to pages, every message with its fix, exit codes and a glossary | 6 |

**Left out, and why:**

- **Several packaging modes or templates:** there is one wrapper, and the tool carries it.
- **Ticking shared modules:** the build adds the modules a package needs.
- **A separate package ID and folder name:** one name is used everywhere.
- **Showing decrypted secrets and exporting the key:** Secret files can encrypt a file and test that it opens, but never shows the content.
- **Deleting the package folder after deployment:** the wrapper removes only the secret files, so uninstall and repair still have the rest. See Secrets.
- **Status report:** a later plugin. Needs attention covers the packager’s part until then.

### The tool’s own exit codes and log

The wizard and command line return 0 when done, 1 when finished with problems and 2 when they could not run. The 70000 codes belong only to the package wrapper. The tool keeps its own log, separate from the package logs.

## Publishing and status

1. Check every hash of the tested build in Generated.
2. Lock the package record, so a second person or a script has to wait.
3. Copy the new version to Archive and check the copy.
4. Set the old live version aside, move the new one into Current, and check it again.
5. Update `Definition.json` and `Record.json`.
6. Remove the copy set aside. The old version, with its BMC and Intune files, is already in Archive.

If a move fails, because BMC has a file open for example, the previous version goes back to `Current`. Publishing the same version and build number with different files is refused.

### Updating and rebuilding a package

Added on 2026-12-27. Every saved package is a definition that can be opened, changed and built again. `Definition.json` in Built holds the saved choices. Update and Rebuild copy it to Generated, work on that copy, and put it back on Publish. The installer comes from the live package, or from the new file you pick. `Record.json` keeps the definition behind each published version, so an older one can be brought back.

The catalog view has two buttons for each package:

| Button | Use it when | What happens |
| --- | --- | --- |
| **Update** | There is a new installer | Pick the new file. The wizard reads its version, product code and hash again, and keeps every choice the packager made: arguments, steps, name pattern, checkboxes, and BMC and Intune answers. It shows old and new values side by side, and one button builds it |
| **Rebuild** | The installer is the same, but a setting or the wrapper changed | Builds again from the saved definition in one click |

- **Both build into Generated.** The live package changes only after the test, when the packager presses Publish.
- **It stops to ask** when something important differs: another kind of installer, another signer, no inner MSI where there was one, a saved argument that the new MSI no longer has, or a name pattern that no longer fits.
- **BMC and Intune files:** after Publish, one button makes them again from the saved answers.
- **Build number:** a rebuild keeps the app’s version and adds a build number, such as 1.2.3 build 2. Rollback can then return to build 1.
- **Already installed PCs:** a rebuild of the same version does not reinstall on PCs where detection already finds the app.
- **One editor at a time:** opening a definition reserves it, so two packagers can’t overwrite each other. Others can still read it.
- **Command line:** both work there too, so a script can rebuild several packages, for example after a wrapper fix.

| Status | Meaning | Next |
| --- | --- | --- |
| Published | Live, not yet approved | Validated, Legacy |
| Validated | A tester approved the live package | Deployed, Legacy, or back to Published |
| Deployed | In use on real PCs | Legacy, or back to Published |
| Legacy | Kept, no longer used | Published |

**Rollback** replaces the live version with a copy of an archived one, using the same checks. The restored version gets back its status and its own BMC and Intune files.

## Delivery

|  | BMC Client Management | Intune |
| --- | --- | --- |
| Reads | Contents of `Current\<Folder>`, published under the folder’s name without the rest of the path | The same contents, packed into an `.intunewin` file |
| We generate | One operational rule per allowed action, in `Current\<Folder>_bmc` | The `.intunewin` file and a settings `.json`, in `Current\<Folder>_intune` |
| Success codes | 0, 1641, 1707 and 3010 on the step that runs the wrapper. ⚠ Not yet tested in BMC | Full table, each code marked success, restart, retry or failed |
| Detection | The wrapper’s `Detect` action | Rules built from the same detection settings |
| Still by hand | Publishing the folder and importing the rules | Creating the app in Intune |

The Intune `.json` holds commands, return codes, requirements, detection, store details, assignments, supersedence and dependencies. It has a version number, so another tool or a later upload plugin can read it safely. Intune output is made only for packages you select.

### Install and uninstall commands in Intune

Added on 2026-12-30. Intune must never replace our commands with its own.

- **Why it happens:** when the setup file of an `.intunewin` is an MSI, Microsoft’s packing tool [reads details from the MSI](https://learn.microsoft.com/en-us/intune/intune-service/apps/apps-win32-prepare), and the Intune portal [fills in its own msiexec commands and product code](https://oliverkieselbach.com/2018/10/02/part-3-deep-dive-microsoft-intune-management-extension-win32-apps/) from them. Those commands would skip our wrapper. ⚠ Microsoft’s page doesn’t name the filled-in fields; the second source is an expert’s blog from 2018.
- **The builder always uses `Invoke-Package.ps1` as the setup file,** never the installer in `Files`. The packager can’t change this. With a setup file that isn’t an MSI, the portal has no MSI details to fill in.
- **The builder checks its own work:** it opens the finished `.intunewin` and fails the build if the setup file is anything else or MSI details are inside.
- **Ready to copy:** the result page shows our install and uninstall commands, each with a Copy button, and says to compare them in Intune before saving.
- **The upload plugin** sends our commands itself, then reads the app back from Intune and stops with an error if they differ. It does the same when it replaces the file of an existing app.
- ⚠ Not found in Microsoft’s documentation: whether the portal changes the commands when someone replaces the `.intunewin` of an existing app by hand. The postponed Intune test checks this. Until then, the result page says to check both commands after replacing a file, above all for an app that was first made from an MSI.

### BMC operational rules

Added on 2026-12-29. ⚠ The structure comes from a working rule, but nothing made by this tool has been imported yet.

The builder fills in one XML template for each allowed action and saves the result in Current\\\<Folder>\_bmc. Nobody edits the XML by hand.

| Part of the rule | What the builder fills in |
| --- | --- |
| Name | \[Install\] Google.Chrome, and the same for Uninstall, Repair and Detect |
| Notes | Package version, build number and the hash of Package.json, so a rule can be traced to its package |
| Step 1, Install Package | Package name (Google.Chrome.cst) and checksum. This step only puts the files on the PC, so it accepts 0 |
| Step 2, Run Program | The full wrapper command, and the success codes 0, 1641, 1707 and 3010. For Detect, only 0 |
| Package | Archive name, checksum, size, compressed size and number of files, all from the checksum file |

These import rules come from earlier tests with a similar rule:

- **BMC matches by name.** Importing a rule with the same name updates the existing one. The IDs in the file are only placeholders.
- **The checksum is required.** A blank one detaches the live package, so the builder refuses to make a rule without a current checksum.
- **When importing,** tick “update operational rule” only, never “update package”. The builder’s result page says this.

⚠ Still open: a rule that first checks whether the app is installed, and rules that install dependencies first. The template has neither, so step 5 needs an exported example of each.

### BMC checksums

BMC packs the published folder into a zip on its own server. The checksum is the MD5 of that zip, so it can’t be worked out before publishing. A script that can read BMC’s package folder looks it up. The wizard and the script exchange three JSON files in a shared folder:

| File | Written by | Holds |
| --- | --- | --- |
| BmcChecksumRequest.json | Wizard | The packages to look up, and when each was published |
| BmcPackageChecksums.json | Script | For each package: status, checksum, archive name, sizes, number of files, whether the zip was hashed to confirm it, and the publish time it belongs to |
| BmcChecksumWatcher.status.json | Script | When it last checked, how often it checks, and its last result |

1. The packager publishes the package, and BMC packs it.
2. The wizard adds it to the request.
3. The script finds the zip, confirms its hash and writes the answer.
4. The wizard reads the answer, and the builder makes the rules.

- **Current, Stale or Missing:** a checksum is current only when its publish time matches the live package. Otherwise the wizard asks again.
- **Script not running:** the wizard warns when the last check is older than three intervals, and shows the time. Without this, a request can wait for hours unnoticed.
- **The script:** step 5 adds it to the repository, because the tool can’t make BMC rules without one. The file folder is a setting.

### Intune settings

Added on 2026-12-29. The builder covers every Win32 app setting in [Microsoft’s guide](https://learn.microsoft.com/en-us/intune/app-management/deployment/add-win32), so nothing has to be finished by hand. ⚠ Microsoft changes this list, so it is checked again in step 5.

| Page in Intune | What the builder fills in |
| --- | --- |
| App information | Name, description, publisher, version, icon, categories, featured, links, developer, owner, notes |
| Program | Install and uninstall commands, time limit, available uninstall, System or User, restart behavior, return codes |
| Requirements | Architecture, minimum Windows version, disk space, memory, processors, processor speed, and extra file, registry or script rules |
| Detection | MSI, file and registry rules, or a script |
| Dependencies | Apps picked from the catalog, each installed automatically or not |
| Supersedence | Apps this one replaces, and whether to uninstall them first |
| Assignments | Required, available or uninstall, included or excluded groups, filters, start and deadline, notifications, restart grace period, delivery priority |
| Scope tags | Who may manage the app |

- **Requirement scripts:** pick the script, whether it runs as 32-bit or as the signed-in user, the type of its output, and the value to compare with. Intune reads the output only when the script ends with 0. The wizard can run the script on the test PC and show the output.
- **Where the script lives:** its source sits with the saved definition, and the builder puts a copy in Current\\\<Folder>\_intune. It is not part of the .intunewin file.
- **One setting is fixed:** Intune can also use an uploaded PowerShell script as the installer. The builder always uses the command line, because that starts the same wrapper as BMC.
- **Limits it checks:** 30 GB per app, 1,440 minutes to install, 100 apps in a dependency chain and 10 in a supersedence chain.

## Plugins

The BMC and Intune builders are the first two plugins, which proves the plugin system works. The others have a defined place but are not built yet.

| Plugin | Does | When |
| --- | --- | --- |
| BMC, Intune | Prepare delivery files | First release |
| Import from other tools | Reads existing package definitions and fills in as much of the wizard as it can | After the first release is tested |
| Intune upload | Signs in to Intune, creates or updates the app from the settings .json, and uploads the .intunewin file | After the pilot in step 7 |
| Installer updates | Finds newer installers on the internet. Finding them in Intake is part of the first release | Later |
| Status report, environment transfer | Shows managers the state of every package, and moves packages between environments | Later |

Each plugin is a folder with a description file and a C# library or PowerShell script. Because nothing is signed, the tool loads only plugins whose hash is on an approved list, from a folder only administrators can change.

### Intune upload plugin

It uses the Microsoft Graph API and is built once the rest of the design works.

- **Sign-in:** the packager signs in with their own work account. The plugin stores no password or client secret.
- **Permission:** `DeviceManagementApps.ReadWrite.All`, which an administrator of the Intune tenant has to approve once.
- **Before it uploads:** it shows what will be created or changed. A new app is created without assignments unless the packager ticks them, so nothing reaches a PC by surprise.
- **After it uploads:** it saves the app’s Intune ID in Record.json, so the next version updates the right app.
- ⚠ **Beta parts:** version, available uninstall, scope tags, dependencies and supersedence appear in Microsoft’s [beta reference](https://learn.microsoft.com/en-us/graph/api/resources/intune-apps-win32lobapp?view=graph-rest-beta) but not in the [stable one](https://learn.microsoft.com/en-us/graph/api/resources/intune-apps-win32lobapp?view=graph-rest-1.0). Microsoft can change beta without notice, so the plugin keeps those calls apart and reports any that fail.

## Secrets

The secret helper goes only into packages that use it. ⚠ It still hides values rather than protecting them, because the key travels in the same package. That breaks the rule that secrets never go in files, so an exception was approved on 2026-12-25 ([decision 0003](decisions/0003-hide-values-in-packages.md)). The packaging team owns the exception and reviews it by 2027-06-27. How secrets should reach devices needs a decision with your security team.

**Removing secret files after a run.** Added on 2026-12-29. A packager can mark a file, such as a credentials file, as “Remove from the PC after the run”. Files added through Secret files are marked by default.

- The wrapper removes only the marked files, at the end of every real run, whether the run worked or failed. A dry run or Detect removes nothing.
- It checks that each file is gone and logs its name, never its content. A file it can’t remove counts as a failed step (70021), and the log names it.
- An action that needs a removed file stops with 70010 until the package is delivered again. An action that doesn’t need it still works. The review page warns when Uninstall or Repair needs a marked file.
- ⚠ It can’t reach copies kept elsewhere: in the Packages folder, on the BMC server, in BMC’s or Intune’s own cache, or wherever the installer put the value. If the PC loses power during the run, the file stays until the next run.

## Code rules

- **Wrapper:** Windows PowerShell 5.1 only, small named functions, plain ASCII, with Pester 5 tests and no unexplained PSScriptAnalyzer warnings.
- **Wizard:** C#. Everything it does is also available on the command line.
- **Paths:** no drive letter or server name in code or saved files. An automated test searches for them and fails the build if it finds one.
- **Decisions:** the language split, no signing and the secrets exception each get a short record in `docs/decisions/`. The secrets record names the packaging team as owner and 2027-06-27 as the review date.
- **Open items:** questions still unanswered when a build step ends go in one log in the repository, docs/open-items.md, each with its evidence and owner.

## Open to anyone

The aim is that anyone can use this tool.

- **Generic:** no company, person, server or account names in the design, code, samples, tests or commit messages. Examples use well-known apps or made-up names. Every commit is checked for them.
- **Settings, not assumptions:** anything specific to one organization, such as the install and log folders or Intune defaults, is a setting with a sensible default.
- **Documents in the repository:** what the tool does and how to start, the design, how to make a package, how to write a plugin, exit codes, and a decision record for each important choice. Each build step adds the documents for what it built.

## Build steps

The riskiest part comes first. Each step must pass its check before the next begins, with one exception. On 2026-12-30 the BMC and Intune test of step 1 was postponed. It is still open, not passed. Until then, the start folder, exit code handling, path length limits and running as SYSTEM are unproven in both tools. The packages and the wizard are tested on a Windows virtual machine for now.

| # | Step | Passes when | Risk and way back |
| --- | --- | --- | --- |
| 1 | A small wrapper with Chrome on test PCs | ⚠ Postponed on 2026-12-30: BMC and Intune each install Chrome, show 0 and 3010 as success, and show 70024 as not installed; the longest path each one uses is recorded | ⚠ Test PCs only, since 3010 may restart them; uninstall Chrome |
| 2 | Full wrapper and modules: all step kinds, logging, detection, uninstall, repair, extra arguments at run time and removal of secret files | Automated tests pass; an install folder with a space in its name and an extra argument both reach a real MSI and a real EXE; a real EXE app is removed with only a name pattern, and two matching apps are both left alone; a hung MSI and a hung EXE both end safely, and Windows Installer is free again; the log names a step we made fail; a marked secret file is gone after a run that works and one that fails, and uninstall still works | Test PCs only |
| 3 | C# core and command line: read metadata, recognize the installer, build, check | It opens on a packager’s PC; one real MSI, WiX bundle, Inno Setup and NSIS installer are each recognized, and install and uninstall silently with no arguments typed; an Acrobat folder with a patch shows the patch’s version, and an MSI inside an EXE is found; an MSI’s properties are listed; one command turns the Chrome MSI into a package, README included, that passes step 1’s test; it still works after the Packages folder and the wizard are each moved to another drive; a test file past 260 characters copies correctly | None |
| 4 | Publishing, record, rollback, update and rebuild | A failure forced at each stage leaves a complete live version; a saved package is updated with a newer installer in one command and keeps its choices; a newer installer in Intake is found, and one from another signer is held back; a rebuild gets the next build number | Test Packages folder only |
| 5 | BMC and Intune builders | The same package deploys through both from generated files; a generated BMC rule imports and updates the existing rule without detaching its package; no rule is made with a stale or missing checksum; publishing a new version archives the old files and marks the BMC checksum as stale; an app with a requirement script installs only on the test PC that meets it | Test groups only |
| 6 | Wizard | Acrobat with a transform is packaged and published without editing a file; an unknown EXE’s help is read in Windows Sandbox and never on the packager’s PC; every page works by keyboard, in light, dark and high contrast, at 100% and 150% scaling; every menu item works or is shown as unavailable | None |
| 7 | Pilot with 5 real apps beside the packages already in use | All 5 install, detect and uninstall on pilot PCs | ⚠ Changes real PCs; go back to the current package |

## Risks

- **Bypass has a limit.** It [does not override an execution policy set by Group Policy](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.core/about/about_execution_policies?view=powershell-7.6). Step 1 checks this.
- **Packagers’ PCs may block an unsigned program.** The bypass switch covers scripts only. Step 3 gives a packager a C# build to try before any wizard pages are made. If it is blocked, the wizard must be signed or written in PowerShell.
- **App Control would restrict the wrapper.** If it is enforced, unsigned scripts run in a [limited mode](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/design/script-enforcement) and the wrapper would fail.
- **Hashes do not stop tampering.** They catch damaged or incomplete copies. Someone who can edit a package folder can edit its hashes too, so write access to the catalog must stay limited.
- **Stopping a hung MSI can leave a half-finished install.** Windows Installer works in a separate service. Step 2 tests this before the behavior is fixed.
- **Two packaging tools side by side.** Each app should be managed by only one of them.
