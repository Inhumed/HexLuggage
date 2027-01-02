# Changes

## 1.0.2, 2027-01-02
- Says in plain words that winget could not get its list, such as for a new user without internet, and says it once.

## 1.0.1, 2027-01-01
- Shows when winget's list was made, and not only when it was asked. Without a network, winget answers from a list that it saved earlier. That,
  and a list older than a day, now gives a warning.
- Says in plain words when an older winget could not get its list.

## 1.0.0, 2027-01-01
- First version. Connects to cdn.winget.microsoft.com through winget, and sends the words and winget names that it shows before. Keeps a link
  with each package, and supplies the newest known versions to other plugins.
- Brings Microsoft's PowerShell module for winget along, version 1.30.320.
