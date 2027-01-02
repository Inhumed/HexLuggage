# Plugins

A plugin adds something to the tool without changing the tool. It can add items to the menus Plugins and Package, show pages, have
settings, read the list of packages, and keep a few values with a published version. It is a folder with a description and a
program or a Windows PowerShell 5.1 script.

A plugin runs beside the tool, as a program of its own. One that crashes or hangs doesn't take the wizard with it, and **Stop** ends
it with everything it started. Building, publishing and changing records stays with the tool.

⚠ **A plugin can do everything that the person who starts it can do.** Nothing locks it in. So an administrator of the PC approves
each version first.

## Approve one
1. Look at what it is. Read the script, or be sure that you trust its maker.

🟦 **NORMAL** · PowerShell 5.1 · your PC · read-only · ✏️ edit first: the folder
```powershell
.\packager.exe plugin show ".\Plugins\Packager.StatusReport"
```
2. The last line of the answer is the command that approves exactly those files. Run it as administrator.

🟥 **ELEVATED** · PowerShell 5.1 · your PC · makes changes (copies the plugin to Program Files) · ✏️ edit first: the fingerprint
```powershell
.\packager.exe plugin approve ".\Plugins\Packager.StatusReport" --fingerprint <fingerprint>
```
3. Open the wizard again, without administrator rights.

- The approved copy is in `Packager Plugins` in Program Files, where only administrators can change files. Its fingerprint, one
  SHA-256 for all of its files, is checked when the wizard opens and again before each start. A plugin that changed is not used.
- A new version has to be approved again. Until then, the old one stays.
- Approval counts for one PC. `plugin remove <plugin>` takes it away.
- **Plugins don't run in a wizard with administrator rights,** because they would get those rights too.

## Use one
- **Plugins** and **Package > Plugins** hold the actions. **Plugins > Manage plugins** shows who approved what, and holds the
  settings. The tick there only counts for you.
- `PackagerWizard.exe --no-plugins` opens the wizard without any, for when one is in the way.
- On the command line, `packager plugin run <plugin> <action>` shows the first page with its answers and stops. Change them with
  `--answer <name=value>`, and add `--yes` to go on.
- **Time limit:** on the command line a plugin is ended after 60 minutes with everything it started, because nobody may be there to
  press Stop. Give it more with `--timeout <minutes>`, up to 1440. The command then ends with code 2. The wizard has no limit.

## The plugins that come with the tool
They are in the folder `Plugins` beside the tool. An administrator approves each one on your PC before its first use.

**[Status report](../src/Plugins/Packager.StatusReport/README.md)** writes a CSV or HTML file with your packages, their status and what
needs attention. It connects to nothing.

**[Metrics](../src/Plugins/Packager.Metrics/README.md)** shows which packages are behind, missing or failing in Intune and BMC, which
have known security holes, and what waits in the wizard. Other plugins supply those numbers. CVE lookup gives those about security
holes, and Log collector those about failed runs. Nothing that comes with the tool gives those about Intune and BMC yet, so they say "Not known". It connects to nothing. To see it
filled, try the sample `SamplePlugins\Sample.Numbers`. It also saves the totals of each day for everybody, without names ([decision 0028](decisions/0028-keep-daily-totals-in-the-shared-folder.md)).

**[CVE lookup](../src/Plugins/Packager.CveLookup/README.md)** finds the known security holes of your published versions, for the page Metrics.
It connects to two public lists, `services.nvd.nist.gov` and `www.cisa.gov`, and sends only the names of products that you approved
([decision 0014](decisions/0014-link-products-by-hand.md)).

**[App discovery](../src/Plugins/Packager.AppDiscovery/README.md)** shows which apps are installed on your PCs without a package, from a report
that you exported from BMC, Intune or another system. It keeps no names of PCs or people, and connects to nothing
([decision 0020](decisions/0020-app-list-from-a-report.md)).

**[Version check](../src/Plugins/Packager.VersionCheck/README.md)** asks winget, Microsoft's public list of apps, for newer versions of what you
published, and adds what CVE lookup and App discovery know. It only sends the public names of apps that you linked, to
`cdn.winget.microsoft.com`, and downloads no installer ([decision 0021](decisions/0021-ask-winget-through-its-module.md)).

**[Log collector](../src/Plugins/Packager.LogCollector/README.md)** shows which packages fail on your PCs, how often, and whether it gets
worse. A script on each PC puts small, cleaned results in a shared folder, and the plugin reads that folder. It can save a cleaned text for an
AI assistant, and gives Metrics numbers without names of PCs. It connects to no address
([decision 0022](decisions/0022-results-through-a-shared-folder.md)).

**[News by email](../src/Plugins/Packager.Notifications/README.md)** sends one short email when something needs attention, such as a security
hole or the same failure on many PCs, from what the other plugins found out. It goes out from your own work account through
`graph.microsoft.com`, after you saw the text, and Windows does the sign-in. It can also run every workday
([decision 0023](decisions/0023-send-email-with-windows-sign-in.md)).

**[Jira tickets](../src/Plugins/Packager.JiraTickets/README.md)** makes one ticket for each app that is out of date, after it searched for an
open one, and later tells the ticket that the new version is live. It sends the texts that you saw to your own site at `atlassian.net`, and
asks for your Jira token each time ([decision 0024](decisions/0024-ask-for-the-jira-token-each-time.md)).

**[What an installer changes](../src/Plugins/Packager.InstallChanges/README.md)** installs a package in Windows Sandbox, and lists what is new
or different afterwards and what the uninstall leaves behind. It suggests what to use for detection, updates and cleaning, and changes nothing
in the package ([decision 0025](decisions/0025-look-before-and-after-in-the-sandbox.md)).

**[HexHerald for Intune](../src/Plugins/Packager.HexHerald/README.md)** reads the list of apps in Intune with your own work account, and shows
which packages are older there and which are missing. You link each app to its package once. It connects to `graph.microsoft.com` and changes
nothing there. Metrics gets the same numbers ([decision 0026](decisions/0026-read-intune-first-and-link-by-hand.md)).

**[Import older packages](../src/Plugins/Packager.ImportPackages/README.md)** reads a package of the older packaging tool, shows what happens
to each of its values, and fills in a new package. You choose the installer and build it. It changes nothing in the older tool's folders, and
connects to nothing ([decision 0027](decisions/0027-import-as-choices-and-show-every-value.md)).

**[Prepare an installer](../src/Plugins/Packager.PrepareInstaller/README.md)** is for downloads that need a few steps before they can be
packaged, such as Adobe's. It follows a rule for each product, and never runs the download on your PC. For two of Microsoft's products,
their own signed program downloads the rest in Windows Sandbox. How to write a rule: [prepare installers by rules](prepare-rules.md).

## Write one
Start with a copy of `SamplePlugins\Sample.Starter` from the tool's folder, and follow the [plugin standard](plugin-standard.md): names,
versions, log, messages, tests, documents and the checklist. While you write it, no approval is needed:

🟦 **NORMAL** · PowerShell 5.1 · your PC · makes changes (whatever the plugin does) · ✏️ edit first: the folders and the action
```powershell
.\packager.exe plugin try "<plugin folder>" <action> --packages "<Packages folder for tests>"
```
It refuses your own Packages folder. Make one for tests with `packager folder`, and then choose your own again.

### Plugin.json
| Entry | What it is |
|---|---|
| `schemaVersion` | 1 |
| `id` | `Maker.Name`, also the name of the approved folder. Never change it |
| `name`, `version`, `maker`, `description` | For people. The version looks like 1.0.0 |
| `run` | The `.ps1` or `.exe` in the folder |
| `minimumToolVersion` | Optional. An older tool refuses the plugin |
| `connectsTo` | Optional. A list of addresses that it uses. The tool shows it to the administrator, and can't check it |
| `keepsFiles` | Optional. `true` when it needs a folder for files of its own. It is in `ownFolder` of the question, in the person's Windows profile |
| `supplies`, `reads` | Optional. The formats of [numbers](#numbers-for-other-plugins) that it gives to other plugins, or gets from them: `deployment`, `vulnerability`, `inventory`, `availableVersion`, `runResult` |
| `sharesChoices` | Optional. `true` when it keeps [choices](#question-and-answers) in the Packages folder for everybody |
| `actions` | 1 to 10. Each has an `id`, a `title`, `menus` (`plugins`, `package` or both), and `packages` |
| `settings` | Optional. A list of fields, as below. `scope` is `person` (the default) or `everyone` |

`packages` says what an action gets: `none` (the default), `one` or `several` selected packages, or `all` packages with their past
versions. On the checklist, the ticked packages are the selected ones, each with its live version, or its build when none is live. An entry that the tool doesn't know is an error, so a typing mistake shows at once.

### Fields
A field has a `key`, a `title`, and optionally a `hint`, a `value` and `required`. Its `kind` is `text` (the default), `long`, `yesno`,
`choice` with a list `choices`, `number`, `folder` or `file`. Every value is text, and for `yesno` it is `yes` or `no`.

There is no kind for a password, on purpose. The tool keeps no secrets, and a plugin must not either. Use Windows' own sign-in.

### Question and answers
The tool starts the plugin once for each step, writes one question as JSON to its standard input and closes it:
```json
{ "protocol": 1, "toolVersion": "0.4.0", "action": "all", "step": 1, "answers": {}, "state": null,
  "settings": { "title": "Package status" }, "theme": "System", "hiddenSystems": [], "packagesFolder": "…",
  "packages": [ { "type": "Applications", "name": "Sample.App", "app": "Sample App", "version": "1.0", "id": "1.0-b1",
    "status": "Published", "isLive": true, "madeAt": "2020-01-02T03:04:05Z", "publishedBy": "sample", "note": "",
    "downloadAddress": "", "updatesItself": "", "folder": "…", "intuneFolder": "…", "attention": [], "saved": {} } ] }
```
The question has only ASCII letters, with the others written as `\u00e9`. `id` is empty for a build that nobody published, and
`intuneFolder` is empty until the files for Intune are made. Only read from the folders of a package.
`theme` holds the colors of the wizard, `System`, `Light` or `Dark`, for a plugin that opens a window of its own.
`hiddenSystems` names the deployment systems that this person doesn't use, `Intune` or `BMC`. Leave them out of your pages. `attention` has no
warnings about them and `intuneFolder` is empty for a hidden Intune. When others read what you write, say what is left out.
`updatesItself` is `yes` or `no`, or empty when nobody answered that for the package.
`madeAt` is the time when the version was published, or when a build that nobody published was made.

The plugin answers on standard output in UTF-8, with **each answer on one line**:

| `type` | Entries | What the tool does |
|---|---|---|
| `progress` | `text` | Shows it and reads on. The others end the step |
| `page` | `title`, `intro`, `button`, `fields`, `rows` (each a `name` and a `value`), `numbers`, `charts`, `table`, `state` | Shows a page. Its button starts the next step, with what was entered in `answers` and your `state` unchanged |
| `problems` | `problems` (for each field key, what is wrong) and `text` | Shows the same page again with them |
| `done` | `result` (`success`, `warning`, `error` or `info`), `heading`, `text`, `next`, `folder`, `intake`, `newPackage`, `save`, `choices`, `data`, `partly` | Shows the result, with a button for the folder. With `intake`, a name, it opens **Add to Intake** with that folder and name filled in. With `newPackage`, a file with choices, it asks for the installer of a new package |

- **Lines that don't start with `{`**, and everything on standard error, go to the log. A line that starts with `Warning:` or `Error:`
  gets that level. The tool hides what looks like a password or a token, but never count on that.
- **`partly`** is `true` when part of what was asked for wasn't done. The command line then returns 1. A warning alone returns 0.
- **After a wrong entry, the number in `step` goes on.** So look at your `state` to know which page comes next, not at `step`.
- **Stop ends the plugin at once,** with everything that it started. A window that belongs to Windows, such as the one for Microsoft's sign-in,
  would stay open then. So around such a window, and only there, a program in C# keeps a `PluginStop`, and closes the window when its `Token` is
  cancelled. Another language makes the event `Local\Packager.Stop.<its own process ID>` itself. As long as it exists, Stop waits for it, at
  most 5 seconds. After that the plugin is ended all the same, and the wizard says that a window may still be open.
- **After the last answer,** end within 5 seconds. Whatever still runs then is ended, also a program that you started.
- **`save`** keeps values with a published version: `[ { "type": "Applications", "name": "Sample.App", "id": "1.0-b1", "values": {
  "ticket": "T-1" } } ]`. Next time they are in `saved`. Other plugins don't get them, the package's history says that you did it, and
  an empty value removes one. It only works for packages in the question. Everybody can read `Record.json`, so keep no secrets there.
- **`choices`** keeps what counts for everybody and belongs to no version, such as which apps to ignore: `{ "app:sample": "ignore" }`. It
  needs `sharesChoices`. Each name has 1 to 400 signs and a text. An empty text removes it, and the others stay, also those that a
  colleague saved in the meantime. At most 1,000 in one answer and 20,000 in all. The question has all of them in `choices`. They are in
  the folder `Plugin choices` of the Packages folder, where everybody can read them, so keep no secrets and no names of people there.
- **`numbers`** are large numbers on top of a page, 8 at most, each with a `title`, a `value`, a `text` that says what it counts, and
  a `tag`. Choosing one shows only the rows of the table with that tag.
- **`charts`**, 3 at most, each have a `title`, a `text` that says what they count, a `kind` and 1 to 31 `bars`. `bars` are one below the
  other, for things with names. `days` are side by side, for days or months. Each bar has a `title`, a `value` (a whole number), and optionally a
  `tag`, which works as in `numbers`. The tool draws them, with the number beside each bar. A `value` of `null` shows as "Not known". Use it
  for what nobody counted, and never 0.
- **`table`** has `columns` (each a `key`, a `title` and a `kind`: `text`, `number` or `version`) and `rows`. A row has `cells` (a text
  for each column key), and optionally a `state` (`info`, `success`, `warning` or `error`), `tags` and a `detail` that shows when the row
  is selected. The wizard searches, sorts and saves it. A page with a table, and without `fields` and `button`, is the last one.
- **`intake`** is for files that should be packaged next. The person can change the name, and the tool makes the copy. It copies after
  your plugin ended, so keep the folder for at least a day.
- **`newPackage`** is the whole path of a file with the choices of a package, in the form that **Package > Export choices** makes. The tool
  checks it, asks for the installer, and shows every step. Keep the file in `ownFolder`. A program in C# writes one with `NewPackageChoices`
  in `Packaging.Core`. An answer has either `intake` or `newPackage`.
- **In a script,** use `Packager.Plugin.psm1`. It reads the question, writes the answer in UTF-8, and turns an error into an answer and
  a line in the log. The build puts it in the folder of each plugin that is a script.
- **In the `param` block of a script,** don't use `$PSScriptRoot`, `$PSCommandPath` or `$MyInvocation` as a default value. Windows
  PowerShell 5.1 leaves them empty there when the tool starts the script. Further down in the script they work.

### Numbers for other plugins
A plugin that connects to Intune, BMC or a list of security holes can supply numbers, and another one, such as Metrics, shows them.
Both say so in `Plugin.json`, so an administrator sees it before approving. The supplier ends with `data` in its `done` answer:
```json
{ "format": "deployment", "place": "Intune", "rows": [
  { "package": "Applications/Sample.App", "externalId": "1", "externalName": "Sample App", "version": "1.0", "failed": 2 } ] }
```
`place` is the system or the list that the numbers are about.

| Format | Needed in each row | Optional |
|---|---|---|
| `deployment`, one row for each app there | `package` (`Type/Name` from the question, or empty when it is none of ours), `externalId`, `externalName` | `version`, `assigned`, `installed`, `failed`, `pending`, `notInstalled` (numbers of PCs), `sourceTime` |
| `vulnerability`, one row for each package and CVE | `package`, `version`, `publishedId` (the `id` from the question), `result`: `Affected`, `Check by hand`, `None found` or `Not linked`. For `Affected` also `cve`, `severity`, `attacked` and `basis` | `score`, `fixedIn`, `total` (how many there are, when only the worst are sent) |
| `inventory`, one row for each installed app and version | `name`, and `package` (or empty when it is none of ours) | `publisher`, `version`, `installed` (number of PCs), `isFew`, `sourceTime` |
| `availableVersion`, one row for each package | `package`, and `result`: `Found`, `Not found` or `Not linked` | `externalId` (its name in that list), `version` (the newest one there), `sourceTime` (when that list was made, if it can be older than the question) |
| `runResult`, one row for each package, version, action, code, step and day | `package` (or empty when it is none of ours), `name`, `action`, `exitCode`, `day` (such as 2020-01-02), `runs`, `isFailure` | `version`, `step`, `pcs`, `repeating` (PCs with more than one such run that day) |

- **For an app on few PCs,** send `isFew` as `true` instead of `installed`, because a rare app can point to one person.
- **Leave out what you don't know.** It shows as "Not known". Never send 0 for it.
- **There is no place for the name of a PC or a person,** and a row with an entry that isn't in the format is refused, with the whole
  answer.
- The tool adds the supplier, its version and the time, and keeps only the last answer about each place. That file is in the
  person's own Windows profile, so two packagers can see numbers of different ages.
- A plugin with `reads` gets them in the question as `data`: a list of objects with `supplier`, `supplierName`, `supplierVersion`, `takenAt`,
  `format`, `place` and `rows`.
- This is an agreement, not a lock ([decision 0012](decisions/0012-plugins-supply-numbers.md)). A plugin has the rights of the person, and could read that file anyway.

Why it works this way: [decision 0009](decisions/0009-plugins-run-beside-the-tool.md).
