# HexLuggage design

> This is the design the tool is built from. Parts marked ⚠ are not proven yet. Most of steps 1 to 6 is built: see
> [Build steps](#build-steps). Propose a change in an issue or a pull request.

Started 2026-12-24 · Last changed 2027-01-02

## Summary

HexLuggage turns an installer into a self-contained folder. That folder holds a fixed PowerShell wrapper, the installer files and one settings file. BMC and Intune both start the wrapper with one command, and nothing is signed.

- **Wizard and command line:** C# on .NET Framework 4.8, on the packager’s PC. Decided on 2026-12-30, after an unsigned test app opened on a work PC.
- **Wrapper:** Windows PowerShell 5.1, the same script in every package, started with the bypass switch.
- **Always silent.** Users are never prompted.
- **First release:** make a package, test it, publish it, roll it back, and prepare it for BMC and Intune.
- **Later, as plugins:** importing packages made with other tools, Intune upload, finding installer updates online, status reports and environment transfer.

This design and the answers below were approved on 2026-12-27. ⚠ Installing, detecting and removing Chrome and Notepad++ as SYSTEM passed on one real PC on 2026-12-30. Everything else ran on Windows virtual machines. Nothing has run in BMC or Intune yet.

### Scope

**Goal:** a packager (the person who makes packages with the wizard) turns an installer into a tested package that BMC and Intune can both deploy, without editing a file.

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
| Packages published as is | Left out at first. Changed on 2026-12-30: a package can leave out the wrapper, see “Tools, and packages without the wrapper”. |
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
    Record.json                    versions, statuses, hashes, who and when
    Current\<Folder>\             the live package: BMC and Intune use this
    Current\<Folder>_bmc\         files only BMC needs, such as operational rules
    Current\<Folder>_intune\      .intunewin and settings .json
    Archive\<version>-b<build>\   a copy of the current and every past version, each with its Definition.json
```

Changed on 2026-12-29: the wizard and the packages are fully separate, and the subfolders are Intake, Generated and Built. For Chrome, the live package is `Packages\Built\Applications\Google.Chrome\Current\Google.Chrome`. `Definition.json` and `Record.json` hold what the tool needs to rebuild and roll back.

1. **Intake:** put new installers here, loose or in a folder of their own. The wizard lists what is waiting.
2. **Generated:** the wizard copies the installer here, builds the package and tests it. BMC never reads this folder.
3. **Built:** pressing Publish moves the finished package here, under its type and name.

The wizard never deletes from Intake by itself. After Publish, it offers to clear the installer that was used.

**Installers into Intake** (2026-12-31). File > Add to Intake copies an installer or a whole folder to a new folder in Intake. The packager names it, and a name that is there already is refused. Tools > Find newer installers in a folder looks in a folder the packager chooses, such as the downloads, and in the folders directly in it, for files named like the installers of existing packages. The ticked ones are copied to Intake. The older installers of those packages move to `Packages\Intake Replaced`, one folder for each swap with a `Swap.json` that says where everything was. Then the checklist opens with these packages ticked. Tools > Put older installers back undoes a swap, also days later. The originals always stay where they are, nothing goes online, and the tool never empties Intake Replaced. The command line has the same: `packager intake add`, `find` and `back`.

Give the tool a Packages folder of its own. Don’t point it at a catalog that another tool manages.

The six types stay the same: Applications, Dependencies, Tools, Configurations, Fixes and Provisioning.

Archive holds a copy of the live version as well as the past ones. If something in Current is damaged or deleted, the wizard can put it back. The cost is disk space: the live version is stored twice.

`<Folder>` is one name used everywhere for a package: Packages folder, device, log folder and package ID. It is the publisher and product joined by a dot, like `Google.Chrome`. The wizard refuses spaces, versions and underscores, because `_bmc` and `_intune` mark the builder’s folders.

On a device, BMC places the package in `C:\Install\<Type>\<Folder>\`. Only administrators and SYSTEM should be able to write there, because the wrapper runs as SYSTEM. Windows doesn’t see to that by itself: [who may change a package](#who-may-change-a-package). Intune uses its own temporary folder, so the wrapper finds its files relative to itself.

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
| `Packaging.Rights.psm1` | Finds who can change the package, and makes folders that only administrators can change | Every package |
| `Packaging.Logging.psm1` | Writes the log | Every package |
| `Packaging.Process.psm1` | Runs a program or script with a time limit, as SYSTEM or the signed-in user. Tries again when a file is in use for a moment | Every package |
| `Packaging.Detection.psm1` | Checks whether the app is there | Every package |
| `Packaging.Installer.psm1` | Installs, uninstalls and repairs MSI and EXE files, and removes old versions | Packages with an MSI or EXE |
| `Packaging.Leftover.psm1` | Finds what an earlier version of the package added and this one doesn’t have | Every package |
| `Packaging.Ready.psm1` | Checks whether the app is open, somebody is busy, the disk has room and Windows waits for a restart | Only packages that use it |
| `Packaging.Presentation.psm1` | Sees whether the user presents, with a small program that runs in the user’s session ([why](decisions/0015-small-program-sees-a-presentation.md)) | Only packages that use it |
| `Packaging.Copy.psm1` | Copies a program that has no installer, lists it in Windows and removes it | Only packages that use it |
| `Packaging.UserApp.psm1` | Finds apps that are there for one user only, and removes them at that user’s next sign-in | Only packages that use it |
| `Packaging.UserSetting.psm1` | Gives every user a value in the registry, such as an accepted license | Only packages that use it |
| `Packaging.Updater.psm1` | Turns off the app’s own updater, and takes back only its own values | Only packages that use it |
| `Packaging.Firewall.psm1` | Adds and removes firewall rules, also those of an earlier version | Every package |
| `Packaging.Shortcut.psm1` | Creates and removes desktop shortcuts | Only packages that use it |
| `Packaging.Secrets.psm1` | Reads hidden values | Only packages that use it |

The wrapper reads the settings, runs the steps in order and picks the exit code. The modules do the work. One more module, Packaging.Settings.psm1, checks Package.json and ships in every package.

Every app uses the same command. Only the action changes: `Install`, `Uninstall`, `Repair` or `Detect`.

⚠️ **DON’T RUN** · example command

```
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File Invoke-Package.ps1 -Action Install -Execute
```

Without `-Execute` the wrapper does a dry run: it checks everything, changes nothing and returns 70024. The generated BMC and Intune commands always include it. `Detect` never changes anything, so it does not need it.

So the wrapper previews by default, while other PowerShell scripts act by default. 70024 never goes on a BMC or Intune success list, because nothing was installed.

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

### Desktop shortcut

Added on 2026-12-30, changed on 2026-12-31. A package can create a desktop shortcut in one of two ways:

- **Always:** the wizard’s **Desktop shortcut** checkbox, or one option on the command line.
- **On request:** the package holds the shortcut, but only creates it when Install is started with `-DesktopShortcut`. One package then serves PCs with and without it.

Uninstall removes the shortcut in both cases, without the argument.

- **Found after the install.** By default the wrapper looks for the program on the PC, so it doesn’t matter which folder the app went to. It uses the app’s Start menu or desktop shortcut first, then Windows’ list of installed apps. If it can’t tell which program is meant, it returns 70021 and the log shows what it found. The packager can also enter the program. The argument returns 70003 when the package holds no shortcut.
- **On each user’s own desktop.** Users can then delete it without administrator rights, and it stays away after an update or repair. The signed-in user gets it at once, other users at their next sign-in. The packager can choose the public desktop instead.
- ⚠ **Security software may flag it.** Windows’ Active Setup creates the shortcut for each user, and harmful programs use Active Setup too. Try it on one managed PC first. The reasons and limits are in decision 0007 in the repository.
- **One command per app in Intune.** Offering both ways there takes two Intune apps from the same package.
- **The installer’s own shortcut.** Many installers put one on the public desktop. The package can remove it, so nobody ends up with two.
- **Not together with** `-InstallPath`**:** this only applies when the packager entered the program, because the shortcut would point to the usual folder. A program that is found after the install works with a custom folder.

The packager also chooses the shortcut’s name and where it goes. The wrapper, the command line and the alpha wizard do all of this.

### Templates

Built on 2027-01-01. A template is a saved set of choices for new packages, in `Packages\Templates\<Name>`: `Template.json` and the team’s own scripts. A package takes a copy, and its Definition.json keeps only the template’s name, so a list can find it. `TemplatePart` in the code says what a template can hold; anything else, such as names, files, detection, firewall rules and secrets, can’t get in. Answers for Intune and BMC wait in Definition.json and are saved with the first publish, unless the package has answers already. The template Standard is part of the code, so it is there without any file, and a team can save its own one under that name. The wizard starts new packages with the one in `newPackageTemplate` of Packages.json. The command line uses a template only when asked.

### Virus scan

Built on 2027-01-01. Defender’s command needs no administrator rights, although Microsoft’s page asks for them: tested on Windows 11, also with real-time protection off. `VirusScanner` runs `MpCmdRun.exe -Scan -ScanType 3 -File <folder> -DisableRemediation` on the finished package, just before it replaces the earlier build. So it sees exactly the files that go out, for every way to build. A threat’s name in Defender’s text counts, whatever the code and the language, because Defender uses code 2 for a threat and for an error. An error has a number such as 0x80070002, in every language. So code 2 without a name and without a number also stops the build. Only code 0 without such a number is clean. Anything else means not scanned: the package is made with a warning, and the packager decides before publishing. Windows’ own check for downloads is no second way, because it called the test file clean while real-time protection was off. Defender works as SYSTEM, which may not reach a share or a user’s own drive letter, so files there are scanned as a copy in the Temp folder. Definition.json keeps the date, the version and whether nothing was found.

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
| Copy | Copies a program that has no installer to a folder in Program Files, lists it in Windows and removes it again |
| Script | Runs a hook or a packager’s own install script. Environment variables tell it the action, the files, the version and the signed-in user |
| Firewall | Adds or removes the package’s firewall rules. The packager chooses whether they come after the install (the default) or before it, for an app that must be allowed or blocked from its first start. If an install with rules before it fails, the wrapper takes away the rules that this run added. A rule’s program can be in the signed-in user’s folder and hold the package’s version. On request, other rules for the same program go too, and come back when the install fails. An update that worked removes the rules that the new version no longer has. The uninstall removes every rule of the package at its end |
| Shortcut | Creates or removes a desktop shortcut, always or only on request |
| User setting | Gives every user one value in their own part of the registry. Only used to accept a license |
| Remove old versions | Uninstalls earlier versions, only where a silent uninstall is certain |

An install or uninstall that worked also removes what an earlier version of the package added and this version no longer has: a desktop shortcut, a value for every user, a firewall rule. A program that an earlier version copied is moved aside before the new installer starts, with its entry in Windows and its place in the PATH. When the installer has worked, it is removed. When it fails, it goes back, so the PC keeps the old version. If the installer left files in the same folder, nothing is overwritten: the old copy stays beside it, in a folder that ends with `.packaging-aside`, and the log says so. A run that was cut off is finished by the next one. For this, a package also carries the modules that its earlier versions used, when the tool still has those versions. The package writes down which shortcuts on the public desktop it made, and leaves one alone that the installer has replaced since.

Every step says when it runs (before, main or after), for which actions, for how long, and whether it still runs if the main step failed. A step can run as SYSTEM or as the signed-in user. When the installer itself runs as the signed-in user, the package still runs as SYSTEM: detection and uninstall then look only in that user’s own list of apps, and with nobody signed in every action returns 70022.

### Uninstall by search

Added on 2026-12-27. Built in step 2. For an EXE, the packager only has to set a pattern (a regular expression) for the app’s name. The wrapper finds the app on the PC and works out the silent uninstall.

⚠️ **DON’T RUN** · example uninstall setting in `Package.json`

```json
"uninstall": { "namePattern": "^Sample App \\d+(\\.\\d+)*$" }
```

1. **Search:** the wrapper compares the pattern with the names in Windows’ list of installed apps, 64-bit and 32-bit. A step that runs as the signed-in user searches that user’s own list instead. Upper and lower case count as the same.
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

**When the app is open,** some installers close it without asking. The log names what was closed. As an option, off at first, the packager names programs, and the package then changes nothing and returns 70027 while one of them runs. Since 2027-01-01 it can also wait:

- **What counts:** the named programs, every program from the app’s own folder, and, as tick boxes, a presentation, a microphone in use or a low battery.
- **The wait:** the package looks every minute, 60 minutes unless the packager changes it. It then gives up with 70027 or 70029 and nothing changed, or installs anyway when the packager chose that.
- **The next try** comes from BMC or Intune, because a package can’t start itself again. The wizard shows what to enter in BMC’s schedule.
- **Free disk space and a pending restart** are checked before Install and Repair: 70030, and a warning or 70031.

Stopping on several matches, with the new code 70026, was approved on 2026-12-27.

### Programs without an installer

Asked for on 2026-12-31, with the Sysinternals tools as the example. How it works is our choice, not confirmed.

- **Install:** the package copies its files to a folder in Program Files, checks the copies, and adds the app to Windows’ list of installed apps. A new version takes the place of the old one only when it is complete.
- **Detect:** that entry with this version or a newer one, and the main program’s file. Intune gets the same two rules.
- **Uninstall:** removes the folder, its place in the PATH and the entry. A folder that the package did not make is never touched.
- **While a program in the folder runs,** nothing changes and the package returns 70027.
- **Options, off at first:** put the folder in the PATH, and accept the license for every user of the PC. The second one is only offered for the Sysinternals tools, which otherwise ask each user once and make a script that runs as SYSTEM wait. One value covers all but two of the 75 tools that were tried. ldmdump and portmon have a value of their own, and the package sets those too.
- **Never in our repository or builds:** Microsoft lets an organization install these tools on its own devices, but not pass them on.

### Run order

1. Switch to 64-bit PowerShell if needed, check the command and load the modules.
2. Read `Package.json` and start the log, so every later refusal is logged.
3. Refuse actions the package does not allow, and check administrator rights. A dry run works without them.
4. Take the lock, so one package never runs twice at once.
5. Check the hash of every listed file. A dry run then logs what each step would do, and stops.
6. Run the before steps, then the main step. Check each program against its own success codes.
7. Run detection to confirm the app is really installed or gone. Uninstalling an app that is already gone counts as success.
8. Run the after steps.
9. Remove secret files marked for removal, even if an earlier step failed. They stay when nothing was changed and the package has to be tried again later. Then work out one exit code, log it and release the lock.

### Logs

Each install or uninstall writes one new log in `C:\Install\Logs\<Folder>\`, named like `Google.Chrome-HL-Install-20261225_140500.log`. A parameter can change the log root. The installer’s own log sits beside it, with `-msi` added to the name. `Detect` writes no log file, because BMC may run it on a schedule.

- **Start:** wrapper version, computer, account, PowerShell version and options.
- **Every change:** what, where, and before and after. A dry run writes “would” lines instead. Programs that were open and closed while the installer replaced or removed them get a warning, such as chrome (9).
- **End:** result, exit code, duration, and how many steps were done, failed and skipped, with failed steps named.
- **Never logged:** passwords, keys or member data.

A missing logging module stops the run with 70010. Packages run once, so the wrapper does not delete old logs. It changes nothing inside the package folder, except that it closes and then removes secret files marked for removal.

### Who may change a package

BMC runs a package as SYSTEM, which may do anything on the PC. So whoever can change a package, or the place where it writes, can do anything there too. A folder made directly in `C:\` lets every signed-in user create and change files in it. That is Windows’ normal setting, and `C:\Install` gets it unless somebody sets other permissions. Confirmed on a virtual machine on 2027-01-01 with a user without administrator rights. ⚠ How BMC makes the folder on real PCs isn’t known yet.

**What every package does (wrapper 0.17.0):**

- **Log folder:** the package’s own folder in `C:\Install\Logs` belongs to administrators. Only they and SYSTEM can change it, and users can read it. A folder that a user made, or a link to another folder, is renamed and not used. When no safe folder can be made, the log goes to a new one in Windows’ Temp folder, and its first lines say why.
- **A warning:** before its first step, and before it loads the modules for special jobs, the package looks at who can change it. If users can, the log names who and where. The same goes for an uninstall program outside the package that SYSTEM is about to run.
- **`C:\Install` itself** keeps its permissions.

**What happens when users can change the package** is the setting `openFolder` in `Package.json`. The wizard doesn’t offer it yet.

| Choice | Protects | Can break |
| --- | --- | --- |
| `Warn`, used when nothing is set | Nothing by itself. The logs show which PCs are open | Nothing |
| `Stop`: changes nothing and returns 70032 | The app isn’t touched from a folder that anybody could have changed | Every deployment on a PC where the folder is open, until somebody closes it |
| `Protect`: closes `C:\Install`, then goes on. Returns 70032 if the package is still open | That PC from then on, for all packages in the folder | Other tools, scripts or people that write in `C:\Install` without administrator rights. The first run still trusts what was there before |

**No choice is complete, because the check is part of the package.** Whoever changed the package before it started could have removed the check. BMC also copies the files first and starts the wrapper afterwards, so there is always a moment in between. Only something outside the package can close that gap:

- **One rule per PC, before the first package:** BMC or Group Policy creates `C:\Install`, or closes the one that is there. SYSTEM and administrators get full control, users may read, and nothing comes from `C:\`. What users made in it before is looked at first and removed, because it would still belong to them.
- **Or another place:** BMC puts packages in a folder in Program Files, which only administrators can change. Only the install folder in the wizard’s BMC setup changes. Packages that are already on PCs stay where they are.

**Decided on 2027-01-01:** one rule per PC closes the folder, and the packages stay on `Warn` until the logs show no open PC. Then `Stop` is the safety net. `Protect` is only for the case that no such rule is possible. 🛑 The script and the way to make the rule are ready, and using them waits until the tool is in active use. The steps are in `docs/rollout.md`.

**What the rule does:** it runs `Invoke-RM.InstallFolder.ps1`, which closes two folders and makes them when they are missing.

| Folder | SYSTEM and administrators | Users |
| --- | --- | --- |
| `C:\Install`, for most packages | Everything | Read and run |
| `C:\Program Files\InstallClosed`, for packages with a secret | Everything | Nothing |

- **It changes permissions only.** What a user made before is named in the log, and stays until a person has looked at it. The run ends with 1 until then.
- **It looks at everything in the folder, each time.** Windows gives the folder’s permissions to what is in it when they change, but that didn’t reach older packages in a test. So the script gives them to each file and folder that still has old ones from above. Permissions that an item has of its own, and its owner, stay.
- **It refuses links, drives and Windows’ own folders,** and does nothing more in a folder that is closed already.
- **A package in the closed folder can’t do anything as the signed-in user.** So an app that installs as that user stays in the first folder, and the wizard says so.
- Tried by hand on one Windows virtual machine. ⚠ Not tried with BMC yet.

Intune copies packages to a folder of its own, so this is about BMC and about packages started by hand.

### Exit codes

All numbers keep their current meaning. Three entries are retired and never reused: 70004, 70008 (70014 covers it) and PSADT’s 60000 to 68999.

| Code | Meaning |
| --- | --- |
| 0, 1707 | Success |
| 1 | Detect only: the app is not installed |
| 1641, 3010 | Success, restart started or needed |
| 1618, 70007, 70022, 70027, 70029, 70031 | Try again later: another install, another run, no signed-in user, the app is open, somebody is busy, or a restart is pending |
| 70001, 70003, 70010, 70014 | Bad settings file, bad command, missing or changed file, action not allowed |
| 70005, 70006 | Not administrator, or 64-bit restart failed |
| 70020, 70021 | The app installed, but a firewall or other step failed |
| 70023 | Time limit passed |
| 70024 | Dry run finished |
| 70025 | The installer reported success, but detection disagrees |
| 70026 | Uninstall search found several apps, or no known silent uninstall; nothing was removed |
| 70028 | The signed-in user may not run the installer, mostly because it needs administrator rights |
| 70030 | Too little free disk space; nothing was changed |
| 70032 | People without administrator rights can change the package, and it was told to stop then |
| 70099 | Unexpected error |

Other codes come straight from the installer. When several things go wrong, the order is:

1. A failed main step always decides the final code.
2. A restart code comes next, even if a firewall or hook step failed, so the restart still happens. BMC and Intune then show success, so the log ends with a warning that names the failed step.
3. A firewall failure (70020) comes before any other failed step (70021).

### Tools, and packages without the wrapper

Added on 2026-12-30. Not everything needs the wrapper. The first page therefore asks how the package is used:

| Choice | For | Wrapper | BMC and Intune files |
| --- | --- | --- | --- |
| **Use the wrapper** (at first) | Installers, and scripts that should get our logs and checks | Yes | Yes |
| **Without the wrapper** | Scripts or files that already do everything themselves | No | Yes, with the commands and detection the packager enters |
| **Tool for the wizard** | Programs the wizard itself uses, such as the one that makes `.intunewin` files | No | No, because it is never deployed |

All three get the same folders, versions, hashes, archive, status, update and rollback. The choice is saved in `Definition.json`, and the catalog view shows it.

**In the folders:** nothing new is needed. With the last two choices, `Current\<Folder>` holds the chosen files exactly as they were, and we add nothing to them. One hash of all of them together is in `Record.json`. A tool goes under the type Tools, for example `Built\Tools\Microsoft.Win32ContentPrepTool`.

**Tools for the wizard**

- **Choosing one:** under Settings, Build tools, the packager picks which package makes the `.intunewin` files. The builder then always uses that package’s live version, so publishing a new version or rolling back changes it for every packager.
- **Before each use,** the builder copies the tool to the packager’s PC and checks its hash. It stops if the file was changed.
- **Traceable:** the record of each `.intunewin` file names the tool and version that made it.
- **Status:** Deployed isn’t offered, because a tool isn’t deployed.
- Optional: the same setting can point to a 7-Zip package, for looking inside more kinds of EXE. Without it everything else works.

**Without the wrapper**

- **The packager enters** the install and uninstall commands, the codes that count as success, and the detection. For a PowerShell script, the wizard suggests the command, including the execution policy bypass and 64-bit PowerShell.
- **Intune:** the setup file is the script, never an MSI, so Intune can’t fill in its own commands. If the folder holds only an MSI, the wizard makes Intune files only with the wrapper on.
- **BMC:** one rule for each command entered. A Detect rule needs a detection script.
- **Secret files need the wrapper,** because nothing else removes them from the PC.

What such a package loses:

| Without the wrapper | What that means |
| --- | --- |
| No dry run | The command always makes its changes. There is no `-Execute` to forget, and no safe try-out either |
| No log of ours | Only what the script writes itself |
| No exit codes of ours | BMC and Intune get the script’s own code. A script that fails but returns 0 counts as success |
| No file check on the PC | A damaged or missing file is only noticed when the script fails. The wizard still checks the files when it publishes |
| No check after the install | Intune still runs its detection. BMC only does with a Detect rule |
| No time limit of ours | A hung script runs until BMC or Intune stops it |
| No wrapper steps | Firewall rules, shortcuts, steps as the signed-in user, uninstall by name and extra arguments at run time are up to the script |

The review page shows this list when the wrapper is off. A package that is only scripts can also keep the wrapper on, which runs the scripts as steps.

## The wizard

The wizard fills in what it can from the installer and shows where each value came from. Everything it does is also available on the command line.

1. **Source:** choose a file or folder. The wizard looks for the real package inside or beside it, then reads the kind of installer, name, version, publisher, architecture, signer, MSI product code, hash and icon.
   An EXE has a product version and a file version. The product version counts, because the file version often has a build number that Windows doesn't list. Only when both have the same digits, and the product version has fewer dots, does the file version count: Notepad++ 8.9.9.1 has 8.991 as its product version, but Windows lists 8.9.9.1.
2. **Details:** confirm the type, folder name, package ID and version, and whether the package uses the wrapper.
3. **Install, uninstall, repair:** arguments, and signed-in user or SYSTEM. Transforms and patches sit on optional tabs.
4. **Steps:** firewall rules, a desktop shortcut (a checkbox: never, always or on request), hook scripts and extra files, in the order they run.
5. **Detection:** file, registry, MSI product code, the app’s name in Windows’ list of installed apps, or script. Defined once and used by the wrapper and both builders.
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

**Adobe Acrobat:** Adobe’s `setup.ini` names the MSI on its `msi=` line and an update on its `PATCH=` line ([Adobe’s guide](https://www.adobe.com/devnet-docs/acrobatetk/tools/DesktopDeployment/bootstrapper.html)). When there is a patch, the real version is the patch’s, not the MSI’s. Since 2026-12-31 this also works when the MSI, the patch and `setup.ini` are inside one EXE; before that the patch was skipped there. If the patch can’t be read, the EXE is run and the wizard says that the version may be too low. Windows can read it from the patch file: it lists an updated version [when the patch changes the version](https://learn.microsoft.com/en-us/windows/win32/msi/extracting-patch-information-as-xml).

| What the wizard finds | It suggests running |
| --- | --- |
| One MSI, with or without a patch or transform | The MSI directly, with its patch and transform |
| Several packages, or parts that must be installed first | The outer installer, with its silent arguments |
| Nothing inside | The outer installer |

- **Uninstall and detection** use the inner MSI’s product code when there is one.
- **Final check:** the test install shows the name and version the app really registers. If they differ from what the wizard read, it warns and suggests the registered ones.
- ⚠ Some EXE files can’t be unpacked, and some makers don’t support running the inner MSI on its own. The packager can always switch to the outer installer.
- Changed on 2026-12-30: the tool no longer ships 7-Zip. Windows, .NET and our own code open WiX bundles, cabinets, ZIP and 7z files, and find an MSI that is stored as it is. For other kinds, such as NSIS, 7-Zip must be installed on the packager’s PC. The wizard says when it couldn’t read a part, and the packager can choose an MSI they extracted. PCs that receive packages never need 7-Zip.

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

This is a separate part of the wizard, with a section of its own for Intune and one for BMC. The package pages never ask for anything that only one of them needs. It works from a package already in `Current` and never changes that package.

1. **Choose:** pick a package, then BMC, Intune or both.
2. **Details:** fill in what that system needs, such as Intune store details. The answers are kept for the next version.
3. **Review:** see every file it will create or replace.
4. **Build:** it writes `Current\<Folder>_bmc`, `Current\<Folder>_intune` or both, adds a copy to that version’s Archive folder, and records which package version they were made from.

When a new version is published, the old BMC and Intune files move to the archive with the old package. The builder then has to run again, so files from an old version never sit beside a new package.

### How it looks and behaves

Every window follows the same rules.

- **Before the first page:** it checks that it can reach the Packages folder and has the rights it needs.
- **Entries:** Next always works. Problems show under their field with how to fix them, and Back keeps every entry. Errors block, warnings inform.
- **Long work:** it runs in the background with a progress bar and the current item. Stop finishes that item, then says what was and wasn’t done.
- **Codes:** a failed installer or package shows its own code unchanged, after a plain explanation. The log records the same code. The wizard never invents a code.
- **Themes:** System, Light and Dark, and Windows high contrast overrides them. Everything works by keyboard.

### Catalog view

The catalog view is a table of every package. Each row shows the name, type, version, status, who published and approved it and when, whether its BMC and Intune files are ready, and what it depends on. Statuses use an icon and a word. Tick several rows to act on all of them. Rollback happens here too, after a confirmation that names the package and both versions. The view says so when it is empty, loading or can’t reach the catalog.

The checklist, built on 2026-12-31, is a second view of the same packages, with one line for each and a box to tick. It shows the newer
installer in Intake, the build in Generated, the live version in Built, the status, and how far Intune, BMC and the checksum are. Its buttons
update, rebuild, publish, make the files for Intune and the rules for BMC, change the status and export the choices of all ticked
packages. Each button says for how many of them it works, and a page shows what will be done, and what is left out and why, before
anything starts. The ticks stay, so the same packages can be built and then published. ⚠ Not tried on Windows yet.

### Main window and menus

Added on 2026-12-29. The main window is the catalog view with a menu bar. Making or changing a package opens the wizard steps in the same window.
The first step can start from an existing package (added on 2026-12-31): choose it to see its versions, installer and notes, then give it a
newer installer, or leave the installer empty to open it with every choice filled in.

| Menu | Items |
| --- | --- |
| **File** | New package… (Ctrl+N), Open package… (Ctrl+O), Save (Ctrl+S) · Import definition…, Export definition… · Add installers to Intake…, Open Packages folder · Recent packages · Exit |
| **Edit** | Undo, Redo · Cut, Copy, Paste, Select all · Find package (Ctrl+F) |
| **View** | Checklist, List · Intake, Generated, Built · Filter by type, Filter by status, Show past versions · Refresh (F5) |
| **Package** | Edit, Update with a new installer…, Rebuild · Test…, Publish…, Build BMC and Intune files… · Change status, Roll back… · Notes…, Open folder, Copy commands |
| **Tools** | Inspect an installer…, Find arguments…, Ask an installer for its help… · Find newer installers in Intake…, Check packages for damage, Rebuild several… · Secret files… · Activity log |
| **Settings** | Packages folder…, Organization defaults…, Deployment systems…, Build tools…, Theme, Options |
| **Plugins** | One item per plugin · Manage plugins |
| **Help** | Help (F1), Tutorials (build step 8), Exit codes, Messages and fixes, Open log folder · About |

A dot marks a line between groups, and … means the item asks for something before it acts.

- **Based on:** [Microsoft’s menu guide](https://learn.microsoft.com/en-us/windows/win32/uxguide/cmd-menus) for File, Edit, View, Tools and the shortcuts, and [Notepad++](https://npp-user-manual.org/docs/user-interface) for Settings and Plugins as their own menus. Package is ours, because Microsoft advises menus named after the task. It also advises ten menus at most.
- **Left out:** Encoding, Language and Macro are for text editors. Search is one item, so it sits under Edit. Repeating work is covered by Rebuild several and the command line.
- **Built on 2026-12-31:** the list, the search, the filters and most items. ⚠ Our choices, not confirmed: Open package does the same as Edit. Intake opens the
  folder, because its files are no packages yet. Notes also holds the download address. The headers don't sort, but View does,
  so it works by keyboard. Outside the list the menus have no letters, because the page needs them; F10 opens the menus there.
  Several lines can be published, rebuilt or given a status together. The checklist below has the tick boxes.
  The Detection tab takes more files and registry keys that must be there too, one on each line.
  In a folder with several installers the packager can change the file that starts the install, and tick the transforms to use.
  A tab in the options marks files with secrets, which the package removes from the PC after each real run.
  Tools > Secret files hides a typed value or the text of a file in Secrets.json and Secrets.key beside the installer, and never
  shows it again. A package with these two files always removes them from the PC after each real run and brings the module that
  reads them. Manage plugins shows what Intune and BMC still need. Since 2027-01-01, each packager can hide one or both there: its
  buttons, pages, columns and warnings go away, and everything that was entered stays saved. Loading other plugins is being built, after
  the plan approved on 2026-12-31.
  The tab Extra steps adds firewall rules, the packager's own PowerShell scripts before or after the install or uninstall, and
  removing older versions first. Rules and scripts are entered one on each line, and the package gets a copy of each script.
  ⚠ Our choices, not confirmed: arguments for a script, and rules that name another computer, still need Package.json by hand.
  Test and Ask an installer for its help use Windows Sandbox, without a network. Both passed in a real sandbox on 2026-12-31. There is no
  script of our own for a test PC: the README of each package has the commands.
  Rebuild several builds the version in Generated when there is one, so newer work is never replaced by the live version.
- **Help, built on 2026-12-31:** it shows the documents in `docs` (manual, messages, exit codes, glossary), which travel inside
  the program, so each text is kept once. F1 opens the page or message you are looking at. Tests compare it with the code.
- **Behavior:** an item that can’t be used right now stays visible but unavailable, so menus don’t jump around. Everything in Package is also on the right-click menu of the list. Every item works by keyboard.
- **Copy commands** copies the install, uninstall and detect commands for BMC or Intune.
- **Inspect an installer** shows what is inside a file without making a package.
- **Nothing deletes a package.** Setting it to Legacy retires it.

### Features for updating and delivery

Added on 2026-12-29. Built on 2026-12-31: everything marked step 4.

| Feature | How it works | Step |
| --- | --- | --- |
| Newer installers | Each package remembers its installer’s file name with the version left open, such as `SampleApp.*.x64.msi`. The wizard lists newer matches in Intake with the current and new version, what will happen and why, and the packager ticks which packages to update. Folder installers are included, not skipped | 4 |
| Reasons to hold an update back | Another signer, architecture or installer type, an older version, a new major version, the same version in a different file, or a detection rule with a version typed in by hand. The packager can allow each one, except a signature that isn’t valid | 4 |
| Notes | One for the package and one for each archived version, so the reason for a rollback is recorded | 4 |
| Export and import a definition | Saves one package’s choices to a file and reads it back, without the installer | 4 |
| Where to get it | Download address, instructions and latest known version, saved with the package. Step 2 asks for the first two, filled in when they are known. They are optional and never stop a build. Step 1 and the update page show them beside the choice of the new installer, with Open and Copy. The checklist can show the packages without an address. The wizard never goes to the address itself | 4 |
| BMC checksum | The wizard writes the request, reads the answer, and shows Current, Stale or Missing. See “BMC checksums” under Delivery | 5 |
| Organization defaults | Owner, categories, scope tags, minimum Windows version, featured and available uninstall, used when a package sets none. A package’s own list replaces the default list and is never added to it. Each field shows the value that will apply and where it comes from | 5 |
| Intune fields | Every Win32 app setting. See “Intune settings” under Delivery | 5 |
| Return codes | The full table is filled in and shown under the entry. The packager enters only what is different, and emptying the entry restores the table | 5 |
| Installation time | Intune’s time limit is worked out from the time limits of the steps and the wait | 5 |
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
5. Update `Record.json`.
6. Remove the copy set aside. The old version, with its BMC and Intune files, is already in Archive.

If a move fails, because BMC has a file open for example, the previous version goes back to `Current`. A publish that was cut off, for example by a power cut, is cleaned up by the next one. Archive never gets a second package with the same version and build number, and publishing the same files twice is refused.

### Updating and rebuilding a package

Added on 2026-12-27. Every saved package is a definition that can be opened, changed and built again. `Definition.json` holds the saved choices, and Archive keeps it with each published version. Update and Rebuild start from the build in Generated, or from the live version when nothing is there, and build into Generated. The tool says which one it was, and names the choices that are different in the other one. (Until 2026-12-31 an update started from the live version, and lost what was chosen in a newer build without a word.) The installer comes from that same package, or from the new file you pick. `Record.json` says which version is live, and who published each one and when.

Changed on 2026-12-31: opening an earlier package comes first in step 4. Everything in this section is built, except making the BMC and Intune files again, which is step 5.

- **The list on the first page:** the builds in Generated, and the live version of each published package. Opening one fills in every page, and building again replaces what is in Generated. The wizard warns when the installer’s files changed since that build. Generated keeps only the last build of a package.
- **Past versions:** a published package also lists its versions from Archive, with their notes, who published them and when. Any of them can be opened or made live again.
- **What can be changed:** every choice, but not the build folder, which follows from the type and the name. A new name makes a new package and leaves the old one as it is.
- **An archived version never changes.** Opening one starts a new build with its choices, and rollback brings the version itself back.

The catalog view has two buttons for each package:

| Button | Use it when | What happens |
| --- | --- | --- |
| **Update** | There is a new installer | Pick the new file. The wizard reads its version, product code and hash again, and keeps every choice the packager made: arguments, steps, name pattern, checkboxes, and BMC and Intune answers. It shows what the values were, and the usual steps follow, so every choice can still be changed |
| **Rebuild** | The installer is the same, but a setting or the wrapper changed | Builds again from the saved definition: open it and go through the steps, or use rebuild on the command line |

- **Both build into Generated.** The live package changes only after the test, when the packager presses Publish.
- **It stops to ask** when something important differs: another kind of installer, another signer, no inner MSI where there was one, a saved argument that the new MSI no longer has, or a name pattern that no longer fits.
- **BMC and Intune files:** after Publish, one button makes them again from the saved answers.
- **Build number:** publishing the same app version again gives it the next build number, such as 1.2.3 build 2. Rollback can then return to build 1.
- **Already installed PCs:** a rebuild of the same version does not reinstall on PCs where detection already finds the app.
- **One editor at a time:** opening a definition reserves it until you open another one or close the wizard, so two packagers can’t overwrite each other. Others can still read it, or build it under another name.
- **Command line:** both work there too, so a script can rebuild several packages, for example after a wrapper fix.

| Status | Meaning | Next |
| --- | --- | --- |
| Published | Live, not yet approved | Validated, Legacy |
| Validated | A tester approved the live package | Deployed, Legacy, or back to Published |
| Deployed | In use on real PCs | Legacy, or back to Published |
| Legacy | Kept, no longer used | Published |

**Rollback** replaces the live version with a copy of an archived one, using the same checks. The restored version gets back its status and its own Intune files. Its BMC rules have to be made again, because BMC packs the package again and that changes the checksum.

## Delivery

|  | BMC Client Management | Intune |
| --- | --- | --- |
| Reads | Contents of `Current\<Folder>`, published under the folder’s name without the rest of the path | The same contents, packed into an `.intunewin` file |
| We generate | One operational rule per allowed action, in `Current\<Folder>_bmc` | The `.intunewin` file and a settings `.json`, in `Current\<Folder>_intune` |
| Success codes | 0, 1641, 1707 and 3010 on the step that runs the wrapper. ⚠ Not yet tested in BMC | Full table, each code marked success, restart, retry or failed |
| Detection | The wrapper’s `Detect` action | Rules built from the same detection settings |
| Still by hand | Publishing the folder and importing the rules | Creating the app in Intune |

The Intune `.json` holds commands, return codes, requirements, detection, store details, assignments, supersedence and dependencies. It has a version number, so another tool or a later upload plugin can read it safely. Intune output is made only for packages you select.

### What the vendors’ documentation settles

Looked up on 2026-12-30. ⚠ The wrapper hasn’t run in either one yet. Step 5 checks that.

| Question | BMC Client Management | Intune |
| --- | --- | --- |
| Where files land | In the [destination path](https://bmcapps.my.site.com/casemgmt/sc_KnowledgeArticle?sfdcid=kA014000000l13yCAA&type=FAQ) set in the package | In [C:\\Windows\\IMECache, in a folder named after the app’s ID and version](https://learn.microsoft.com/en-us/troubleshoot/mem/intune/app-management/develop-deliver-working-win32-app-via-intune) |
| Start folder | With “Run Program in its Context” on, [the program’s installation location; otherwise the agent’s folder](https://docs.helixops.ai/bin/Automation-DevSecOps/Client-Management/BMC-Client-Management/BCM121/Reference/Step-Reference/Process-Management/). ⚠ It isn’t clear which folder that is when the program is powershell.exe | ⚠ Not stated. Microsoft’s example runs an MSI by file name alone, which only works from the package’s own folder |
| Account | [SYSTEM by default](https://bmcapps.my.site.com/casemgmt/sc_KnowledgeArticle?sfdcid=kA33n000000Xf01CAC&type=FAQ) | [System or User, set per app](https://learn.microsoft.com/en-us/mem/intune/apps/apps-win32-add) |
| Exit codes | The step has a [list of valid codes](https://docs.helixops.ai/bin/Automation-DevSecOps/Client-Management/BMC-Client-Management/BCM121/Reference/Step-Reference/Process-Management/). 3010 is on ours and 70024 isn’t | [Each code gets a type](https://learn.microsoft.com/en-us/mem/intune/apps/apps-win32-add): success, soft or hard restart, retry or failed. A code that isn’t listed [counts as failed](https://msendpointmgr.com/2026/11/22/deep-dive-how-intune-grs-retries-required-and-failed-apps/), according to an expert’s test |
| Restart after 3010 | ⚠ The page shows a restart option for the step that installs a package, but none for the step that runs our command | Soft restart asks the user, hard restart happens at once |
| Retry | ⚠ Not found | [Three tries, five minutes apart](https://learn.microsoft.com/en-us/mem/intune/apps/apps-win32-add) |
| Path limit | ⚠ Not found | ⚠ Not found, but the folder uses 59 characters, so our limit of 180 stays under Windows’ 260 |

This leads to two choices for step 5:

- **The BMC rule names the script by its full path** in the install folder, taken from the settings. Then the start folder no longer matters.
- **The Intune settings list every code the wrapper can return,** so nothing depends on how Intune treats an unknown code.

### Install and uninstall commands in Intune

Added on 2026-12-30. Intune must never replace our commands with its own.

- **Why it happens:** when the setup file of an `.intunewin` is an MSI, Microsoft’s packing tool [reads details from the MSI](https://learn.microsoft.com/en-us/intune/intune-service/apps/apps-win32-prepare), and the Intune portal [fills in its own msiexec commands and product code](https://oliverkieselbach.com/2018/10/02/part-3-deep-dive-microsoft-intune-management-extension-win32-apps/) from them. Those commands would skip our wrapper. ⚠ Microsoft’s page doesn’t name the filled-in fields; the second source is an expert’s blog from 2018.
- **The builder always uses `Invoke-Package.ps1` as the setup file,** never the installer in `Files`. The packager can’t change this. With a setup file that isn’t an MSI, the portal has no MSI details to fill in.
- **The builder checks its own work:** it opens the finished `.intunewin` and fails the build if the setup file is anything else or MSI details are inside.
- **Ready to copy:** the result page shows our install and uninstall commands, each with a Copy button, and says to compare them in Intune before saving.
- **The upload plugin** sends our commands itself, then reads the app back from Intune and stops with an error if they differ. It does the same when it replaces the file of an existing app.
- ⚠ Not found in Microsoft’s documentation: whether the portal changes the commands when someone replaces the `.intunewin` of an existing app by hand. The postponed Intune test checks this. Until then, the result page says to check both commands after replacing a file, above all for an app that was first made from an MSI.

### BMC operational rules

Added on 2026-12-29, from a rule that BMC imports ([example](reference/bmc-operational-rule.xml)). ⚠ Nothing made by this tool has been imported yet.

The builder fills in one XML template for each allowed action and saves the result in Current\\\<Folder>\_bmc. Nobody edits the XML by hand.

| Part of the rule | What the builder fills in |
| --- | --- |
| Name | \[Install\] Google.Chrome, and the same for Uninstall, Repair and Detect |
| Notes | Package version, build number and the hash of Package.json, so a rule can be traced to its package |
| Step 1, Install Package | Package name (Google.Chrome.cst) and checksum. This step only puts the files on the PC, so it accepts 0 |
| Step 2, Run Program | The full wrapper command, with the script’s full path, and the success codes 0, 1641, 1707 and 3010. For Detect, only 0 |
| Package | Archive name, checksum, size, compressed size and number of files, all from the checksum file |

How it was built on 2026-12-31, on the command line and in the wizard:

- **Three folders for everyone:** where BMC puts packages on a PC (at first `C:\Install`), the one for packages with a secret, which users can’t open (at first `C:\Program Files\InstallClosed`), and where checksums are exchanged. They are saved in the Packages folder, so every packager uses the same ones.
- **Entered once:** more arguments, more return codes and the packages that this one needs are the same answers as for Intune.
- **Without the wrapper,** the rule changes to the package’s folder with `cmd.exe` and runs the command that the packager entered. A Detect rule for such a package isn’t built.
- **Repair** gets a rule when the package allows it. That is an option for packages with an MSI, off at first.
- ⚠ A folder and a zip of our own stood in for BMC in every test.

These import rules come from tests recorded with an earlier template:

- **BMC matches by name.** Importing a rule with the same name updates the existing one. The IDs in the file are only placeholders.
- **The checksum is required.** A blank one detaches the live package, so the builder refuses to make a rule without a current checksum.
- **When importing,** tick “update operational rule” only, never “update package”. The builder’s result page says this.

**When the app is there already.** Added on 2026-12-31. The wrapper checks this, not the rule, so BMC and Intune use the same detection.

- **An option of the package, off at first:** “Skip the install when this version or a newer one is there already”. Install then runs detection first. When it finds this version or a newer one, it changes nothing, writes that in the log and returns 0, so BMC shows success.
- **An older version, or no version found,** is installed as usual. An install too many is safer than an old version that stays.
- **Why not in the rule:** BMC has a step of its own, [Check Installed Software](https://docs.helixops.ai/bin/Automation-DevSecOps/Client-Management/BMC-Client-Management/bcm126/Using/Applying-operational-rules/Step-Reference/Monitoring-steps), but it compares a name and version in the rule. That would be a second detection to keep up to date.

**Dependencies.** Added on 2026-12-31. One rule waits for another, so no rule installs two packages.

- **How BMC does it:** a rule with a dependency [only starts when the other rule was executed successfully](https://docs.bmc.com/docs/bcm224/adding-dependencies-to-operational-rules-1123729365.html). If the other rule failed, it can’t start.
- **In the builder:** the packager picks the packages this one needs, once for BMC and Intune. For Intune they go into the settings `.json`.
- **By hand in BMC:** we don’t know yet how an exported rule holds its dependencies. Until we do, the result page names both rules and says to [add the link on the rule’s Dependencies tab](https://docs.bmc.com/docs/bcm128/adding-dependencies-to-an-existing-operational-rule-820509341.html), for example: \[Install\] Sample.App needs \[Install\] Sample.Runtime.
- **The two fit together:** when the needed app is on the PC already, its rule still has to succeed once. With the option above, it does that without installing again. The builder suggests the option for every package that another one needs.
- ⚠ **Not in the documentation we found:** whether both rules must be assigned to the same device, whether the second rule waits or has to be started again, and whether importing a newer rule keeps a link that was made by hand. The result page says to check the Dependencies tab after an import.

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
- **The script:** built on 2026-12-31 in step 5, because the tool can’t make BMC rules without one. The file folder is a setting.
- **What it does:** a scheduled task starts it every few minutes, it looks once and stops. It only reads BMC’s folder, takes the newest zip with the package’s name wherever it is, and refuses one that is older than the publish time. ⚠ BMC doesn’t document how that folder is laid out, so this is not proven with a real server.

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

- **Requirement scripts:** pick the script, whether it runs as 32-bit or as the signed-in user, the type of its output, and the value to compare with. Intune reads the output only when the script ends with 0. The wizard can run the script on the test PC and show the output (⚠ not built yet).
- **One rule of each kind:** the wizard takes one file, one registry and one script rule. Dates are set by hand in Intune for now.
- **Each group has its own settings,** as in Intune. Built on 2027-01-01: one filter, include or exclude; notifications; delivery priority; start and deadline with one time zone for both; time before a restart; and automatic update of the replaced app. The tool refuses what Intune doesn’t offer: settings for an excluded group, a deadline for an available app, and time before a restart when the restart is left to the installer or turned off. ⚠ Our choices: times are the PC’s own unless someone picks UTC, and a time that has passed gives a warning, because the next version keeps the answers.
- **Replacing its own older version** is a separate answer, off by default, with or without uninstalling it first. Intune.json then has an entry with `isOlderVersion`, because only Intune knows which app that is.
- **Where the script lives:** a copy of the script and of the logo sits beside the package's saved answers, and the builder puts one in Current\\\<Folder>\_intune. It is not part of the .intunewin file.
- **One setting is fixed:** Intune can also use an uploaded PowerShell script as the installer. The builder always uses the command line, because that starts the same wrapper as BMC.
- **Detection becomes Intune’s own rules** for a file, a registry key or an MSI. For anything else, such as an app found by its name, Intune gets a script with the same code that the wrapper runs. For an app of the signed-in user, that script first looks up who is signed in, because Intune runs it as SYSTEM.
- **The answers are kept** in `DeliveryChoices.json` beside the versions, and only what the packager entered. Everything else comes from the package, so a new version brings its own values.
- **Limits it checks:** 30 GB per app, 1,440 minutes to install, 100 other apps that a package needs, and 10 that it replaces. The apps that those name count too. At exactly that number it only warns, because Microsoft's pages don't agree whether the app itself counts. ⚠ It only knows what was entered here. Links made in Intune itself, and packages that need the same app, also count there.

## Plugins

Plugins add actions, pages and checks to the wizard. The plan for them was approved on 2026-12-31. Making the files for BMC and Intune is part of the tool and not a plugin. The wizard itself never connects to Intune.

| Plugin | Does | When |
| --- | --- | --- |
| Import from an older tool | Reads a package definition of an older version of this tool and fills in as much of the wizard as it can, one package at a time | Built as a [plugin](../src/Plugins/Packager.ImportPackages/README.md), not tried with real packages yet |
| Intune upload | Signs in to Intune, creates an app for each new version from the settings .json, and uploads the .intunewin file | Optional, at a late stage |
| Installer updates | Finds newer installers on the internet. Finding them in Intake is part of the first release | Later |
| Status report, environment transfer | Shows managers the state of every package, and moves packages between environments | Status report built, the other one later |

Each plugin is a folder with a description file and a program or Windows PowerShell 5.1 script. It runs beside the wizard, not as a library inside it, so a plugin that crashes or hangs can be stopped. Because nothing is signed, an administrator of the PC approves each version. The approved copy goes into a folder only administrators can change, and a plugin that changed since then doesn’t start.

### Intune upload plugin

An optional part of the project, at a late stage. Everything that connects to Intune is in this one plugin: the sign-in, the Microsoft Graph API and the upload. Without it, the packager uploads the files by hand.

- **Sign-in:** the packager signs in with their own work account. The plugin stores no password or client secret.
- **Permission:** `DeviceManagementApps.ReadWrite.All`, which an administrator of the Intune tenant has to approve once.
- **Before it uploads:** it shows what will be created or changed. A new app is created without assignments unless the packager ticks them, so nothing reaches a PC by surprise.
- **After it uploads:** it saves the app’s Intune ID in Record.json, so the next version finds the right old app.
- **A new version is a new app.** Decided on 2027-01-01. Before, the next version was going to update the same app. The plugin creates the new app and renames the old one.
  - **With supersedence,** only when the package’s definition asks for it: the new app supersedes the old one. The packager asks for it with “Replaces its own older version”. Intune takes at most 10 replaced apps in a row, so the oldest ones have to be deleted there.
  - **Without it:** the old app stays, but loses its assignments. It is deleted once the new version is confirmed to work.
- ⚠ **Our reading of that decision:** a person confirms that the new version works, and the plugin deletes nothing by itself. The page before the upload also shows the new name of the old app and the assignments it will lose.
- ⚠ **Still open for the new app:** whether a superseded app keeps its assignments, how the old app is named, and whether Intune deletes an app that is still linked by supersedence or a dependency. The test tenant has to show the last one.
- ⚠ **Beta parts:** version, available uninstall, scope tags, filters, dependencies and supersedence appear in Microsoft’s [beta reference](https://learn.microsoft.com/en-us/graph/api/resources/intune-apps-win32lobapp?view=graph-rest-beta) but not in the [stable one](https://learn.microsoft.com/en-us/graph/api/resources/intune-apps-win32lobapp?view=graph-rest-1.0). Microsoft can change beta without notice, so the plugin keeps those calls apart and reports any that fail.

## Secrets

The secret helper goes only into packages that use it. ⚠ It still hides values rather than protecting them, because the key travels in the same package. That breaks the rule that secrets never go in files, so an exception was approved on 2026-12-25 ([decision 0003](decisions/0003-hide-values-in-packages.md)). The packaging team owns the exception and reviews it by 2027-06-27. How secrets should reach devices needs a decision with your security team.

**Removing secret files after a run.** Added on 2026-12-29. A packager can mark a file, such as a credentials file, as “Remove from the PC after the run”. Files added through Secret files are marked by default.

- The wrapper removes only the marked files, at the end of every real run, whether the run worked or failed. A dry run or Detect removes nothing.
- **They stay after a code that means “try again later”** (1618, 70022, 70027, 70029, 70030 and 70031), since 2027-01-01. The app was not touched then, and without the files every later try would stop with 70010. So a secret can stay on the PC until a try gets through.
- **Only administrators can read them from the start of a run,** since 2027-01-01 (wrapper 0.21.0). So a package that waits an hour, or for the next try, doesn’t show them to everybody. When a step runs as the signed-in user, they stay readable, because that user may need them, and the log says so.
- **With BMC, a package with such files goes to the folder that users can’t open.** That also covers the moment between the copy and the start. See “Who may change a package”.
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

The riskiest part comes first. Each step must pass its check before the next begins, with one exception. On 2026-12-30 the BMC and Intune test of step 1 was postponed. It is still open, not passed. It doesn’t hold up the other steps, because the vendors’ documentation answers most of the open questions. Step 5 deploys through both and checks the rest. The packages and the wizard are tested on a Windows virtual machine for now. On 2026-12-30 a small part of step 6 was moved forward: an alpha of the wizard that chooses an installer, corrects what was found, adds a desktop shortcut, builds into Generated and opens those builds again. It grows with steps 4 and 5.

| # | Step | Passes when | Risk and way back |
| --- | --- | --- | --- |
| 1 | A small wrapper with Chrome on test PCs | ⚠ Postponed on 2026-12-30: BMC and Intune each install Chrome, show 0 and 3010 as success, and show 70024 as not installed; the longest path each one uses is recorded | ⚠ Test PCs only, since 3010 may restart them; uninstall Chrome |
| 2 | Full wrapper and modules: all step kinds, logging, detection, uninstall, repair, extra arguments at run time and removal of secret files | Automated tests pass; an install folder with a space in its name and an extra argument both reach a real MSI and a real EXE; a real EXE app is removed with only a name pattern, and two matching apps are both left alone; a hung MSI and a hung EXE both end safely, and Windows Installer is free again; the log names a step we made fail; a marked secret file is gone after a run that works and one that fails, and uninstall still works | Test PCs only |
| 3 | C# core and command line: read metadata, recognize the installer, build, check, and a desktop shortcut on request | It opens on a packager’s PC; one real MSI, WiX bundle, Inno Setup and NSIS installer are each recognized, and install and uninstall silently with no arguments typed; an Acrobat folder with a patch shows the patch’s version, and an MSI inside an EXE is found; an MSI’s properties are listed; one command turns the Chrome MSI into a package, README included, that passes step 1’s test; it still works after the Packages folder and the wizard are each moved to another drive; a test file past 260 characters copies correctly | None |
| 4 | Opening earlier packages and past versions, publishing, record, rollback, update and rebuild | A published package and one of its past versions are each opened with every choice filled in, changed and built again; a failure forced at each stage leaves a complete live version; a saved package is updated with a newer installer in one command and keeps its choices; a newer installer in Intake is found, and one from another signer is held back; a rebuild gets the next build number; a tool and a package without the wrapper are published, updated and rolled back with their files unchanged | Test Packages folder only |
| 5 | BMC and Intune builders | The same package deploys through both from generated files; a generated BMC rule imports and updates the existing rule without detaching its package; no rule is made with a stale or missing checksum; publishing a new version archives the old files and marks the BMC checksum as stale; an app with a requirement script installs only on the test PC that meets it; the .intunewin file is made with the catalog’s live version of the tool, and a changed tool is refused; a package that is only scripts deploys through both without the wrapper | Test groups only |
| 6 | Wizard | Acrobat with a transform is packaged and published without editing a file; an unknown EXE’s help is read in Windows Sandbox and never on the packager’s PC; every page works by keyboard, in light, dark and high contrast, at 100% and 150% scaling; every menu item works or is shown as unavailable | None |
| 7 | Pilot with 5 real apps beside the packages already in use | All 5 install, detect and uninstall on pilot PCs | ⚠ Changes real PCs; go back to the current package |
| 8 | Tutorials under Help, with real pictures of the wizard, when the wizard is more or less complete. They show the usual work from start to end: a new package, an update, publishing and going back, and the files for BMC and Intune | Somebody who never used the wizard makes, updates and publishes a test package with only the tutorial; every picture shows the wizard as it is then, made on the virtual machine with test data; it opens without a network | None |

## Risks

- **Bypass has a limit.** It [does not override an execution policy set by Group Policy](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.core/about/about_execution_policies?view=powershell-7.6). Step 1 checks this.
- **Packagers’ PCs may block an unsigned program.** The bypass switch covers scripts only. Step 3 gives a packager a C# build to try before any wizard pages are made. If it is blocked, the wizard must be signed or written in PowerShell.
- **App Control would restrict the wrapper.** If it is enforced, unsigned scripts run in a [limited mode](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/design/script-enforcement) and the wrapper would fail.
- **Hashes do not stop tampering.** They catch damaged or incomplete copies. Someone who can edit a package folder can edit its hashes too, so write access to the catalog must stay limited.
- **Stopping a hung MSI can leave a half-finished install.** Windows Installer works in a separate service. Step 2 tests this before the behavior is fixed.
- **Two packaging tools side by side.** Each app should be managed by only one of them.
