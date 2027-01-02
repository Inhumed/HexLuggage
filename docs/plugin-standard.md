# Plugin standard
Every plugin is named, numbered, logged, tested and documented in the same way, and passes one checklist before an administrator
approves it. How a plugin talks with the tool is in [plugins](plugins.md), and why it runs as its own program in
[decision 0009](decisions/0009-plugins-run-beside-the-tool.md).

**Start a new one** with a copy of `samples/plugins/Sample.Starter`, which passes this checklist. In the tool's own folder it is
in `SamplePlugins`, with the shared module already in it. For numbers on the page Metrics, `Sample.Numbers` is the example.

The team's rules for code, PowerShell, logs, windows, project documents and member data also count, and aren't repeated here. A plugin
differs from them in four places:
- **No log file of its own,** because the tool already has one for each run, and two would have to be read side by side.
- **Its own exit code stays 0 after an error that it reported,** because the tool reads the answer. The codes for people come from the
  tool's command line.
- **No review page for one new file,** because nothing that was there changes, and the file can simply be deleted.
- **Other README sections,** because the person who reads it approves the plugin and wants to know first what it reads, changes and sends.

## Names
| What | Rule | Example |
|---|---|---|
| Plugin id and folder | `Maker.Name`. Ours start with `Packager.`, samples with `Sample.`. Never changed later | `Packager.StatusReport` |
| Name for people | One to four words that say what it does, only the first with a capital | Status report |
| Action in the menu | Starts with a verb, and ends with three dots when a page asks something first. A page that only shows something is named after that | Make a status report... |
| Action ids, field keys, settings | Full English words, starting with a small letter | `folder` |
| Script | `Verb-Noun.ps1`, with a verb that PowerShell approves | `Write-StatusReport.ps1` |
| Tests | The same name with `.Tests.ps1`. For a C# program, the class name with `Tests` | `Write-StatusReport.Tests.ps1` |

## Version numbers
A version has three numbers, and **one version never has two contents**. An administrator approves exact files, so any changed file in a
copy that somebody gets is a new version, a corrected README too. While a plugin is being written, `plugin try` needs no new number.

| Number | Goes up when | Example |
|---|---|---|
| First | Something people use is removed or works differently | An action or setting is gone |
| Second | Something is added | A new action, a new product rule, a new address it connects to |
| Third | A fault or a text is corrected | A wrong message |

- **New rights are never hidden in a fix.** A new address, a new permission or new data for other plugins raises at least the second
  number, and the change notes name it first.
- **`minimumToolVersion`** is the oldest tool version that the plugin was tested with.

## Log
A plugin makes no log file of its own. It writes to standard error, and the tool puts that in its own log with the time and the plugin's
name.

- **Write a line for each change outside the tool, right after it happened:** what, where and how many. A file written, a message sent or
  a ticket made. So the log is right even if somebody presses Stop.
- **Also write** what was skipped and why, and the full technical text of an error.
- **Start a line with** `Warning:` or `Error:` when it is one. Everything else is information.
- **Never write** passwords, tokens, keys, member data, or the content of files and answers. Names of PCs and people may be in the log. An
  error's full text, and every web address, gets its secrets masked first. The tool does that for every line, but it only knows common
  forms.
- **Keep it short.** The tool takes 64 KB for each step and drops the rest.

Part of a plugin that runs on other PCs, such as the log collector's script, is a package. It follows the rules for packages and logs there.

## Results, messages and codes
| Result | When | Command line returns |
|---|---|---|
| Success | Everything was done and checked | 0 |
| Info | There was nothing to do | 0 |
| Warning | Everything was done but something needs a look, or part of it wasn't done. Then it says how many were done, failed and skipped, and the answer has `"partly": true` | 0 when all of it was done, 1 when part of it wasn't |
| Error | The main thing wasn't done | 2 |

- **A message says** what happened, why if that is known, and what to do next. "Failed" alone is not enough.
- **Check before saying success:** the file is there and has the rows, or the server gave the ticket number.
- **A wrong entry** is shown under its field, not as an error.
- **Codes:** show the code of whatever failed, such as Windows or a server, without changing it. Never invent one. The codes from 70001
  belong to packages, so a plugin doesn't use them for itself.
- **The plugin's own exit code** is 0 whenever it gave a last answer, even an error, because the tool reads the answer. It is 2 when it
  couldn't answer at all.
- **Nothing found is not zero.** Write "Not known" when a source wasn't asked or didn't answer.

## Pages
The tool draws every page, so colors, themes, keyboard use and sizes are the same everywhere. The plugin decides what is on it:

1. **Choose:** ask only what is needed, with defaults that work. At most 40 fields, which is the tool's limit.
2. **Review:** before anything is changed or sent, show exactly what will happen and where. The button names it, such as **Send 3
   tickets**, never "OK".
3. **Work:** show what it is doing at least every few seconds.
4. **Result:** one of the four above.

Also:
- A plugin that only reads, or only writes one new file, may go from Choose straight to Result.
- Numbers from elsewhere show their source and their age.
- A table says things in words too, never by color alone.
- **No windows of its own.** The only exceptions are Windows' or Microsoft's own sign-in and a small window for a token that isn't stored.
  Such a window follows the same rules as the wizard: light, dark and high contrast, and all of it works by keyboard.

## Safety and data
- **Fewest rights.** Ask for read-only access unless the plugin has to write. Name each permission in the README.
- **All addresses** it uses are in `connectsTo`, and it only connects to those, always encrypted.
- **Nothing it reads is trusted:** file names, notes, web answers and reports can hold formulas, web code or commands. They are shown as
  text and never run.
- **Stop is always safe.** Somebody can end it at any moment. So a file gets its final name only when it is complete, and a second run
  doesn't send or make the same thing twice.
- **It only reads in the Packages folder.** Its own files go to a folder that the tool gives it, in the person's Windows profile.
- **Parts made by others,** such as Microsoft's winget module, come inside the plugin and are never downloaded while it runs. Name,
  version, license and source are in `docs/dependencies.md`.

## Code
- **PowerShell 5.1 by default.** C# when it needs something that PowerShell does badly, such as a window of its own or reading many
  signatures.
- **Shared code is used, not copied.** Reading the question, giving an answer, writing a log line and describing an error are the same
  everywhere. They are in one small module, `src/PluginModule/Packager.Plugin.psm1`, that the build puts in each plugin. If that module
  changes, each plugin that gets it becomes a new version.
- **Short functions with names that explain themselves,** help on each one, lines of at most 120 characters, and no findings from
  PSScriptAnalyzer with our settings.
- **No error disappears.** It is handled, or it ends up in the log and the result.

## Tests
| Test | Shows that |
|---|---|
| Each function, with good and bad input | The parts work |
| Whole run through the real tool, from the first page to the result | The plugin and the tool understand each other |
| Each way to fail: source away, wrong entry, no rights, nothing found | The message is right, and success isn't claimed |
| Stop in the middle, then run again | Nothing is half done or done twice |
| Hostile text in names and notes | It is only shown |
| Code broken on purpose, one place for each important check | The tests notice it |
| By hand on the virtual machine, as a user without administrator rights | It works after a real approval |

- **Only made-up data.** Mail, Jira, BMC and Intune are replaced by stand-ins in automatic tests. Each is also tried once by hand with a
  test account or test site.
- **GitHub's tests** come after our own on the virtual machine.
- **What wasn't tested** is written in the README with ⚠.

## Documentation
| File | Holds |
|---|---|
| `README.md` in the plugin's folder | One page: what it does, what it needs, how to use it, what it reads, changes and sends, its messages, known limits and who helps, which is a team or mailbox and never a person |
| `CHANGELOG.md` beside it | Each version with its date, and one line for each change that a user or administrator would notice |
| `docs/plugins.md` | Two or three lines about the plugin, with a link |
| `docs/decisions/` | A record for a choice that somebody may ask about later |

The documents change together with the code. Examples hold made-up names only.

## Checklist before approval
The maker fills in a copy and adds proof to each line, such as the test output or the log. A point that doesn't apply says why. The
administrator looks at the copy before approving.

**What it is**

- Names follow the rules, and the version is new
- The change notes name every new address, permission and kind of data first
- `plugin show` lists only files that belong to it, and every address it uses

**What it does**

- It shows what it will change or send before it does so
- Stop in the middle, and a second run, leave nothing half done or doubled
- Each kind of failure gives a message with a next step, and the log has the details
- The log and the plugin's files hold no password, token, key or member data. Numbers for Metrics and files for an AI hold no name of a PC
  or person either

**Proof**

- All tests pass, and PSScriptAnalyzer finds nothing
- Broken code was noticed by the tests
- A real run on the virtual machine passed, without administrator rights
- A network log shows only the addresses in `connectsTo`. For a plugin that connects to nothing, it shows nothing

**Documents**

- README, change notes and the lines in `docs/plugins.md` fit this version
- Somebody followed the README from start to end, and it worked
- Parts made by others are listed with their licenses

`CHECKLIST.md` in the starter sample is this list to fill in. Keep the filled copy beside the plugin's folder, not in it. Ours are in
`docs/plugin-checklists`. A script checks what a machine can check, such as names, versions, needed files, addresses and the change notes:

🟦 **NORMAL** · PowerShell 5.1 · your PC · read-only · ✏️ edit first: the folder
```powershell
.\tools\Test-Plugin.ps1 -Path .\src\Plugins\Packager.StatusReport -TestFolder .\tests
```
