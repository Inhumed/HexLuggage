# HexHerald for Intune

Shows which of your packages are older in Intune than here, and which are not there yet. This version only reads. It uploads nothing and changes
nothing in Intune.

## What it does
1. It signs in with your own work account. Windows does that, so this tool never sees your password.
2. It reads the list of apps in Intune, and keeps the Windows apps (Win32): name, ID, version, and whether a group gets the app.
3. It compares them with the live version of each package.

| Result | Meaning |
|---|---|
| Older in Intune | Intune has an older version than your live one |
| Not in Intune | No app there belongs to the package |
| Maybe there, not linked | An app has a similar name. Link it if it is yours |
| Can't be compared | The version is missing in Intune, or is no number |
| Newer in Intune | Somebody uploaded a newer one, or you rolled back |
| Same version | Intune has your live version |

**It never decides by a name alone.** You say once which app was made from a package, and new versions keep that. A package can have several
apps, such as one for each version. Then one app with your live version is enough, and the page says when only an older one is assigned.

The page Metrics gets the same numbers, for "Behind" and "Not there yet".

## What it needs
- The packaging tool 0.4.0 or newer, and Windows 10 or 11 on a 64-bit Intel or AMD PC.
- A work account that may read the apps in Intune. The role "Read Only Operator" is enough.
- **A registration in Microsoft Entra,** once for everybody. An administrator of your organization makes it, see below.

### The registration
Try it in a test tenant first. In the Microsoft Entra admin center, under **App registrations**:
1. **New registration.** Choose a name such as "HexHerald", for accounts in this organization only. It gets no secret and no certificate.
2. Under **Authentication**, add the platform **Mobile and desktop applications** with this address, and put the application ID in it:
   `ms-appx-web://microsoft.aad.brokerplugin/<application ID>`
3. Under **API permissions**, add Microsoft Graph, **Delegated**, `DeviceManagementApps.Read.All`, and remove the others. An administrator has to
   choose **Grant admin consent**. With this permission alone, nothing in Intune can be changed.
4. Under **Enterprise applications**, set **Assignment required** and add the packagers, so nobody else can use it.
5. Put the application ID and the tenant ID in the settings of this plugin. Both are on the page **Overview**, and are no secrets.

## How to use it
1. **Plugins > Manage plugins,** in the settings of this plugin: the two IDs. They count for everybody.
2. **Plugins > Read the apps in Intune.** Windows may ask for your sign-in.
3. **Plugins > Link packages to Intune** shows each package with an app of a similar name. Choose the app, or say that none of them is yours.
4. Read the apps again, so that Metrics gets the links too.
5. **Plugins > Our packages in Intune** shows the result of the last reading, without a sign-in.

If an app has another name in Intune, select the package and choose **Package > Plugins > Link to Intune**. There you enter the words to look
for. The same page removes links.

On the command line, `packager plugin run Packager.HexHerald read --yes` reads without a page. With `--answer signIn=Stop` it ends with an
error when Windows needs you, and doesn't wait.

## What it reads, changes and sends
- **Reads:** the names and versions of your packages, and the list of apps in Intune. No PC, no person and no group.
- **Changes:** nothing in Intune. It saves with each package the IDs of the apps and of the tenant that you linked. Everybody who can read the
  Packages folder can read them.
- **Sends:** nothing about your packages. Microsoft sees that you read the list.
- **Connects to:** `graph.microsoft.com` and `login.microsoftonline.com`. Windows' own sign-in can use more addresses of Microsoft.
- **Sign-in:** Windows keeps it. This plugin has the token only in memory while it reads, and stores and logs none.

## Messages
| Message | What to do |
|---|---|
| The settings are not complete | Enter what it names. The IDs are from the registration above |
| Microsoft refused the sign-in | The text has Microsoft's own code. AADSTS65001 means that no administrator agreed to the permission, AADSTS50105 that you are not assigned, and AADSTS50011 that the address in step 2 is missing |
| Windows could not sign in | The sign-in of Windows itself has a problem. Check **Settings > Accounts > Access work or school** |
| Code 403 | Your account has no role in Intune that may read apps, or the permission is missing |
| The answer is no list of apps | A web filter of your company may have answered. Show the log to the team that runs it |
| Intune shows no Win32 app | There is none, or your role only shows apps with other scope tags |
| 1 linked app was not found | Somebody deleted it, its upload isn't finished, or you may not see it. Link the right one |
| The same app is linked to another package too | Select the package where it is wrong, and remove its links |

## Known limits
- ⚠ **Nothing was tried with a real Intune yet.** The tests use a stand-in for Microsoft.
- **The version in Intune is what somebody typed there.** Nobody checks it against the files. Microsoft only gives it through the preview version of its
  interface (beta), which can change without notice.
- **You see what your role sees.** With scope tags in Intune, an app that you may not see looks like one that isn't there.
- **No numbers of PCs.** How many PCs installed an app is in Intune's reports. For those, Microsoft only names permissions that can also change
  something, so this version leaves them out. Metrics shows "Not known" for them.
- Until you link an app with a similar name, Metrics counts its package as not there.
- The links are for one tenant. After you enter another tenant ID, read the apps again. The links of the first one stay saved.
- If your account for Intune isn't the one you use in Windows, Windows asks for it each time.
- It can't know which packages were never meant for Intune, such as tools for this wizard. They show as not there.
- Apps of other kinds, such as Microsoft Store apps, are only counted. It compares up to 5,000 Win32 apps.

## Who helps
The team that gave you the packaging tool.
