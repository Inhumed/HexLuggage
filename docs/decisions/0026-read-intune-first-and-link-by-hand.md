# 0026. HexHerald reads Intune first, and a person links each app

- **Date:** 2027-01-01
- **Status:** Accepted

## Context
Packagers want to know whether Intune has the live version of each package, and which packages are not there. Most apps in Intune were made by
hand, so nothing in them says which package they are. Uploading comes later.

## Decision
- The first version only reads. It asks for one permission, `DeviceManagementApps.Read.All`, and its code only sends GET requests.
- It signs in with the packager's own work account through Windows, with the same code as News by email (`src/SignIn`).
- A person links an app to a package once. The plugin offers apps with similar names and never chooses one. The link is the ID of the app
  together with the ID of the tenant, and is saved with the package.
- A package can have several apps, because a new version is going to be a new app. One app with the live version is enough, as in Metrics.
- A list that is not complete counts as no list, because every app on the missing part would look as if it isn't in Intune.
- The version comes from the preview version (beta) of Microsoft's interface, because the normal one doesn't have it.

## Alternatives considered
- **Link by name:** no work for anybody, but two apps can have almost the same name, and the upload will rely on these links.
- **Read the numbers of PCs too:** Microsoft's page for its reports only names permissions that can also change something. That waits for a test
  in a test tenant (OI-055).
- **Microsoft's own PowerShell module:** it brings many more files, and its sign-in would be a second way beside the one we have.
- **Take the version from the app's name:** it is often there, but it is a guess.

## Consequences
- An administrator registers the plugin once in Microsoft Entra and agrees to the permission.
- At first, every app that was made by hand has to be linked. Until then the package shows as "Maybe there, not linked", and Metrics counts it as
  not there.
- Microsoft can change the preview version without notice. The names it uses are only in `IntuneSite` and `IntuneApp`.
