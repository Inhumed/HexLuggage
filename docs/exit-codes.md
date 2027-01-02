# Exit codes

What a package returns to BMC, Intune or the window where you started it. The last line of its log names the code and the step.

| Code | Meaning | What to do |
|---|---|---|
| 0 | Success. With Detect: the app is there | Nothing |
| 1 | Detect only: the app is not there | Nothing. That is an answer and not a failure |
| 1618 | Another install is running on the PC | Try again later. Intune does that by itself |
| 1641 | Success, and the installer started a restart | Nothing |
| 1707 | Success, in the words of some installers | Nothing |
| 3010 | Success, but the PC has to restart | Plan the restart |
| 70001 | `Package.json` is damaged or not complete | Send the package again. If it stays, build the package again |
| 70003 | The command has a wrong or misspelled argument | Compare it with Copy commands in the Package menu |
| 70005 | The account is no administrator. For an app in Store format, such as Teams, Detect needs one too | Run it as SYSTEM or as an administrator |
| 70006 | 64-bit PowerShell did not start | Check Windows PowerShell on that PC |
| 70007 | This package is running already on the PC | Wait, then try again |
| 70010 | A file of the package is missing or changed | Send the package again. In the tool, use Check packages for damage |
| 70014 | The package does not allow this action | Allow it, for example Repair, and build and publish the package again |
| 70020 | The install or uninstall itself worked, but a firewall rule failed, before or after it | Read the log, then run the same action again |
| 70021 | The install or uninstall itself worked, but another extra step failed, such as the shortcut | Read the log, then run the same action again |
| 70022 | The package needs a signed-in user, and nobody was signed in. Nothing was changed | Try again when somebody is |
| 70023 | The installer took longer than the time limit | Read the logs. Raise the limit on the tab Limits and checks if the installer is just slow |
| 70024 | It was a dry run, so nothing changed | Add `-Execute` for a real run |
| 70025 | The installer reported success, but the app was not found, or was still there after the uninstall | Read the log. After an install it lists the apps that are new in Windows since it began. If yours has another name there, enter that name for the uninstall, which the detection uses too. Else check the Detection tab |
| 70026 | The uninstall found more than one app, or an app without a known silent uninstall. Nothing was removed | Make the uninstall name more exact, or enter the uninstall arguments |
| 70027 | Somebody has the app open, and the package was told not to close it, or it copies a program that has no installer. Nothing was changed | Try again later. Intune does that by itself |
| 70028 | The signed-in user may not run the installer. It needs administrator rights, or that user can't open the package's files. Nothing was installed | Read the log. Use an installer that its maker offers for one user, or let the package install for the whole PC |
| 70029 | Somebody was busy, or the battery was low, until the package gave up. Nothing was changed | Try again later. Intune does that by itself |
| 70030 | The disk has less free space than the package asks for. Nothing was changed | Make room. The log names the drive and both numbers. If the package asks too much, change it on the tab Limits and checks |
| 70031 | Windows waits for a restart, and the package was told to stop then. Nothing was changed | Restart the PC. Intune then tries again by itself |
| 70032 | People without administrator rights can change the package, and it was told to stop then. The app was not touched | Read the log. It names who can change what. Let only administrators change the folder that holds the packages, then try again |
| 70099 | Something unexpected went wrong | Read the log. If it says too little, send it to the packaging team |

Any other code comes from the installer itself, unchanged. Its maker explains it. For an MSI, Microsoft does, such as 1603 for a
fatal error during the install. Then the log that ends in `-msi` says more.

When several things go wrong, a failed main step decides the code. After that a restart code comes first, then 70020, then 70021.
