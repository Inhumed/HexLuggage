# Changes

## 1.0.1, 2027-01-01
- Stop during the sign-in closes Microsoft's window too. Before, it stayed open.

## 1.0.0, 2027-01-01
- First version. Connects to `graph.microsoft.com` to read the list of apps in Intune, and to `login.microsoftonline.com` for the sign-in, both
  through your own work account. Needs the permission to read apps (`DeviceManagementApps.Read.All`), and nothing else.
- Gives other plugins numbers about deployments: the ID, name and version of each Win32 app, and whether it is assigned.
- Keeps with each package which apps in Intune a person linked to it.
