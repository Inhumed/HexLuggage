# News by email

Sends one short email when something about your packages needs attention. You see the whole text first. Each thing is said once.

| News | At first |
|---|---|
| A published version has known security holes | On |
| The same failure on many PCs, at least 5 in one day | On |
| winget has a newer version | On |
| A package was published or rolled back | Off |

## What it does
1. It takes the numbers that other plugins supplied: CVE lookup, Log collector and Version check.
2. It leaves out what it said before, and shows the message.
3. **Send 1 message** sends it from your own work account. Windows does the sign-in, so this tool never sees your password.

A message that says a hole has a fix now, or is used in real attacks now, counts as new. So does a failure that was gone and came back.

## What it needs
- The packaging tool 0.4.0 or newer, and Windows 10 or 11 on a 64-bit Intel or AMD PC.
- A work account with a mailbox in Microsoft 365.
- At least one of the plugins CVE lookup, Version check or Log collector.
- **A registration in Microsoft Entra,** once for everybody. An administrator of your organization makes it, see below.

### The registration
In the Microsoft Entra admin center, under **App registrations**:
1. **New registration.** Choose a name such as "Packaging tool news", for accounts in this organization only. It gets no secret and no
   certificate.
2. Under **Authentication**, add the platform **Mobile and desktop applications** with this address, and put the application ID in it:
   `ms-appx-web://microsoft.aad.brokerplugin/<application ID>`
3. Under **API permissions**, add Microsoft Graph, **Delegated**, `Mail.Send`. Remove the others. Many organizations let people agree to this by
   themselves. Otherwise the administrator agrees for all.
4. Under **Enterprise applications**, set **Assignment required** and add the packagers, so nobody else can use it.
5. Put the application ID and the tenant ID in the settings of this plugin. Both are no secrets.

## How to use it
1. **Plugins > Manage plugins,** in the settings of this plugin: who gets the news, and the two IDs. They count for everybody.
2. **Plugins > Send a test message.** Windows may ask for your sign-in the first time.
3. Start CVE lookup, Version check or Log collector, so that their numbers are new.
4. **Plugins > Send news by email.**
5. To have it every workday: **Plugins > Send news every workday** writes a small script. Read it, and run it in PowerShell without
   administrator rights. It makes the task "Package news" in Windows, for you alone.

**A Teams channel** has its own email address (**...** beside its name, then **Get email address**), if your Teams administrator allows that.

On the command line, `packager plugin run Packager.Notifications send --yes` sends without a page. With `--answer signIn=Stop` it ends with
an error when Windows needs you, and doesn't wait.

## What it reads, changes and sends
- **Reads:** the names and versions of your packages, and the numbers of the three plugins.
- **Changes:** it keeps a list of what it sent, in your Windows profile. The script for the scheduled task goes where you choose.
- **Sends:** one email as plain text, with names of packages, versions, codes and counts. Never the name of a PC, and no person but you as the
  sender.
- **Connects to:** `graph.microsoft.com` and `login.microsoftonline.com`. Windows' own sign-in can use more addresses of Microsoft.
- **Sign-in:** Windows keeps it. This plugin has the token only in memory while it sends, and stores and logs none.

## Messages
| Message | What to do |
|---|---|
| The settings are not complete | Enter what it names. The IDs are from the registration above |
| There is nothing new to send | All was said before, or a plugin has no numbers. The text says how old each source is |
| Nothing was sent, Microsoft refused the sign-in | The text has Microsoft's own code. AADSTS65001 means that nobody agreed to the permission, AADSTS50105 that you are not assigned, and AADSTS50011 that the address in step 2 is missing |
| Nothing was sent, Windows could not sign in | The sign-in of Windows itself has a problem. Check **Settings > Accounts > Access work or school** |
| Nothing was sent, code 403 | The account may not send, or `Mail.Send` is missing |
| It is not sure whether something was sent | Look in Sent Items. The next time, a box lets you say that it arrived |
| Another run is sending right now | Two runs at once would send the same twice. Wait a minute |
| The list of what was sent is damaged | Delete the file that it names. Then everything is sent once more |

## Known limits
- ⚠ **Nothing was tried with a real mailbox yet.** The tests use a stand-in for Microsoft.
- "Sent" means that Microsoft accepted the message, not that it arrived.
- The list of what was sent belongs to one person. Two packagers who both send get two messages, so choose one.
- The scheduled task only runs while you are signed in to Windows, and only with the account that you use in Windows. A black window shows
  while it runs.
- It says what the sources know. A plugin that nobody started, or that missed something, stays silent here too.
- PCs with an ARM processor were not tried.

## Who helps
The team that gave you the packaging tool.
