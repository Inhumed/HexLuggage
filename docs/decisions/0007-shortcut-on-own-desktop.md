# 0007. Give each user a shortcut of their own with Active Setup

- **Date:** 2026-12-31
- **Status:** Accepted for the shortcut on each user's own desktop. The way it is done is our choice, and not yet confirmed

## Context
People should be able to delete a desktop shortcut without administrator rights. On the public desktop they can't. Packages run
as SYSTEM, a desktop can be moved to OneDrive or a network share, and some people sign in for the first time much later.

## Decision
- The package keeps the shortcut, a script and one small module in `%ProgramFiles%\Packaging\Shortcuts\<package>`, where users can read
  but not change them. It registers a command with [Active Setup](https://helgeklein.com/blog/active-setup-explained), the part
  of Windows that runs a command once for each user at sign-in.
- Windows skips a command of 260 characters or more at sign-in, without a word. So the command only starts the script, a package with
  such a shortcut has a name of 60 characters at most, and the wrapper refuses to register a command that is too long.
- The command runs as that user, without extra rights. So Windows gives it the right desktop, wherever that is.
- For the user who is signed in, the package runs the same command at once.
- The user's part of the registry records what they got. A shortcut that is recorded but gone was deleted, so it stays away.
- Uninstall changes the command, so it takes the shortcut away. When the PC has no other users, the command and its files go too.

## Alternatives considered
- **SYSTEM writes into every profile:** SYSTEM would have to guess where a signed-out user's desktop is, can't reach a network
  share, and would follow a link that a user put in place of the folder.
- **A scheduled task at sign-in:** does the same, but keeps starting at every sign-in.
- **The default profile:** only reaches people who are new on the PC.

## Consequences
- ⚠ Security software may flag this, because harmful programs also use Active Setup. The command is readable, not hidden or
  encoded. Try it on one managed PC first.
- Windows shows the desktop only after the command has ended. That happens once for each user and each change.
- After an uninstall on a PC with several users, the command and its small folder stay, because nobody can tell when the last
  one has signed in.
- With a desktop in OneDrive, the shortcut also appears on that person's other PCs, and an uninstall on one removes it on all.
- A shortcut that a user renamed is not found again, so it stays after an uninstall.
