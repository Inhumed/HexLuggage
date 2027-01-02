# Glossary

| Word | Meaning |
|---|---|
| Archive | The folder with every published version of a package. Nothing in it is ever changed |
| Arguments | Words behind a command that change what it does, such as `/S` for a silent install |
| Attention | A mark in the list that something is worth a look. The text under the list says what |
| BMC | BMC Client Management, one of the two systems that install packages on PCs |
| Build | A package in `Generated`. It is there to be tested, and nobody else uses it yet |
| Checksum | A short code made from a file. When it is different, the file is different. BMC's rules need the one of the zip that BMC makes |
| Closed folder | The second folder that BMC puts packages in. Only administrators can open it, so it is for packages with a secret |
| Dependency | Another package that has to be installed first |
| Detection | How the package finds out whether the app is on the PC: by its name in Windows, its product code, or a file |
| Dry run | A run that changes nothing and only logs what it would do. A package does this unless the command has `-Execute` |
| Intake | The folder for installers that no package was made from yet |
| Intake Replaced | The folder for older installers that made room for newer ones in Intake. They can be put back |
| Intune | Microsoft Intune, one of the two systems that install packages on PCs |
| Live | The version of a package that BMC and Intune get. It is in the folder `Current` |
| Operational rule | What BMC calls the thing that runs a command on a PC. The tool makes one for each action |
| MSI | An installer file that Windows itself can install, remove and repair. An EXE can hold one |
| Plugin | A program or script that adds items and pages to this tool. An administrator approves each version |
| Product code | A code in braces that Windows gives an app from an MSI. Every version usually has a new one |
| Property | A setting for an MSI, written as `NAME=value` |
| Publish | To make a tested build the live version |
| Regular expression | A search text with signs that mean something. `^` is the start of the name and `$` is the end |
| Repair | To let Windows Installer put back files of an app that are missing or damaged |
| Restart code | 1641 or 3010. The install worked, and the PC has to restart |
| Roll back | To make an earlier version the live one again |
| Signature | The maker's proof that a file is theirs and was not changed |
| Status | Published, Validated, Deployed or Legacy. It says how far a live version is, and changes nothing in the package |
| SYSTEM | The account that Windows itself uses. BMC and Intune run packages with it |
| Transform | An `.mst` file with changes for an MSI |
| Wrapper | `Invoke-Package.ps1`, the script in every package that runs the installer, checks the result and keeps a log |
