# Prepare installers by rules

Some downloads need a few steps before they can be packaged. Adobe's has to be unpacked, and gets its monthly update from a second
file. The plugin **Prepare an installer** does those steps. What to do for each product is in a rule, a small JSON file.

Tried with Adobe's real files. ⚠ The rules for Microsoft's products are not tried yet with the real downloads, and nobody has
installed the results ([OI-040](open-items.md), [OI-044](open-items.md)).

## Use it
An administrator approves the plugin first: [approve one](plugins.md#approve-one), with the folder `Packager.PrepareInstaller`.
Install 7-Zip on this PC too, because Windows alone can't open every download.

1. Choose **Plugins > Prepare an installer**, and then one of these:
   - The download, an EXE or a `.zip`. Keep the name it was downloaded with.
   - A folder with a download that you unpacked before, for when only the update is new. It is copied with everything in it, your own
     files too.
2. The page shows who the rule is for and each step. Choose the update if there is a newer one. A folder needs one.
3. **Add to Intake** opens with the finished folder and a name. Press its button to copy it. The
   plugin's own copy is deleted then, and one that never went to `Intake` after a day.
4. Build the package from that folder, or press **Update** for a package that you have.

When something isn't as the rule expects, it stops, names the step, and adds nothing to `Intake`. Your download
or folder never changes.

Nobody can sign a `.zip` or a folder. There the MSI and the updates that `setup.ini` names must be signed by the maker. That doesn't
cover the other files, such as cabinets, so download only from the maker's own site.

## The rules that come with it
| Product | Download | Second file |
|---|---|---|
| Adobe Acrobat Reader | `AcroRdr*.exe`, Reader's own full installer | The newest `AcroRdr*Upd*.msp` |
| The same rule | `Acrobat_DC_Web*.zip`, Acrobat and Reader together | The newest `AcrobatDC*Upd*.msp` |
| SQL Server Management Studio (22 or newer) | `vs_SSMS.exe`, the small program from [Microsoft's page](https://learn.microsoft.com/ssms/install/install) | None |
| Microsoft Teams | `teamsbootstrapper.exe`, from [Microsoft's page for many PCs](https://learn.microsoft.com/microsoftteams/teams-client-bulk-install) | `MSTeams-x64.msix`, from the same page |
| Microsoft 365 Apps | `officedeploymenttool*.exe`, from the [Microsoft Download Center](https://www.microsoft.com/download/details.aspx?id=49117) | Optional: your own configuration |

**SQL Server Management Studio and Microsoft 365 Apps download a few GB.** Their own program does that in Windows Sandbox, which has to be turned on, on this PC.
You see the arguments first. Step 1 and 2 of the wizard then know the version and the silent arguments.

**Microsoft 365 Apps.** Without a configuration of your own, you get the 64-bit apps in US English from the Monthly Enterprise
Channel. For other apps, languages or channels, make one at [config.office.com](https://config.office.com) and choose it. Two things in it
are changed, and the page names them: where the files are, and that no window shows. The license is only accepted for everybody when your
configuration says `AcceptEULA="TRUE"`. People still need a license and sign in. With more than one language, Windows lists the app
once for each, so enter the exact name under **Uninstall** on step 3.

**Microsoft Teams.** You download both files yourself, and no program runs. The PCs then need no internet for the install. Teams
has Store format, so Windows doesn't list it as installed. The package looks whether Windows has this version or a later one ready
for every user. Each user gets it at the next sign-in. New PCs can have an old Teams or an empty stand-in for it. Those don't
count as installed. The uninstall also removes the meeting add-in for Office. Teams gives that
to each user at the first start, so only that user can remove it: the signed-in user loses it at once, and everybody else at their next
sign-in. Until then, Windows can still list it. Teams updates itself. Microsoft describes how to
[turn that off](https://learn.microsoft.com/microsoftteams/teams-client-vdi-requirements-deploy) only for virtual desktops, so the
package leaves it on.

**Get only the update.** Adobe lists each version in the [release notes](https://www.adobe.com/devnet-docs/acrobatetk/tools/ReleaseNotesDC/index.html).
Open the newest one and take the `.msp` of the same kind as the one in your folder. `x64` is for 64-bit, and `_MUI` for the Reader
with all languages. An update of another kind is refused, and the message names the one you have.

**The installer for both shows Adobe's sign-in window at the first start.** Reader's own installer doesn't.
[Adobe says](https://www.adobe.com/devnet-docs/acrobatetk/tools/DesktopDeployment/singleinstaller.html) that people without a right to
Acrobat get Reader. ⚠ What happens after Cancel in that window is not tested.

**The license.** Reader shows Adobe's license to each user at the first start. When you make the package, **Accept the license for
every user, and ask nobody** on step 3 prevents that. It is off until you tick it, because your organization has to agree with the license.
On the command line it is `--property EULA_ACCEPT=YES`.

## How to write a rule
Put your rules in a folder of their own, and choose it in **Plugins > Manage plugins**. Everybody who uses the same Packages folder
then uses them. Start with a copy of `Rules\adobe-acrobat-reader.json` from the plugin.

A rule is only data. It can't run a program on this PC or reach outside the folder that it prepares. With the step `download`, the
maker's own signed program runs in Windows Sandbox and has internet there. An entry that the
plugin doesn't know is refused, so a typing mistake shows at once.

⚠ **Whoever can change files in that folder can change what is accepted,** such as the signer. Give that right only to packagers.
The page always shows the steps, and names the rule file and when it last changed.

| Entry | What it is |
|---|---|
| `schemaVersion` | 1 |
| `name` | The product, for people |
| `intakeName` | Start of the folder's name in `Intake`, like `Maker.Product`. The version is added |
| `note` | Optional. Shown on the page |
| `files` | Names of the download. `*` stands for any text |
| `signers` | Who may have signed it, or the installer in a `.zip` or folder. Write it exactly as in the file's properties under Digital Signatures |
| `steps` | What to do, in this order. The first is `unpack`, `copy` or `download`, and the last is `check` |
| `package` | Optional, when `check` names a `program`. `name`, `installArguments` and `uninstallArguments` fill in the wizard. `alsoRemove` is a list of apps that the uninstall leaves behind, each exactly as Windows lists it. `{files}` stands for the folder with the installer on the PC |

| Step | Entries | What it does |
|---|---|---|
| `unpack` | | Opens the download without running it, or copies the folder |
| `copy` | | Takes the download as it is, or copies the folder. For a program that needs other files beside it |
| `download` | `arguments`, `minutes` | For a small program that downloads the rest. Starts it in Windows Sandbox with these arguments, and keeps the files it downloaded. `{folder}` stands for the place they go to. It has to return 0 within these minutes. A folder that was downloaded before is copied instead. With `program`, it can be a later step: it starts that program from the download, in the folder with the other files |
| `writeFile` | `file`, `lines` | Writes a small text file, such as settings for the maker's program. Never replaces one that is there, such as the one from `addFile` |
| `setXml` | `file`, `section`, `name`, `value`, `when` | Sets one attribute of an element directly below the first one in an `.xml` file. An empty value removes it |
| `takeFolder` | `with` | Goes on with the one folder that holds this file. Without this step, the rule can only start from a folder when its `check` names a `program` |
| `addFile` | `key`, `title`, `hint`, `required`, `files`, `signers`, `replaces`, `saveAs` | Asks for a second file, checks its name and signer, and copies it in, under the name in `saveAs` if there is one. Only an `.xml` needs no `signers`. Files named in `replaces` are taken out first. An `.msp` must be for the MSI and newer than what is there |
| `setIni` | `file`, `section`, `name`, `value`, `when` | Sets one line of an `.ini` file. `{key}` in the value becomes the name of that file. With `when`, only if that file was chosen |
| `check` | `files`, `product`, `maker`, `program`, `versionFile`, `versionEntry`, `versionFolder`, `storePackage`, `storeApp` | Looks for these files, compares the product and maker in the MSI, and checks that each update and cabinet file is there and fits. For a product without one MSI, `program` names the file that starts the install. Its product, maker and signer are checked instead. The version is that program's own, or the one in a JSON file: `versionFile` is its name, and `versionEntry` says where, such as `info.version`. Or `versionFolder` is a folder that holds one named after the version. For an app in Store format, `storePackage` is its `.msix` or `.appx`, and `storeApp` the name in it. Both belong together. The version comes from that file, its signer is checked, and the package needs `uninstallArguments` |

Try a new rule with the real download, and then build, install and remove the package on a test PC. A maker can change a download at
any time. The rule then stops with a message, and needs a change.

Why rules and not a program for each product: [decision 0010](decisions/0010-prepare-installers-by-rules.md). Why a download runs in
Windows Sandbox: [decision 0011](decisions/0011-download-in-windows-sandbox.md).
