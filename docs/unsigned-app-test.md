# Does an unsigned app run on your PC?

The wizard is planned as an unsigned C# program. Some companies block those, so this small test app answers the question before
the wizard is built. It is not the wizard: it opens one window that says it runs, with a few facts that explain the result.

It changes nothing, asks for no administrator rights and sends nothing. The window shows no user, computer or folder names.
A message from Windows or an antivirus can show some, so check a picture before you share it.

![The test window. It says "This unsigned app runs" and lists the signature, start location, download mark, administrator rights and Windows build](../assets/unsigned-app-test.png)

🛑 If your company has rules about running downloaded programs, ask IT security first. An unknown program can also raise an
alert with them. If it is blocked, that is the answer: write it down and stop. Don't turn off protection, remove the download
mark or look for a folder where it does run.

## 1. Download it
Download [UnsignedAppTest.exe](https://github.com/Inhumed/HexLuggage/raw/main/tests/unsigned-app/UnsignedAppTest.exe) with your
browser. If the browser or antivirus stops the download, write that down and go to part 4.

Check that you have the right file:

🟦 **NORMAL** · PowerShell 5.1 · work PC · makes no changes · ✏️ edit first: the path
```powershell
Get-FileHash "<Downloads folder>\UnsignedAppTest.exe"
```
Expect `7917FAC0FEB68541AAE13110FE1E4317E8D20F2ACF7578620B944B293C4BBF40`.

## 2. Start it from each place
Start it with a double-click, not as administrator. Copies usually keep the download mark, and the window shows whether this one has it.

| Place | Why |
|---|---|
| The Downloads folder | How a new download behaves |
| A local folder the wizard could live in | Company rules often depend on the folder |
| A network share the wizard could live on | Shares can have their own rules and warnings |

## 3. Read the result

| What you see | What it means | For the wizard |
|---|---|---|
| ✅ The window "This unsigned app runs" | Nothing stopped it on this PC, from this place | An unsigned wizard can probably run there |
| ⚠ "Windows protected your PC" | SmartScreen doesn't know the file. With **More info**, **Run anyway**, your company leaves the choice to you. Without it, the app is blocked | Expect the same warning for each new version that is downloaded |
| ⚠ "The publisher could not be verified" | A Windows warning about files from the internet or a share. You may choose **Run** | It works, with an extra click |
| 🛑 "This app has been blocked by your system administrator", or a message that names your organization's policy | AppLocker or App Control blocks it | The wizard must be signed, allowed by IT, or written in PowerShell |
| 🛑 The file disappears, or a message names a threat or a rule | The antivirus or an attack surface reduction rule stopped it | Same as above. IT security can say which rule it was |
| ❓ Nothing happens, or another error | Not clear yet | Look in part 4 |

At a warning with a choice, write it down first. Go on only if your company allows it.

## 4. Find the reason for a block
Open Event Viewer and go to **Applications and Services Logs > Microsoft > Windows**. Some logs need administrator rights, so
IT may have to look.

| Log | Event | Meaning |
|---|---|---|
| AppLocker > EXE and DLL | [8004](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/applocker/using-event-viewer-with-applocker) | AppLocker blocked it |
| AppLocker > EXE and DLL | 8003 | It ran, but would be blocked once the rules are enforced |
| CodeIntegrity > Operational | [3077](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/operations/event-id-explanations) | App Control blocked it |
| CodeIntegrity > Operational | 3076 | It ran, but would be blocked once the policy is enforced |
| Windows Defender > Operational | [1121](https://learn.microsoft.com/en-us/defender-endpoint/attack-surface-reduction-windows-events) | An attack surface reduction rule blocked it, such as [the one for programs few people use](https://learn.microsoft.com/en-us/defender-endpoint/attack-surface-reduction-rules-reference) |
| Windows Defender > Operational | 1122 | It ran, but that rule would block it once enforced |

Look for 8003, 3076 and 1122 after a pass too: they warn that a pass may not last. Another antivirus keeps its own log.

## 5. Write it down

| Place | What happened | Download mark | Administrator rights | Event found |
|---|---|---|---|---|
| Downloads folder | | | | |
| Local folder | | | | |
| Network share | | | | |

## What this test can't tell
- A pass covers this PC, these folders and today's policy. Try it on another packager's PC before relying on it.
- A pass covers this file. Some rules look at how new or how widely used a file is, so each new version can be judged again.
- The app uses .NET Framework 4.8, which comes with Windows 11 and recent Windows 10. ⚠ The design doesn't name a .NET version yet. If the wizard ships with its
  own copy of .NET, or loads plugins, test that build again: it brings many more unsigned files.
- It says nothing about the unsigned PowerShell wrapper. The [step 1 test](step-1-test.md) covers that.

The source is in [tests/unsigned-app](../tests/unsigned-app). Every push rebuilds it and checks that it gives exactly the
program in that folder.
