# What an installer changes

Installs a package in Windows Sandbox and lists everything that is new or different afterwards. Nothing is installed on your PC.

## What it does
1. It looks at all files and the registry of the sandbox, and waits a minute. What changes in that minute is Windows' own work, and is left
   out later.
2. It installs the package as SYSTEM, as BMC and Intune do, waits until no new program works any more, and looks again.
3. If you tick it, it uninstalls the package and looks once more. What is still there is marked as left.

| The list shows | You can use it for |
|---|---|
| The entry in Windows' app list, and the main program with its version | Detection |
| Services, tasks and programs that start with Windows, with "update" in their name | Turning off the app's own updates |
| Shortcuts and firewall rules | Comparing them with the ones that the package makes |
| What is left after the uninstall | An extra cleaning step |

**These are suggestions.** Nothing goes into the package by itself.

### The cleaning script
When something with the app's own name is left, the plugin writes `Remove-Leftovers.ps1`. Read every line, try it with `-WhatIf`, and add it in the
wizard, step 4, **Extra steps**, as your own script after the uninstall.

It only names what was new in the sandbox and has a word of the app's name that is not its maker's. For "Sample" by Maker, that is
`Maker\Sample` and never `Maker`, because other apps of the same maker can be in there. It never names `Common Files`, a folder of a user, or
Windows' own places.

## What it needs
- The packaging tool 0.4.0 or newer.
- Windows Sandbox on this PC. An administrator turns it on once under **Turn Windows features on or off**. Windows Home doesn't have it.
- A package that is built. It doesn't have to be published.

## How to use it
1. Close Windows Sandbox if it is open.
2. Select a package, then **Package > What the installer changes**.
3. Choose whether to uninstall too, and whether the sandbox may go online. Most installers need no network.
4. Press **Start Windows Sandbox**, and leave its window alone. It takes about 10 minutes, and closes by itself.
5. Choose a number on the result page to see only those lines. **All files and values** is a text file with the whole list.

To stop, close the window of the sandbox.

## What it reads, changes and sends
- **Reads:** the built package.
- **Changes:** nothing on this PC but its own files: the full list and the script, in your Windows profile. A new run for the same version
  replaces them.
- **Sends:** nothing. The sandbox has no network, unless you turn it on for that run. Then the installer can reach whatever this PC can reach,
  also in your company's network.

## Messages
| Message | What to do |
|---|---|
| Windows Sandbox can't be used now | The text says why: it isn't turned on, or it is open |
| The install failed in Windows Sandbox | The folder has the logs of the package. Exit codes are explained under Help. Without a network, an installer that downloads its files fails |
| The uninstall failed | The list shows what was there then, so it is no list of leftovers |
| Its main program isn't clear | No program has the app's icon, or several have its version. Choose one by hand |
| None surely belongs to this app alone | Something is left, but without the app's own name. Look at the lines marked as left |
| Windows Sandbox gave no answer | The installer may wait for a click. Look in the window of the sandbox, and then close it |

## Known limits
- ⚠ **Not tried in a real Windows Sandbox yet.** The tests use a stand-in.
- The sandbox has none of your PCs' drivers and other apps. So an empty list is a strong hint and no proof.
- It compares size and time of a file, and not what is in it.
- It doesn't restart. What an app does at the next start of Windows is missing.
- **It never looks in some places,** because Windows always writes there: its update, log, temporary and cache folders (also of each user), its
  own tasks, Defender, the store's apps, Windows Installer's own list of files, and parts of the registry for the desktop and the search.
  The whole list is in `LeftOut.cs`.
- An app that changes the same thing as Windows in that first minute is left out. The page says how many things that were.

## Who helps
The team that gave you the packaging tool.
