# The wizard (alpha)

<img src="../assets/hexluggage-emblem.svg" alt="HexLuggage emblem: a wooden chest on brass legs in a brass hexagon" width="120">

`PackagerWizard.exe` turns an installer into a package, step by step. It never runs the installer, and makes the same packages
as the [command line](command-line.md). Nothing has to be installed: keep `PackagerWizard.exe` in the tool's folder.

⚠ Alpha: the files for BMC and Intune were not used in the real systems yet.

## The list
The window opens with every package: the builds in `Generated` that nobody published yet, and the live versions in `Built`.

- **Status** has an icon and a word. A triangle means that something needs attention, and the text under the list says what:
  nobody approved it, a newer version is out, nothing detects it, or BMC packed it again and its rules have an old checksum.
- **Find package** searches names, versions, types, statuses and notes, also the notes of a publish, a rollback
  and a new status. **Show** and **Type** narrow the list down.
- **View** sorts the list, and can show past versions as lines of their own.
- **The buttons** do what you need most. **The Package menu** has everything, and so does the right mouse button. What can't be
  used now is gray.
- **Several at once:** hold Ctrl or Shift to select more lines, then publish them, build them again or change their status.
  **Tools**, **Rebuild several** lists every package with the wrapper, and ticks those with an older version of it. One that
  fails doesn't stop the others, and the result says what happened to each.
- **Change status** is in the Package menu. After a test, set it to Validated. That needs no new build.
- **Tools** looks inside an installer without making a package, lists its arguments, compares all files with what was built, and
  shows who did what.
- **By keyboard:** Alt and the underlined letter, or F10 for the menus. Enter opens the selected package, F5 reads the list again,
  Ctrl+N starts a new package, Ctrl+F searches, and Esc goes back to the list.
- **Help (F1)** opens this manual at the page you are on, or at the message on the screen, also one under a field. It can be searched, and also holds
  the [messages and fixes](messages.md), the [exit codes](exit-codes.md) and a [glossary](glossary.md).

## The checklist
**Checklist**, above the list and in the View menu, shows every package on one line with a box to tick. Tick one, a few or all of them, then
choose what to do with them.

- **The columns:** the newer installer in `Intake`, the build in `Generated`, the live version in `Built`, the status, whether the files for
  Intune and the rules for BMC are made, and how far BMC's checksum is. To the right are the type, who published and approved it and when,
  and which packages need each other.
- **The buttons** say for how many of the ticked packages they work. **Update** builds with the newer installer in `Intake`, **Rebuild**
  renews the wrapper, and **Publish** makes the build in `Generated` live. A build that is the same as a published version is left
  out. **Intune files** and **BMC rules** use the answers that are saved for
  each package. **Change status** and **Export choices** do the same as in the list.
- **Nothing starts at once.** A page first shows what will be done, and which ticked packages are left out and why. Only Export choices
  starts when you have chosen a folder, and it never replaces a file.
- **The ticks stay** after the work, so you can build, test and then publish the same ones. They also stay when the search hides a line,
  and the text beside **Tick all that are shown** says how many are hidden.
- **Plugins** that work on selected packages get the ticked ones here.
- **Show** has the ones with a newer installer, ready to publish, or without files for Intune, rules for BMC or a download address.
- **By keyboard:** the space bar ticks the selected lines. Hold Shift to select more.
- **`Intake` is searched** when the checklist opens and with F5. With large installers that takes a while, and the column fills line by line.

## Steps
**New package** starts at step 1. **Edit** opens a package that is there already and starts at step 2, with every choice filled
in. Editing never changes the version you opened: you get a new build in `Generated`. **Cancel** goes back to the list.

1. **Choose an installer:** an MSI, an EXE or a folder. You can also drop it on the window, here or on the list. When a folder
   holds more than one installer, you can choose the file that starts the install. The next step says which one was taken, and
   Back brings you to the choice. Everything in the folder goes into the package. **Existing package**, above it, is for a package
   you made before. Choose one to see its versions, its installer, where to get it and its notes. Then choose a newer installer to
   update it, or take the one that the page offers from `Intake`. A build in `Generated` goes before the live version: the update
   keeps the choices of that build, and the page names the choices that the live version has and this one hasn't. Leave the installer empty to open the package as it is, to change or
   check its choices. For a new package you choose below it how the package is used:
   - **With the wrapper**, for installers. This is the usual choice.
   - **Without it**, for scripts that do everything themselves. The files go in exactly as they are, and steps 3 and 4 are skipped.
     There is no dry run, no log and no check after the install, unless your scripts do that.
   - **A tool for packagers**, such as the program that makes `.intunewin` files. It goes under the type Tools, gets the same
     versions and archive, and is never deployed.

   **Template** is a saved set of choices that fills in the type and steps 3 and 4. See [templates](#templates).
2. **Check what was found:** the app's name, version, package name and type. Each one says where it came from. A blue **MSI**
   box means that the EXE holds an MSI, and lets you choose which of the two to run. When the EXE also holds a patch (`.msp`) for that
   MSI, as Adobe's do, the version is the patch's, and the package installs both. If the page says that the version may be too low,
   install it once on a test PC and enter the version that Windows lists. Below that is **Where to get it**, see
   [the download address](#where-to-get-the-next-installer).
3. **Install and uninstall:** for an EXE, first whether it is an installer, or
   [a program that needs none](#a-program-without-an-installer). For an installer: silent arguments, or properties for an MSI. **Show what this installer accepts** lists them.
   For Adobe Acrobat and Reader there is a box to accept the license for every user. Tick it only when your organization agrees with it.
   **Install as the signed-in user** is for an app that belongs to one person, in that person's own folder. BMC and Intune still
   run the package as SYSTEM. See [how it works](command-line.md#install-as-the-signed-in-user).
   Transforms (`.mst` files) in the folder of the MSI can be ticked here. The ones that a `setup.ini` names are ticked already.
   **Help me write this** writes the uninstall name for you: type the app's name or pick an app on this PC, choose what to find,
   and try a name. The package also detects the app with that name.
4. **Choose options:** a desktop shortcut (which program, whose desktop, its name), another way to detect the app, whether to
   wait while it is open, repair, the time limit, and what the PC needs first.
   - **Open app and repair:** tick the app itself or name its programs, choose whether a presentation, a call or a low battery
     counts too, and how long the package waits. See [how it works](command-line.md#when-somebody-has-the-app-open).
   - **Limits and checks:** the time limit, the free disk space, and whether a pending restart stops the install. See
     [before the install](command-line.md#before-the-install).
   - **Updates:** whether the package turns off the app's own updates, Group Policy does that, the app has no updater, or it keeps
     updating itself, and why. Off is chosen when the tool knows how. See
     [the app's own updates](command-line.md#the-apps-own-updates).

   On the Detection tab you can also have the install skipped when this version or a newer one is there already, and name
   more files or registry keys that must be there too. The app then counts as installed only when all of them are true.
   For a folder there is a tab **Secret files**: name files such as `credentials.xml`, and the package removes them from the PC
   after each real run, also when it failed. They stay when nothing was changed and the package has to be tried again later, for
   example because the app was open. From the start of a run, only administrators can read them on the PC. An app that installs
   as the signed-in user is different: that user can read them until the run ends. They also stay readable in your Packages folder, on
   the BMC server and in what Intune and BMC keep on the PC.
   The tab **Extra steps** holds what some packages need around the installer. Each step is optional:
   - **Remove older versions before the install.** Most installers do this by themselves. If the new version then fails to
     install, the PC has none.
   - **Your own scripts,** PowerShell only, before or after the install or uninstall. The package gets a copy. They run as SYSTEM,
     must not ask anything, and return 0 when all went well. They can ask for the action, the version and the signed-in user.
   - **Firewall rules,** which the uninstall removes again. They are added right after the install, or before it when you tick
     **Add the rules before the install**. If the install then fails, the package takes the new rules away again.
     A path can hold `{version}`, and start with a folder of the signed-in user such as `%LOCALAPPDATA%`.
     **Replace other rules for the same programs** also removes the rules that Windows made when a program asked to get through.
     For a user without administrator rights they block it, and they win over yours.

   [The command line's page](command-line.md#extra-steps) says how to write the lines, and what happens when a step fails.
5. **Review your choices:** nothing is made until you press **Build package**.

## Templates
A template is a saved set of choices for new packages. It fills in the next steps, and you can still change everything. A package
takes a copy, so changing a template later changes no package. The README and Find in the list name the template of a package.

- **Standard** comes with the tool: the package waits up to 60 minutes while the app is open, checks the disk space, turns off the
  app's own updates when it knows how, and adds no desktop shortcut.
- **Make one:** select a package in the list and choose **Save as template** in the menu Package. Untick what you don't want in it.
  Save it as Standard to change what Standard does.
- **Never in it:** names, versions, files, detection, firewall rules, arguments and hidden values. Your own scripts are copied as
  they are, so make sure that no password is in them.
- **Answers for Intune and BMC** in a template, such as the owner and the groups, go to the package once you publish it. What you
  entered for that package yourself stays.
- **For everybody:** templates are in the folder `Templates` of your Packages folder. **Templates** in the menu Tools shows what is
  in them, and sets which one new packages start with. To remove one, delete its folder.

## The virus scan
Each time the tool builds a package, Microsoft Defender on your own PC looks at all its files. No file leaves the PC, and Defender
only reports: it deletes nothing. This also happens on the command line, and when you build several packages.

- **It takes time:** about two minutes for an installer of 766 MB. The window says when Defender is at work.
- **A threat** stops the build. There is no way to go on, and an earlier build stays as it was. An answer that the tool can't read
  counts as a threat too.
- **Nothing found:** the package's record keeps the date and Defender's version, and the page Publish shows them.
- **Not scanned,** for example because your PC uses another antivirus: you get a warning, and the record keeps that. You decide
  whether you trust the files before you publish.
- **Publish** scans again when the last scan is more than 7 days old or didn't work, because Defender learns new threats.

When your Packages folder is on a share, the tool scans a copy in your Temp folder and removes it afterwards. That takes longer and
needs room for it. Defender also writes the paths of the files to `MpCmdRun.log` in your Temp folder. A clean scan is no proof: also get installers from their maker, and look at **Signed by**.

## Test in Windows Sandbox
Windows Sandbox is a clean copy of Windows that forgets everything when you close it. It is optional. Windows Pro, Enterprise
and Education have it, and an administrator turns it on once under "Turn Windows features on or off".
⚠ The test itself was tried in a real sandbox, but not yet from the wizard.

- **Package > Test** installs the selected package there, checks that it is detected, repairs it when that is allowed, removes it
  and checks that it is gone. You see each exit code and the name and version that Windows lists. Use that name when it differs
  from the one in the package. The sandbox stays open, so you can look around.
- **Tools > Ask an installer for its help** starts an EXE there with `/?`, `/help`, `-h` and `--help`, and shows the text it
  prints or shows. An installer may ignore that and start to install, so this never happens on your own PC.
- The sandbox has no network, and it can only write its results. It runs as an administrator and not as SYSTEM, as BMC and
  Intune do. So a test on a real test PC is still needed.

## Publish, and go back
Test a build on a test PC first. Then select it in the list and press **Publish**. It moves to
`Built\<Type>\<Name>\Current`, which BMC and Intune use, and a copy goes to `Archive`. Every version stays there, with who
published it, when, and your note. A build that is the same as a published version can't be published again. Two builds of version 1.2.3 are kept as `1.2.3-b1` and `1.2.3-b2`.

To go back, select the live package, pick the past version under the list and press **Make live**. When something goes wrong halfway, for example
because a program has a file open, the version that was live stays live. Only one person at a time can publish a package.

While you have a package open, nobody else can build or publish it. They can still look at it, and the wizard tells them who
is changing it, and on which PC. This ends when you go back to the list or close the window, also after a crash.

When two people save the same notes or the same answers for Intune and BMC, the first one wins. The second one is told to open them again, so
nobody's text disappears without a word. When your PC loses the connection to the Packages folder while you have a package open, open the package
again. The tool refuses to build or publish it before that, because somebody else may have changed it. A colleague can change the package up to
about 3 minutes after your PC was cut off, when Windows on the PC with the share gives it free.

## Where to get the next installer
Step 2 has two optional fields, **Download address** and **How to get it**, for example which of the downloads to take. They are
saved with the package when you build it, so nobody has to search for the page again. An empty field never stops a build.

- **When you update the package,** step 1 and the page for a newer installer show both. **Open** starts your browser at a web address, and
  **Copy** copies any address, also a folder such as a share.
- **The wizard never goes to the address itself.** It doesn't download anything and doesn't check for new versions there.
- **Which packages have none?** In [the checklist](#the-checklist), choose **No download address** at **Show**. Select one, and
  **Notes** in the Package menu lets you add it there.
- **To change them without a build,** use **Notes** in the Package menu. When a colleague saved another address while you had the
  package open, theirs stays, and the last page says so.
- Never enter a password, or an address with a key in it. Everyone who can read your Packages folder can read these fields.

## Notes, export and import
- **Notes**, in the Package menu, keeps the download address, how to get the installer, the latest version you know of, and your notes. They belong to
  the package and not to one version, so saving them needs no new build. When the latest version is newer than the package, the
  list says that it is out.
- **Export choices**, in the File menu, saves everything you chose for a package in a file, without the installer.
- **Import choices** reads that file, here or on another PC. Then you choose the installer, and the usual steps open with every
  choice filled in. The file is plain text, so check it before you share it. Your own scripts aren't in it: the tab Extra steps
  names them until you add each one again, with the same file name.

## A program without an installer
Some programs are only an EXE, such as the Sysinternals tools. Choose **Copy it to the PC, because it needs no installer** on step 3.
For a Sysinternals tool that is chosen already. The package then copies the program to a folder in `%ProgramFiles%`, lists it in
Windows with its version, finds it by that, and removes the folder with the uninstall. While somebody runs the program, nothing
changes and the package returns 70027.

- **One program:** choose its EXE on step 1.
- **Several in one folder,** such as the whole Sysinternals Suite: extract the ZIP first and choose the folder. Then choose any of the EXE files
  as the main one. On step 2, enter a name for the whole, such as Sysinternals Suite, and a version. The suite has none
  of its own, so use the date of the download, such as 2026.12.15.
- **Put the folder in the PATH** when people or scripts start the program by its name.
- **Accept the license for every user of the PC** is only there for the Sysinternals tools. Without it, each user is asked once,
  and a script that starts a tool as SYSTEM waits for an answer that never comes. Tick it only when your organization agrees with
  [Microsoft's license](https://learn.microsoft.com/en-us/sysinternals/license-faq).
  It covers every tool that was tried, 75 of them. ⚠ notmyfault, livekd, cpustres and testlimit were not. Before a script uses one of
  those as SYSTEM, try it as SYSTEM on a test PC.
- **A newer version:** use Update as for any other package. The old files go away when the new ones are complete.

**Sysmon** installs a service, so choose **Run this file as an installer** for it, with its own commands. ⚠ Not tried yet.
Security software may stop some of these tools, such as PsExec, so ask the people who look after it first.
[Decision 0008](decisions/0008-copy-programs-without-an-installer.md) has the reasons.

## Add to Intake
**Add to Intake**, in the File menu, copies an installer, or a whole folder with one, into `Intake`. You name the folder that it gets
there. The original stays where it is, and an existing name is never overwritten. Then the wizard asks whether to make a package
from it now.

## Use a newer installer
Put the new installer in `Intake`, or anywhere else. Select the package in the list and press **Update**. The page lists
the files in `Intake` that are named like the old installer, with their versions. After you choose one, the usual steps open with
what you entered before. That is what you entered for the line you selected. The review says so under **Started from**, and names
the choices that are different in the package's other build. The app's name, version and product code are read from the new installer, and the page shows what the
name and version were.

A warning says when something needs a look first, such as another signer, an older version, a new major version, a path you
entered that has the old version in it, or an MSI property that the new MSI no longer has. An installer whose signature is not valid is refused. The live version stays live until
you publish the new build.

To update more than one, choose **Find newer installers in Intake** in the Tools menu. It lists each package that has a newer installer in `Intake`,
with the build whose choices it keeps (the one in `Generated`, or else the live version) and with anything that needs a look. Only the ones without a question are ticked. Ticking another one means that it is all right, also
when it replaces a build in `Generated`. An installer whose signature is not valid can't be ticked.

**Find newer installers in a folder**, in the Tools menu, looks somewhere else, such as in your downloads:

1. Choose the folder. The wizard remembers it. It also looks in the folders directly in it, but not deeper.
2. Tick what to use. A file is listed when it is named like the installer that a package has now, with any version. One that
   `Intake` has already is only counted.
3. The wizard copies them to `Intake`. The older installers of these packages move to `Intake Replaced`, beside `Intake`. The files in
   the folder you chose stay there. A newer version that is in `Intake` stays too, and when `Intake` has the very same file already,
   that one is used.
4. Choose **Update** to open the checklist with these packages ticked, or Cancel to do that later.

**Put older installers back**, in the Tools menu, undoes that, also after days. The older ones go back to `Intake`, and the newer ones
wait in `Intake Replaced`. The tool never empties that folder. When you need the space, delete folders in it yourself. An installer
without a number in its name, such as `setup.exe`, only makes room when it is the very file that the package was made from.

## Build it again
**Rebuild**, in the Package menu, makes the same package again with this version's wrapper: the same installer and the same
choices. You get a new build in `Generated`, to test and publish.

- **Use Rebuild, not Update, when only the wrapper is newer.** Update stops when you give it the installer that the package
  already has.
- **PCs that already have the app** only get what the new build does differently when the install runs there again. With Intune it
  doesn't by itself, because detection finds the app. An install also changes nothing when the package skips PCs that have the
  app.
- **Packages built before wrapper 0.6.1 with a shortcut on each user's own desktop** need this. Their shortcut only reached the
  user who was signed in during the install. The new build repairs that, also for users who sign in later.
- **Packages for Notepad++ from before 2027** can say 8.71 where Windows lists 8.7.1. Building them again corrects the version. If you
  entered such a number as the oldest version that counts, correct it yourself: open the package and look at Detection.

## Intune
Select a live package in the list and press **Intune**. The tabs hold what Intune asks for. Names, commands, detection and
return codes come from the package, so you only fill in what you want to be different.

- **Make files** puts a folder beside the live package with the `.intunewin` file and `Intune.json`, which holds every value to
  enter in Intune. **Save only** keeps your answers without making files.
- **Extra rules** decide whether a PC gets the app: a file, a registry key, or what a script of yours writes. The wizard keeps a
  copy of the script and the logo with the package. It doesn't run the script yet, so try it on a test PC first.
- **All packages,** the last tab, holds what every package uses without a value of its own, such as the owner. It counts for every
  packager.
- **Groups** are on the tab Apps and groups. Press **Add a group**, and **Settings** for what Intune keeps for each group: a filter,
  messages, the start, the deadline and the time before a restart. Nothing is assigned until someone enters them in Intune, or a
  later plugin does.
- **Replaces its own older version,** on the same tab, is off. Each version becomes its own app in Intune. Turn it on to let the new
  app replace the old one. It counts for the next versions too.
- **Check the times for a new version.** They stay like every other answer. Make files warns about a time that has passed.
- **It needs Microsoft's packing tool.** Package it once as a tool for packagers and publish it
  ([how](command-line.md#make-the-files-for-intune)).
- **The next version keeps your answers.** After you publish it, press **Intune** again to make its files. Empty an entry to go
  back to what the package says.
- **In Intune,** compare the install and uninstall commands before you save. They must start `Invoke-Package.ps1`, unless the
  package has no wrapper.

⚠ The files have not been uploaded to Intune yet.

## BMC
Choose a live package in the list and press **BMC**. BMC packs the package itself, and its rules need the checksum of what it
packed. So this goes in two rounds:

1. Press **Make rules**. It asks for the checksum. Then publish the package in BMC.
2. When the [checksum script](command-line.md#make-the-rules-for-bmc) has found it, press **BMC** and **Make rules** again. That
   makes one rule for Install, Uninstall and Detect each. The result page says how to import them.

- **Folders for all packages** holds the two folders that every packager shares. Set them once.
- **What you fill in here** is the same as on the Intune page: more arguments, more return codes and the packages that this one
  needs. BMC gets those as a list of links to add by hand.
- **Check again** looks for the checksum without leaving the page.

⚠ No rule has been imported in BMC yet.

## Settings
**Settings** holds the Packages folder and 7-Zip, which is optional ([dependencies](dependencies.md)). The first start asks for
the Packages folder. Settings and logs are in `%LOCALAPPDATA%\Packager`, and the command line uses the same ones.

## Plugins
A plugin adds items to the menus **Plugins** and **Package > Plugins**, and pages of its own. An administrator approves each one on this
PC first. **Plugins > Manage plugins** lists them:

- **The tick** shows a plugin in your own menus or hides it. **Settings** holds its settings. Some count for everybody, and the
  text under the field says so.
- **Red text** says why a plugin is not used, for example because its files changed.
- Under the plugins are Intune and BMC, which are part of the tool, each with what it still needs. **Clear the tick of a system that you
  don't use.** See [below](#hide-intune-or-bmc).

Some plugins show a table, such as **Metrics**. Type in **Find** to search it, choose a number on top to see only its rows, and select a
row to read more about it. **Save for Excel** writes the rows that you see to a file for Excel. Numbers in it are as old as the page says.

A page of a plugin says at the bottom which plugin it is from. **Stop** ends the plugin. During
Microsoft's sign-in that can take up to 5 seconds, so that its window closes first. If it doesn't, the message says so. If one is in the way, start
`PackagerWizard.exe --no-plugins`. How to approve or write one: [plugins](plugins.md).

## Hide Intune or BMC
**Settings > Deployment systems** opens the same page as Manage plugins. Without its tick, a system disappears for you:

- its button and menu item, its columns, its choice under Show and its tab in Organization defaults
- its fields and texts in the steps, such as the hours between two tries for BMC
- its warnings, such as an old checksum. The list is also faster without BMC, because nobody looks for checksums.

**Only hidden:** what was entered stays saved, and it is back when you set the tick again. Files that were made already stay in `Built`. It is your
own choice, so other packagers still see both. Saving the values for all packages doesn't change those of a hidden system.

**Plugins** follow your choice too, also when you start them with `packager plugin run`: Metrics shows no column or number for a hidden system. A
report that others read says what it leaves out, and the totals that everybody shares still count both.

**The same as before:** all other commands of the command line still do everything for both. The README of a package and some messages can still name a hidden
system. Values that are only on the Intune page, such as the description, can't be changed while Intune is hidden.

## Hidden values
Some installers need a password or key. **Tools > Secret files** puts one beside the installer, hidden from a casual look.
⚠ It hides the value and does not protect it, because the key is in the package too: anybody who can read the package can get
the value. Use it only where nothing better works ([decision 0003](decisions/0003-hide-values-in-packages.md)).

1. Choose the folder with the installer, give the value a name, and type it or choose a text file. **Hide the value** makes two
   files in that folder: `Secrets.json` with the values and `Secrets.key`.
2. **Copy lines for a script** gives the lines that read the value. Paste them into a PowerShell script of your own. Keep that
   script, and any file with the plain value, outside the folder.
3. Make a package of the **folder**, and add the script on the tab Extra steps. It has to run with the install, before or after.

- **On the PC,** the package removes both files after each real run. So an uninstall can't read the value, and to install again
  on the same PC, the package has to be sent again.
- **With BMC,** such a package goes to a second folder that users can't open. The page Prepare for BMC shows it, with the box
  **Put it in the folder that users can't open** on the tab Program. An app that installs as the signed-in user can't go there,
  because that user has to read the package. The page says so.
- **The tool never shows a value.** **Test that they open** only says whether the key fits. To change a value, hide a new one with
  the same name. To remove all of them, delete the two files.

## Organization defaults
**Settings > Organization defaults** holds what every package uses without a value of its own: for Intune the owner, categories,
scope tags, oldest Windows and the Company Portal choices, and for BMC the three folders. The same values are on the last tabs of
the pages for Intune and BMC. They are kept in the Packages folder, so they count for every packager. Files that were made
already don't change until you make them again.

## Test it
On a test PC, about 15 minutes. No administrator rights are needed until part 3.

1. **First start.** Unzip the tool, open `PackagerWizard.exe`, and choose a folder for your packages. Expect "Settings saved".
2. **Notepad++.** Get the [installer](https://github.com/notepad-plus-plus/notepad-plus-plus/releases/download/v8.9.9.1/npp.8.9.9.1.Installer.x64.exe)
   and choose it. Change the package name to `NotepadPlusPlus.Editor`. In the options, tick the desktop
   shortcut and leave the rest as it is. Build it. Expect "Success", and **Open folder** shows the package.
3. **Install it.** Follow parts 2 and 3 of the [SYSTEM window test](system-test.md) with this package. The shortcut now comes
   with every install.
4. **Publish it.** Choose it in the list and publish it. Open it again, change something, build and publish. Then make the
   first version live again. Expect the matching version in `Current` each time.
5. **Update it.** When there is a newer Notepad++ installer, put it in `Intake` and press **Update**. Expect your shortcut and package
   name to be filled in, and the new version.
6. **Prepare it for Intune.** Package and publish Microsoft's packing tool, press **Intune** and make the files. Expect a folder
   that ends in `_intune` beside the live package.
7. **Your own installers.** Choose one that is hard to package by hand. Look for anything missing, wrong or unclear.
8. **How it looks.** Try Light and Dark, 150% scaling, and one round with only the keyboard: Tab, Space, Enter and Esc.

When something goes wrong, use **Copy details** on the result page, or **Open log**. Leave out names of people, PCs and servers.

## Exit codes
| Code | Meaning |
|---|---|
| 0 | Done, or closed before anything was built |
| 2 | The last package could not be built or published, or the wizard could not open. The message says why |
