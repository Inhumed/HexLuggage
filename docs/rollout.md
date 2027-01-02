# For later: once the tool is in active use

Nothing here is done yet, and nothing starts by itself. Each part waits for a yes from the packaging team.

## Close the folders that BMC puts packages in
Why: [who may change a package](design.md#who-may-change-a-package). How: [close the install folder](command-line.md#close-the-install-folder).

1. **Look first.** Run the script with `-WhatIf` as SYSTEM on a few PCs. It changes nothing and says what is open.
2. **One test PC.** Run the rule there. Then install, repair and uninstall one package of each kind: one that runs as SYSTEM, one that
   installs as the signed-in user, and one with a secret file.
3. **Find what else writes there.** Other tools and people without administrator rights can't any more.
4. **Check once what is in the folder already.** The script's log names what users made or can still change.
5. **All PCs,** with the packages on `Warn`, as they are now. Repeat the rule, for example every day, so new PCs get it too.
6. **Change the packages to `Stop`** when no log names an open folder any more. Then a package changes nothing from a folder that
   users can change, and ends with 70032. The wizard has no choice for that yet.

## Also waiting
- **Secrets:** ask the security team for a better way to get a password to a PC, before the exception ends
  ([decision 0003](decisions/0003-hide-values-in-packages.md)).
