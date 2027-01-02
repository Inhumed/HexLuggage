# 0018. An app that one user has is removed as that user

- **Date:** 2027-01-01
- **Status:** Accepted and built (wrapper 0.22.0). ⚠ Not tried on Windows yet

## Context
Teams installs its meeting add-in when somebody first opens it, and only for that user. Windows lists it for the whole PC, but when
SYSTEM removes it, Windows Installer answers 1605: not installed. So the uninstall waited five minutes, ended with 70021, and the add-in
stayed. The same command as that user worked at once, in a test on Windows 11.

## Decision
- **The step `RemoveApp` reads Windows Installer's own list,** which says for which account each product is there.
- **The signed-in user loses the app during the uninstall.** The command runs as that user, without administrator rights.
- **Everybody else loses it at their next sign-in.** The package registers the same command with Active Setup, as it does for shortcuts on
  each user's own desktop. Windows runs it once for each user. For somebody who doesn't have the app, it does nothing.
- **The uninstall then ends with 0,** and the log says how many users still have it. The main app is gone, and nothing is left to try.
- **Installing the package again calls it off,** or a later sign-in would take the add-in from the new Teams.
- **1605 for an app that Windows still lists is a failure at once.** Waiting can't change it.

## Alternatives considered
- **Leave the add-in.** Outlook would keep a button that no longer works.
- **Load the registry of users who aren't signed in and delete the entries.** Their files and Windows Installer's own list would stay
  behind, and a mistake there can damage a profile.
- **End with a code for "try again later" until all users are done.** On a shared PC, that could take months.

## Consequences
- Windows can go on listing the app until the last of those users has signed in. For a deleted profile, it stays.
- When Teams comes back in another way than through this package, a user's next sign-in still removes the add-in once. Opening Teams
  should bring it back. ⚠ Not tested.
- Only products from Windows Installer are found like this, not other programs that one user installed.
