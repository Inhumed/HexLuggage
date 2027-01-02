# Messages and fixes

What the tool can say, why, and what to do. A part that is different each time is written as …. The text under a message often
says more, and the log has all of it (Open log folder in the Help menu).

## The Packages folder and the settings
| Message | Why, and what to do |
|---|---|
| Your Packages folder can't be used | The folder was moved, the drive or share is not connected, or you have no rights to it. Connect it, or choose the folder in Settings |
| The Packages folder is not there | The same. The message has the full path |
| This is not a Packages folder | `Packages.json` or one of the folders Intake, Generated and Built is missing. Choose the right folder, or a new one |
| The folder already holds other files | The tool never mixes packages with other files. Choose a new or empty folder |
| A newer version of this tool uses this Packages folder | A colleague has a newer tool. Get the same version |
| Your settings file is damaged | Choose the Packages folder again. That writes a new file |
| The folder is not there any more | Somebody moved or removed it since the list was read. Press F5 |
| Your packages could not be listed | Usually the drive or share went away. Connect it and press F5 |

## Reading an installer
| Message | Why, and what to do |
|---|---|
| The installer can't be read | It may be damaged or still downloading. Get it again from its maker |
| … is not an MSI or an EXE. | Extract a zip first and choose the folder. For scripts, choose Without it on the first step |
| … is a patch, which only works together with its MSI. | Put the patch (`.msp`) and the MSI of the same program in one folder, and choose that folder. The package then installs both |
| The folder has no MSI or EXE | Choose the folder that has the installer itself. For scripts, choose Without it |
| This folder holds more than one installer | Choose the file that starts the install. All files go into the package |
| The MSI needs …, which is not beside it. | The install needs more files than this one. Choose the whole folder |
| The signature is not valid | The file was changed or damaged. Don't use it, and get it again from its maker |
| The arguments could not be read | Look on the maker's website for "silent install", and enter them yourself |

## Making a package
| Message | Why, and what to do |
|---|---|
| Check the tab … | An entry on that tab needs a change. The text under the field says what |
| The package would not work | The settings were checked and one is not right. The text says which |
| The package can't be made like this | Two choices don't go together. The text says which |
| The tool doesn't know how to turn off this app's updates | There is no rule for the app. Choose another answer, or [add a rule](command-line.md#the-apps-own-updates) |
| A rule was left out. … | A file in the folder Updaters of your Packages folder can't be used. The text names the file and what is wrong |
| The template … can't be used. | Its files in the folder Templates of your Packages folder were changed by hand, or a newer tool made it. The text says what is wrong. The other templates still work |
| The templates could not be listed | Usually the drive or share went away. Connect it and start the new package again |
| New packages should start with the template … | Somebody removed or renamed it. Choose another one in the menu Tools under Templates |
| … can't be a template | Only a package with the wrapper has choices for a template |
| The template was not saved | There is one with that name, or you have no rights to the Packages folder. The text says which |
| The choice was not saved | You may have no rights to `Packages.json`, or a colleague was saving at the same moment. Try again |
| The silent install arguments are not known for this installer | Look on the maker's website, or use Find arguments in the Tools menu |
| Nothing shows how to detect this app | Enter a file of the app on the Detection tab, or its name for the uninstall |
| The name must look like Publisher.Product | Use letters, digits and one dot, such as Google.Chrome |
| … wasn't built | The text says why. An earlier build is still there |
| … is changing … right now | That person has the package open on that PC. Wait, or ask them to go back to the list |
| The connection to the Packages folder was cut off for a while | Somebody else may have changed the package in the meantime. Open it again and look, then build or publish it |
| Files changed after this package was built | Somebody changed files by hand. Building it again accepts them. When nobody did it on purpose, build from the original installer |
| Look at this before you go on | The new installer is different in a way that can matter, such as another signer. Go on only when you know why |
| Microsoft Defender found a threat: … | Nothing was built or published. Don't use the files. Delete them, get them again from the maker, and tell your security team |
| Microsoft Defender may have found a threat: … | Its answer was neither clear nor an error. Nothing was built or published. Scan the files with Windows Security, and ask your security team when you are not sure |
| Microsoft Defender didn't scan these files: … | Another antivirus is in use, Defender is turned off, or the scan went wrong. The text says which. The package is made anyway. Publish tries again. See [the virus scan](wizard.md#the-virus-scan) |
| This file doesn't say whether it can install for one user. | It is an Inno Setup installer. When it is made for the whole PC, it asks for an administrator after it has started, and the install as the signed-in user fails. Get the user installer from its maker |
| You can look, but not change this package | A colleague has it open. The text says who. Open it again later |
| Something unexpected went wrong | A fault in the tool. Send the log to the packaging team |

## Under a field
| Message | Why, and what to do |
|---|---|
| Use up to 50 letters, digits, spaces and hyphens | The name of a template is also the name of its folder |
| Enter why the app keeps updating itself | The reason goes in the package's README, for whoever looks at it later |
| Enter the arguments that make this installer silent | The tool doesn't know this kind of installer. Press the button that shows what the installer accepts, or look on the maker's website for "silent install". When it needs none, tick the box under the field |
| Enter a name, such as Google.Chrome | The maker, a dot and the app. The folder and the package get this name |
| Use Publisher.Product, with only letters, digits and hyphens | The maker, a dot and the app, such as Google.Chrome. The folder and the package get this name |
| This line is not NAME=value | Each line is one MSI property, such as ALLUSERS=1. Put no spaces before the = |
| Enter how the app's name starts | The uninstall looks for this name in Windows. The button Help me write this makes it for you |
| This would match every app | The uninstall could remove other apps, so more of the name is needed. The button Help me write this makes it for you |
| This pattern is too slow to use | Take out signs such as * and + that follow each other. The button Help me write this makes a simple one |
| This is not a valid regular expression | Signs such as ( and + have a meaning of their own here. The button Help me write this puts the \ in for you |
| The folder has no file | Write the path from the folder you chose on the first step, and not a full path |
| Use names as Task Manager shows them | On the PC with the app, open Task Manager, Details. The first column has the names |
| Use a folder in Program Files | The program is copied there, because only administrators can change files in it. Any folder below it is fine |
| Use Allow or Block, in or out | A firewall rule starts with these two words. After them come ports such as `TCP 8080`, the path of a program, or both |
| Ports are numbers from 1 to 65535 | Put a comma between several ports and a hyphen in a range, such as `80,443` or `5000-5010` |
| This rule is there twice | Remove one of the two lines |
| Use Before or After | A script's line starts with one of these words. After it come install, uninstall or both, and then the script's path |
| Only PowerShell scripts (.ps1) can be used | Start another program or a `.cmd` file from a small script of your own |
| Another script has the same file name | All scripts go into one folder of the package, so rename one of them |
| There is no such file. Enter its full path | Press the button Add a script. Choices that were imported hold only the script's name, so choose the script again |
| Use only letters, digits, dots, hyphens and underscores | The name of a hidden value, such as ServicePassword. No spaces |
| The two are not the same | A hidden value is never shown, so it is entered twice. Type both again |
| There is no such folder | Choose the folder that holds the installer, and not the installer itself |
| Enter a whole number from 1 to 1440 | The time limit is in minutes. 1440 is a day |
| Enter the minutes to wait | With 0 the package gives up at once. Longer waits don't fit in the day that Intune allows |
| Enter the hours between two tries | For BMC's schedule. For one try, clear the box Try again later |
| Enter the days to keep trying | For BMC's schedule: its end date |
| The package itself waits | Otherwise BMC would start the package again while it still waits |
| Enter the free space in MB, or 0 for no check | A whole number without a unit, such as 800 |
| This package waits up to | Intune would stop the package during the wait. Enter more minutes on the tab Program, or make the wait shorter and publish the package again |
| Use two to four numbers with dots between them | Leave out letters and words such as beta |
| Choose the file 7z.exe in the folder of 7-Zip | It is usually in `C:\Program Files\7-Zip`. Without 7-Zip, clear the box above the field. The tool then says so when it can't look inside an EXE |

## Publishing and the list
| Message | Why, and what to do |
|---|---|
| … can't be opened | A file of the package is missing or damaged. For a live version, make a past version live again. For a build, build it again from its installer |
| … can't be published | The record of the package can't be read. The text says why |
| The live version of … didn't change | A program may have a file open, or the build is damaged. Fix it and publish again. Everybody still gets the old version |
| A program may have this open, or a file in it | Nothing was replaced. Close the file, for example in an editor or a command window in that folder, and try again. If it stays, you may not be allowed to change files there |
| This build is already published as | Nothing changed since that version. Roll back to it to use it again |
| There is nothing new to publish | The build is the same as a published version. If the text names a past version, select that one to make it live again |
| This build is not in Generated any more | A colleague published it. Press F5 |
| The files of … are not there any more | While you had the package open, your connection was cut off and a colleague published it, or it still is cut off. Go back to the list and open it again |
| There is no status that fits all of them | Select packages that have the same status now |
| Files changed or are missing | A package is not what was built. Make another version live again, or publish a new build |
| The packages could not be checked | Usually the drive or share went away. Connect it and try again |
| The versions of … could not be listed | The record of the package can't be read. Restore `Record.json` from a backup |
| The record of this package is damaged | Restore `Record.json` from a backup. The versions themselves are in Archive |
| The record of the earlier versions is missing | The same. Nothing was published, because a new record would forget those versions |
| Archive has a version that no record names | An earlier publish was probably cut off. The version in the text can't be made live again. If you need it, restore `Record.json` from a backup |
| The status was not changed | A colleague published another version or changed the status. The text says which |
| This package is not here any more | It was renamed or removed since you opened it last |
| Choose at least one package | Tick the packages to build, then press the button again |

## Notes, choices and Intake
| Message | Why, and what to do |
|---|---|
| The details were not saved | A colleague changed them while you had them open. Open them again and enter your change |
| The saved details can't be read | `Details.json` was changed by hand. Saving replaces it |
| The choices were not saved | You may have no rights to that folder. Choose another one |
| These choices can't be used | The file was not made by Export choices, or it was changed |
| Scripts are missing | A file with choices names your scripts but doesn't hold them. Add them again on the tab Extra steps, each with the same file name. Without them the package is built, but they don't run |
| Intake already has | A file or folder with this name is there already, and nothing is ever overwritten. Choose another name, or move that one away |
| It was not added to Intake | The text says why. Nothing stayed behind in Intake, and the original is where it was |
| The folder could not be searched | You may have no rights to it, or it is on a drive that isn't connected |
| No installer was copied | The text says why for each one. Intake is as it was |
| Some installers were not copied | The text says which and why. For those, Intake is as it was. The others are ready to update |
| Intake Replaced could not be read | You may have no rights to it, or the drive or share went away |
| Some older installers can't be put back here | A `Swap.json` in Intake Replaced is damaged. The text says which. Move the installers in that folder back to Intake by hand, then remove the folder. The others in the list still work |
| Intake could not be searched | You may have no rights to Intake, or a file in it is still being copied |
| The activity could not be read | The record of a package can't be read. The text says which |
| The commands were not copied. Try again | Another program was using the clipboard |
| The value was not hidden | The text says why. When the key is gone, delete `Secrets.json` and hide the values again |
| Not every hidden value opens | `Secrets.json` or `Secrets.key` was changed, or they don't belong together. Hide the named values again |
| The hidden values can't be tested | One of the two files is missing or damaged. The text says which |
| The lines were not copied. Try again | Another program was using the clipboard |
| The address was not copied. Try again | Another program was using the clipboard |
| The address can't be opened | Windows has no browser set, or it didn't start. Copy the address and open it yourself |
| The commands were not copied | The package could not be read. The text says which file. Close the program that uses it, and try again |

## Plugins
| Message | Why, and what to do |
|---|---|
| The plugins could not be listed | The Packages folder can't be read now. The text says why |
| The plugin can't be used | It changed, was removed, or this tool runs as administrator. The text says which |
| The plugin did not finish | It stopped or answered in a way that the tool doesn't know. Send the log to its maker. What it did before that stays |
| Something has to change | The plugin can't go on with these entries. The text is from the plugin |
| changed after it was approved, so it is not used | Somebody or an update changed its files. An administrator approves it again after looking why |
| Plugins don't run while this tool has administrator rights | A plugin would get those rights too. Close the window and open it the normal way |
| Plugins are not used, because more people than administrators can change their folder | An administrator removes the folder and approves the plugins again |
| Only an administrator can … a plugin | Open Terminal with Run as administrator and give the same command there |
| These are not the files that you looked at | The plugin changed between `plugin show` and `plugin approve`. Look at it again |
| The plugin's settings could not be read | The Packages folder or your settings file can't be read now. The text says why |
| The table could not be saved | The file is open in Excel, or you have no rights to that folder. Close it or choose another name |
| … is damaged, or not a package for one app in Store format | Prepare an installer could not read the `.msix`. Download it again from the maker. A bundle (`.msixbundle`) is not accepted |
| The plugin's settings could not be saved | You may have no rights to the Packages folder, or a colleague is changing its settings. Try again |

## Windows Sandbox
| Message | Why, and what to do |
|---|---|
| Windows Sandbox can't be used now | It is turned off, open already, or not part of this Windows. The text says which. An administrator turns it on under "Turn Windows features on or off" |
| … failed the test in Windows Sandbox | The line that starts with Failed is the action that went wrong. **Open folder** has the logs of the package, and the [exit codes](exit-codes.md) say what the number means |
| … couldn't be tested | The test itself didn't start. The text says why |
| Windows Sandbox didn't finish | You closed it, or it waited too long. Look in its window for a question from the installer |
| … couldn't be asked | The installer didn't start. The text says why |
| … gave no help | It shows no text for `/?` and the like. Look on the website of its maker |

## Intune
| Message | Why, and what to do |
|---|---|
| Microsoft's packing tool is missing | Package `IntuneWinAppUtil.exe` once as a tool for packagers, and publish it. Your answers can be saved without it |
| The files for Intune can't be made | The packages with Microsoft's packing tool can't be read. Look at the type Tools in the list |
| The choices that the plugin made can't be used | The message below it says why, such as an installer that is gone. Correct it and start the plugin again |
| … can't be prepared for Intune | Publish the package first. A tool for packagers is never deployed |
| The answers were not saved | A colleague changed them while you had them open. Open the page again |
| The files were not made, but your answers are saved | The text says what is missing. Fix it and press Make files again |
| Intune takes … at most | The package is linked to too many other apps: 100 that it needs, or 10 that it replaces. The apps that those name count too. Shorten a list. At exactly that number the tool only warns, because Microsoft's pages don't agree whether the app itself counts |
| … are not counted for Intune's limit | A package in the list is not published or can't be read, so the tool doesn't know what it is linked to. Count those yourself |
| Time before a restart only works when | Intune gives no time before a restart that it leaves to the installer or never does. Change Restart on the tab Program, or untick the time for that group |
| Updating the older app by itself only works | Say which app this one replaces, on the tab Apps and groups, or untick it for that group |
| The time for … has passed | The start or deadline is in the past, most likely because the answers come from an earlier version. Enter a new time or empty it, unless you want it right away |
| This is the first version that was published here | Nothing is wrong. Your answer counts from the next version on. An older app that was made by hand in Intune has to be added there |
| For this package's own older version, use | The package names itself under "Replaces these packages". Remove it there and choose "Replaces its own older version" |
| This package is larger than 30 GB | Intune doesn't take that. Leave out files that the install doesn't need |
| Making the .intunewin file took longer than | The package is very large, or the PC is busy. Try again |

## BMC
| Message | Why, and what to do |
|---|---|
| … can't be prepared for BMC | Publish the package first. A tool for packagers is never deployed |
| The rules can't be made yet | The rules need the checksum of the zip that BMC makes. Publish the package in BMC, press Make rules once to ask for the checksum, wait for the script, and press Check again |
| No script has looked for checksums in this folder yet | `Update-BmcChecksum.ps1` has to run on a PC that can read BMC's package folder |
| The script that looks for checksums doesn't seem to run | Look at its scheduled task on that PC |
| The checksum could not be looked up | The folder to exchange checksums in can't be read. Check it on the tab Folders for all packages |
| A part of this package runs as the signed-in user, who can't open that folder | The app or a step installs as the signed-in user, who has to read the package. Clear the box on the tab Program, or let everything run as SYSTEM |
| Use another folder than the one for the other packages | The folder that users can't open has other permissions, so it can't be the install folder or be in it |
| The check for a presentation runs as the signed-in user | The package still installs. Use the normal folder when that check matters more |
| The values were not saved | You may have no rights to `Packages.json`, or a colleague was saving at the same moment. Try again |
| The values for all packages can't be shown | `Packages.json` in your Packages folder can't be read. The text says why |
| The folders were not saved | You may have no rights to `Packages.json`, or a colleague was saving at the same moment. Try again |
| The rules were not made, but your answers are saved | The text says what is missing. Fix it and press Make rules again |
