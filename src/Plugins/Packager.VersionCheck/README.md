# Version check

Asks winget, Microsoft's public list of apps, whether there is a newer version of what you published.

## What it does
You link each package once to its app in winget. After that, the plugin gets the newest version of each from there, and compares it with your
live version. When the plugins CVE lookup and App discovery have supplied their numbers, it uses those too. Then a known security hole, or a
newer version on your PCs, shows even when winget is behind.

It only looks. It downloads no installer and changes no package.

## What it needs
- The packaging tool 0.4.0 or newer, and published packages. No sign-in and no administrator rights.
- **winget** on this PC. Windows 11 has it, and Windows 10 gets it with "App Installer" from the Microsoft Store.
- A 64-bit PC with an Intel or AMD processor. The part from Microsoft that it brings along is only for those.
- Internet access to `cdn.winget.microsoft.com`.

## How to use it
1. **Plugins > Link packages to winget.** Check the words that it will search for, and empty those of a product that nobody outside should
   know about. Then choose the app of each package. A suggestion has the same name and maker, and you still check it.
2. **Plugins > Check for newer versions.** It shows first which apps it asks for. The first time, winget gets its list, and that takes a
   while.
3. **Plugins > Newest versions** shows the result, with the most urgent first. Choose a number to see only its packages, and a row to see what
   each source says.
4. For a newer version, open the maker's page. The row shows the download address, if somebody saved one. After the download, choose
   **Find newer installers**.

To change a link, select the package and choose **Package > Plugins > Link to winget**.

## What it reads, changes and sends
- **Reads:** the names, versions and download addresses of your published packages, and the numbers of the other two plugins.
- **Changes:** the link that it keeps with each package, for everybody and for its next versions. winget keeps a copy of its list in your
  Windows profile, as it always does.
- **Sends:** the words that you search for, and the winget names that the page shows, such as `Google.Chrome`. Never a version or a name of a PC
  or a person. It never asks the Microsoft Store. The list can see your company's internet address.
- ⚠ winget is a part of Windows and can send its own usage data to Microsoft, as set under "Diagnostics & feedback" in Windows.

## Messages
| Message | What to do |
|---|---|
| Update needed | Our version has a known security hole, and the list names a newer version without it. Update it first |
| Newer version exists | One of your PCs has a newer version already |
| Newer version found | winget has a newer one. Check the maker's page before you believe it |
| No newer version known | winget has the same version. That is no promise, because winget can be behind |
| winget is behind | We have a newer version than winget |
| Not known | It isn't linked, wasn't checked, or the two versions can't be compared. The row says which |
| winget could not be asked | Try `winget search notepad` in Terminal. If that fails too, winget needs a repair or your company blocks it |
| The check is done, with an old list | winget couldn't get a new list and used its saved one. The text says from when. Check the internet connection, and start the check again |
| winget gave no answer | Usually no internet, or your company blocks the address. Nothing was changed |
| Not in the list any more | winget renamed or removed the app. Link the package again |

## Known limits
- **winget can be behind or wrong.** Volunteers add many of its apps, not the makers.
- A version such as "2024" and one such as "17.9" can't be compared, and then the page says "Not known".
- "Updates itself" says "No" only when somebody answered that for the package.
- Nothing refreshes by itself. The page shows how old each source is. For winget, that is the time when Microsoft made the
  list.

## Who helps
The team that gave you the packaging tool.
