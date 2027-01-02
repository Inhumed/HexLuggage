# 0023. News goes out by email, through Windows' own sign-in

- **Date:** 2027-01-01
- **Status:** Accepted

## Context
Somebody should hear about a security hole or a failure on many PCs without looking at the tool. The tool stores no secrets, so a message needs a
way out without one.

## Decision
- The plugin sends with the packager's own work account, through Microsoft Graph. It asks for one permission: to send email as that person.
- Windows does the sign-in and keeps it. The plugin uses Microsoft's library for that, `Microsoft.Identity.Client` with its part for Windows,
  and stores nothing. HexHerald can use the same.
- A Teams channel gets the message through its own email address.
- What was sent is remembered for each person. The plugin notes "sending" right before it sends. If it gets no clear answer then, the next run
  says so, and sends the same lines again unless the person says that they arrived. So a message may come twice, but is never lost silently.
- For a message every workday, the plugin writes a script that makes a scheduled task. A person reads it and runs it. The plugin changes
  nothing in Windows.

## Alternatives considered
- **A web address of a Teams channel (webhook):** whoever has the address can post, so it is a secret. Microsoft retired the old kind.
- **The company's mail server (SMTP):** no sign-in library, but it needs a password or a server that trusts every PC.
- **Outlook on the PC:** nothing to register, but the new Outlook has no way for other programs.
- **Our own sign-in through the browser:** no library, but then we would have to keep the sign-in for the scheduled task, and that is a secret.
- **Ask Windows directly, without Microsoft's library:** fewer files, but Microsoft advises against it, and we would have to keep up with each
  change of the sign-in.

## Consequences
- An administrator registers the plugin once in Microsoft Entra, without a secret.
- The plugin brings 17 files of Microsoft, all under the MIT License. A new version of them is a new version of the plugin.
- The scheduled task only works while the person is signed in.
