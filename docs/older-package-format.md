# The form of the older packages

What the plugin [Import older packages](../src/Plugins/Packager.ImportPackages/README.md) reads, and what becomes of each field. All
examples are made up; five whole files are in [samples/older-packages](../samples/older-packages).

⚠ This is from a description of the older tool, which was written from its code. No real export was read yet. **(?)** marks what that
description leaves open.

## The two files
| File | What it is |
|---|---|
| `Packages\Built\<Type>\<Folder>\Application.json` | The package itself. The plugin reads it too, without an export |
| `...-DefinitionExport-<Type>-<Folder>-<yyyyMMdd_HHmmss>.json` | An export: the same content in `definition`, with an envelope around it |

The copy beside a published version is never used for an export.

**The envelope**

| Field | Example | What the plugin does |
|---|---|---|
| `schemaVersion` | `1.0.0` | Refuses any other, and reads nothing of it |
| `exportedAtUtc`, `exportedBy`, `sourceType`, `sourceFolderName` | `2027-01-01T12:00:00Z`, `sample.user` | Shows them. They are not needed |
| `definition` | | The package |

**The package.** `schemaVersion` is `0.1.0-candidate`. The older import never checked it. The plugin warns about any other, and goes on.

## What the words mean
✅ taken over · 👀 taken over, and the packager is asked to look · ✋ not taken over, and the list says what to do · ➖ not needed

A package without our wrapper is only its files. So there, everything except names and notes is ✋.

## Names and notes
| Field | Usual value | Result |
|---|---|---|
| `identity.type` | `Applications` | ✅ Both tools have the same six types |
| `identity.applicationName` | empty | 👀 The name in the new installer counts |
| `identity.publisher` | empty | ✅ For Intune |
| `identity.packageId`, `identity.folderName` | empty | The first one that fits our rule (`Sample.App`) is suggested as the name. Otherwise maker and app make one |
| `notes` | empty | ✅ In the notes of the package |
| `downloadInfo.address`, `.instructions`, `.latestKnownVersion` | not always there | ✅ In the notes of the package. The address can also be a folder |
| `providers.winget.packageId`, `.evergreen.appName`, `.github.*` | empty | ✋ Link the package in Version check |
| `discovery` | nothing, or what was read from the installer | ➖ Read again. Its version and kind of installer are used as a start **(?)** |
| `status`, `definitionVersion`, `lastBuildVersion` | `Draft`, 0 | ➖ A new package starts its own history |
| `reserved` | empty | ✋ if it holds anything |

## The installer (`packaging`)
| Field | Usual value | Result |
|---|---|---|
| `packagingMode` | `Standard` **(?)** | ✋ if it is another |
| `sourceInstallerPath` | empty in an export | ✋ The page shows it, and the packager chooses the installer |
| `installerBaseName` | empty | ➖ Helps to tell an MSI from an EXE |
| `sourceMode`, `folderEntryPointRelativePath` | `SingleFile`, empty | 👀 With `Folder`, choose the whole folder |
| `installCommandLineArguments`, earlier `commandLineArguments` | empty | ✅ For an EXE. For an MSI, `NAME=value` becomes a property, `TRANSFORMS` the transforms (👀), and `/qn` and the like are ➖ |
| `installArgumentListOverride` | empty | 👀 Used instead of the arguments above |
| `uninstallDisplayNameFilter` | empty | 👀 Becomes a pattern for an EXE **(?)**. ➖ for an MSI |
| `uninstallCommandLineArguments` | empty | ✅ For an EXE, when the name above could be used |
| `uninstallerFixedPath`, `uninstallerBundledFileName`, `uninstallHandledByHook` | empty, `false` | ✋ The package finds the uninstaller through Windows |
| `exeRepairEnabled`, `repairCommandLineArguments` | `false`, empty | ✋ Only an MSI can repair here |
| `useManualVersion`, `manualVersion` | `false`, empty | 👀 The version of the new installer counts |
| `versionKeyFile` | empty | ✋ |
| `createDesktopShortcut`, `desktopShortcutSearchTerm` | `false`, empty | 👀 The package finds the program itself. ✋ for the search text |
| `deleteFolderAfterDeployment` | `false` | ✋ It was for packages with secrets. Name each secret file instead |
| `includeModules` | none | ✋ The wrapper brings its own modules |
| `generateNoPsadtWrapper` | `false` | ✅ Suggests a package without our wrapper |
| `installAsContext` | `System` | 👀 With `User`, only the installer runs as the user |
| `extraFiles[]`: `source`, `destination`, `note` | none | ✋ Put them in one folder with the installer |

## Intune (`intune`)
Our values for Intune wait in the package, and are on Intune's page after the first publish.

| Field | Usual value | Result |
|---|---|---|
| `description`, `owner`, `developer`, `informationUrl`, `privacyInformationUrl` | empty | ✅ |
| `showAsFeatured`, `allowAvailableUninstall`, `minimumFreeDiskSpaceMb` | nothing | ✅ |
| `minimumWindowsRelease` | empty | ✅ When it is clear. `21H2` alone can be Windows 10 or 11, so that is ✋ |
| `architectureFlags`, earlier `architecture` | none, `Auto` | ✅ for x64 and ARM64. ✋ for the others, because our wrapper needs 64-bit Windows |
| `installationTimeRequiredMins` | empty | 👀 Becomes the time limit of the installer |
| `categoryNames`, `scopeTagNames` | none | 👀 The names have to exist in your Intune |
| `returnCodes[]`: `code`, `type`, `description` | `3010`, `Soft reboot` | 👀 The description is ➖ |
| `installScript`, `installArguments`, `uninstallScript`, `uninstallArguments` | empty | ✋ Intune starts our wrapper |
| `iconPath` | empty | ✋ Choose the picture again |
| `detectionFileRules[]` | none | ✅ for `exists`, and 👀 for `version` with `greaterThanOrEqual`. ✋ for the others |
| `detectionRegistryRules[]` | none | The same, and ✅ for `string` with `equal` |
| `detectionFilePath` and the five other earlier fields | empty | 👀 Read as rules, when there are no newer ones |
| `detectionScriptPath`, `detectionScriptMinimumVersion` | empty | ✋ Here the package detects the app with rules |
| `dependencies[]` | none | ✅ when a package with that name is here, otherwise ✋ |
| `supersedence` with `Definition` | `None` | The same |
| `supersedence` with `PreviousVersion` | `None` | 👀 From the second version here. The app that the older tool made has to be linked in Intune |
| `assignments[]` | none | ✋ Always. The list shows each one with its filter and times |
| `suggestedAssignment` | empty | ✋ |

With `check32BitOn64System`, the path or key becomes the one where a 32-bit program finds it.

## Around the install (`runtime`)
| Field | Usual value | Result |
|---|---|---|
| `firewallRules[]` | none | 👀 Ours count on every network, and not only on `profile`. ✋ when the rule names addresses, a port of the other side or another protocol, because ours would open more |
| `deploymentScripts[]`, `Pre-Deployment`, `Post-Deployment` | none | 👀 Before or after the install. The packager adds the file again |
| `deploymentScripts[]`, `Pre-Repair`, `Post-Repair` | none | 👀 for an MSI, otherwise ✋ |
| `deploymentScripts[]`, `Install`, `Uninstall`, `Repair` | none | ✋ They were for packages without PSADT, which ran the script itself |
| `arguments`, `successCodes`, `runOnFailure` of a script | empty, `false` | ✋ |
| `preScript`, `postScript`, the earlier fields for repair, `deleteFolderAfterDeployment` | not there | ✋ **(?)** |

## What a real export has to show
One or two real files, cleaned, settle most of the open points. The best ones have as many of these as possible:

- an MSI with properties and a transform, and an EXE with an uninstall name, to see how that text is written
- rules for a file and for the registry, with a version, as the older tool itself saves them
- a script before and after the install, and one for repair
- a package without PSADT with its rows for Install and Uninstall
- a package with a secret file, and with `deleteFolderAfterDeployment`
- `returnCodes`, a dependency, a replaced package, and an assignment with a filter
- `discovery` filled in
- a package that is old enough to have the earlier fields

**Clean it first:** replace names of people, servers, groups and the company, and take out every password and key. Keep the form of each text, such
as stars, backslashes and quotes, because that is what has to be seen.
