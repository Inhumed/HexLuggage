# Can BMC publish and install updates by itself?

⚠ **Not tried yet.** Nobody has run these steps or files on Windows or in BMC Client Management. Menu names may differ a little in
your version. Only the logic of the query was checked, with made-up data in another kind of database.

The plan is that a new version of a package reaches the PCs with an older version without handwork in BMC. These four tests show
whether BMC can do that, before anything is built:

| Test | Question |
|---|---|
| 1 | Does a rule that publishes a package also update the checksum in the install rule? |
| 2 | What happens when it publishes a package that didn't change? |
| 3 | Can one query compare the version on each PC with a list that another device holds? |
| 4 | Does the install rule run again when a PC comes back into a group? |

The only thing they do on a PC is add a line to a text file. You need two devices: the **packager device**, which holds the package
folders for BMC, and one **test PC**. Tests 1 and 2 belong together, and so do 3 and 4. If time is short, do 1 and 2 first. If
something doesn't match, note what you see and stop that pair.

Two more tests follow in [Publishing.md](Publishing.md): whether BMC can also publish by itself once a version is approved. They need what
tests 1 and 3 set up, so do them before you clean up.

🛑 **This repository is public.** Keep your results somewhere private. Don't put them, or any company, user, server or device name, in
a file, issue or pull request here.

## The files
Read them before you use them. They are short.

| File | Holds |
|---|---|
| [`files/Test.Sample/Write-TestRun.cmd`](files/Test.Sample/Write-TestRun.cmd) | The whole test package: it adds one line to `runs.txt` |
| [`files/Test.Sample/content.txt`](files/Test.Sample/content.txt) | One word, which test 1 changes |
| `files/List-1.10.txt`, `List-1.11.txt` | The list with the newest version |
| `files/Report-1.9.txt`, `Report-1.10.txt`, `Report-1.20.txt` | What a PC reports about its version |
| [`files/Query.sql`](files/Query.sql) | The query for tests 3 and 4 |

## Prepare both devices
On this repository's first page, choose **Code > Download ZIP** and extract it. Then do this on both devices. It makes one new
folder that only administrators can change.

🟪 **ELEVATED** · PowerShell 5.1 · packager device and test PC · makes changes (creates one folder) · ✏️ edit first: the folder of the extracted ZIP · untested
```powershell
New-Item -ItemType Directory -Path "C:\Program Files\PackagingTest"
Copy-Item -Path "<extracted folder>\tests\bmc-updates\files\*" -Destination "C:\Program Files\PackagingTest" -Recurse
```

## Test 1: does scheduled publishing update the rule?
1. In the Package Factory on the packager device, make a custom package named `Test.Sample.cst`:
   - **Files:** the contents of `C:\Program Files\PackagingTest\Test.Sample`
   - **Destination path:** `C:\Program Files\PackagingTest\Received`
   - **Force Reassignment:** off
2. Publish it by hand.
3. Make the operational rule `[Test] Install Test.Sample` with two steps: install the package, then Run Program with the command
   below.
4. Assign it to the test PC only, and let it run once.
5. On the test PC, look at `runs.txt` with the second window below. It has one line that ends with `content one`.
6. In the rule's first step, **note the checksum**.

🟫 **PASTE IN APP** · BMC, the Run Program step
```text
cmd.exe /d /c ""C:\Program Files\PackagingTest\Received\Write-TestRun.cmd""
```

🟦 **NORMAL** · PowerShell 5.1 · test PC · read-only
```powershell
Get-Content -LiteralPath "C:\Program Files\PackagingTest\runs.txt"
```

Now change the package, and let a rule publish it:

🟪 **ELEVATED** · PowerShell 5.1 · packager device · makes changes (one word in a test file) · untested
```powershell
Set-Content -LiteralPath "C:\Program Files\PackagingTest\Test.Sample\content.txt" -Value "two" -Encoding ASCII
```

7. Make the rule `[Test] Publish Test.Sample` with one step, **Publish Package to Master**: type Custom Packages, name
   `Test.Sample.cst`.
8. Assign it to the packager device only, and let it run once.
9. Open `[Test] Install Test.Sample` again and **note the checksum**. Don't change or import anything.
10. After about 15 minutes, and before you start anything, look at `runs.txt`. **Note whether a line was added by itself.**
11. If not, run the install rule again on the test PC, and look once more.

**Passes when** the checksum changed by itself, and the newest line ends with `content two`.

## Test 2: what does publishing without a change do?
1. Change nothing in the folder. Run `[Test] Publish Test.Sample` again.
2. **Note the checksum** in the install rule.
3. After about 15 minutes, look at `runs.txt` again.

**Passes when** the checksum is the same as at the end of test 1, and `runs.txt` has no new line.

## Test 3: does BMC accept the query?
### Put the sample files in place
The list says that version 1.10 is the newest. The test PC reports 1.9, and the packager device reports 1.20, so only the test PC is
older. BMC stores versions as text, and as text 1.9 counts as higher than 1.10. That is why each line ends with a second version,
with every number filled up to ten digits. The query compares that one.

🟪 **ELEVATED** · PowerShell 5.1 · packager device · makes changes (copies two test files) · untested
```powershell
Set-Location -LiteralPath "C:\Program Files\PackagingTest"
Copy-Item -LiteralPath "List-1.10.txt" -Destination "List.txt"
Copy-Item -LiteralPath "Report-1.20.txt" -Destination "Report.txt"
```

🟪 **ELEVATED** · PowerShell 5.1 · test PC · makes changes (copies one test file) · untested
```powershell
Set-Location -LiteralPath "C:\Program Files\PackagingTest"
Copy-Item -LiteralPath "Report-1.9.txt" -Destination "Report.txt"
```

### Make the two reading rules
Both have the same four steps. If you already have a rule that reads a file into the custom inventory, you can copy that one.

| # | Step | Settings |
|---|---|---|
| 1 | File Analysis via Regular Expression | In the next table |
| 2 | Update Custom Inventory | File `../data/CustomInventory/CustomInventory.xml`, and every option on |
| 3 | Wait | 5 seconds |
| 4 | Upload Custom Inventory | Every option on |

| Setting of step 1 | `[Test] Read list` | `[Test] Read report` |
|---|---|---|
| File path | `C:\Program Files\PackagingTest\List.txt` | `C:\Program Files\PackagingTest\Report.txt` |
| Custom inventory object name | `PackagingTestList` | `PackagingTestReport` |
| List of attribute names | `PackageID;Version;Status;VersionKey` | `PackageID;Version;Present;VersionKey` |
| Delete previous entries | On | On |
| Maximum number of entries | 0 | 0 |
| Generate error if not found | On | On |
| Assign the rule to | The packager device **only** | The packager device and the test PC |

The regular expression is the same for both:

🟫 **PASTE IN APP** · BMC, File Analysis via Regular Expression
```text
^([^|]+)\|([^|]+)\|([^|]+)\|([^|]+)$
```

Run both rules. Then check in the custom inventory of both devices that the values have arrived.

### Find the numbers
BMC gives each object and attribute a number. To see them, make a throwaway query for each object, with one criterion for each
attribute. Use the attribute's own name as the value, and then open the SQL tab.

⚠️ **DON'T RUN** · example of what the SQL tab may show, with made-up numbers
```sql
... CustInv_ObjType_1111 ... ATTR_501 LIKE N'%PackageID%' ... ATTR_503 LIKE N'%Present%' ... ATTR_504 LIKE N'%VersionKey%'
```

Here `PackageID` is number 501. Write down these eight, and put each in the query in place of the word:

| Word in the query | Number of |
|---|---|
| `REPORTNAME`, `REPORTPRESENT`, `REPORTKEY` | `PackageID`, `Present` and `VersionKey` of `PackagingTestReport` |
| `LISTNAME`, `LISTSTATUS`, `LISTKEY` | `PackageID`, `Status` and `VersionKey` of `PackagingTestList` |
| `REPORT` | The object `PackagingTestReport` itself |
| `LIST` | The object `PackagingTestList` itself |

With find and replace, go from top to bottom. `REPORT` and `LIST` come last, because the other words contain them.

### Try the query
Make a device query of the free SQL kind, named `[Test] Older than list`. Paste the text and look at the **Preview** tab. The same
text is in `files/Query.sql`.

🟫 **PASTE IN APP** · BMC, the query's SQL tab · ✏️ edit first: the words in the table above · untested
```sql
SELECT DISTINCT Devices.DeviceName
FROM Devices
INNER JOIN CustInv_ObjType_REPORT Pc ON Devices.DeviceID = Pc.DeviceID
INNER JOIN CustInv_ObjType_LIST Live ON Live.ATTR_LISTNAME = Pc.ATTR_REPORTNAME
WHERE Pc.ATTR_REPORTNAME = N'Test.Sample'
  AND Pc.ATTR_REPORTPRESENT = N'Yes'
  AND Pc.ATTR_REPORTKEY < Live.ATTR_LISTKEY
  AND Live.ATTR_LISTSTATUS IN (N'Validated', N'Deployed')
ORDER BY Devices.DeviceName ASC
```

**Passes when** the preview shows the test PC and nothing else. If BMC refuses the query, **note its message**.

## Test 4: does the rule run again when a PC comes back?
🛑 Start only when the preview in test 3 shows the test PC and nothing else.

### First time in the group
1. Remove the test PC from `[Test] Install Test.Sample`, so only the group can start the rule.
2. Make the device group `[Test] Older than list`, and assign the query to it under Dynamic Population. The query's status must be
   **active**.
3. Choose **Edit > Reevaluate Members**. The test PC is the only member.
4. Assign `[Test] Install Test.Sample` to the group, to run once and at once.
5. **Note whether `runs.txt` got a new line.**

### Out of the group
The test PC now reports 1.10, as if it had been updated:

🟪 **ELEVATED** · PowerShell 5.1 · test PC · makes changes (replaces a test file) · untested
```powershell
Set-Location -LiteralPath "C:\Program Files\PackagingTest"
Copy-Item -LiteralPath "Report-1.10.txt" -Destination "Report.txt"
```

6. Run `[Test] Read report` on the test PC again, and check that its inventory shows 1.10.
7. Reevaluate the group. It is empty.
8. **Note whether the install rule is still listed on the test PC.**

### Back in the group
The list now says 1.11:

🟪 **ELEVATED** · PowerShell 5.1 · packager device · makes changes (replaces a test file) · untested
```powershell
Set-Location -LiteralPath "C:\Program Files\PackagingTest"
Copy-Item -LiteralPath "List-1.11.txt" -Destination "List.txt"
```

9. Run `[Test] Read list` on the packager device again, and check that its inventory shows 1.11.
10. Reevaluate the group. The test PC is a member again.
11. Start nothing by hand. After about an hour, **note whether `runs.txt` got another line**.
12. The next day, **note the group's Last Evaluation time**. It shows whether BMC checks the group by itself.

**Passes when** the rule ran both times that the PC joined the group.

## What to note
🛑 Copy this table to a private place and fill it in there, not in this repository.

| Test | Question | Answer |
|---|---|---|
| 1 | Did the checksum in the rule change by itself? | |
| 1 | Did the install rule run again by itself after the publishing? | |
| 1 | Does the newest line end with `content two`? | |
| 2 | Is the checksum the same after publishing without a change? | |
| 2 | Was there a new line in `runs.txt`? | |
| 3 | Did the preview show only the test PC? If not, what did it show or say? | |
| 4 | Did the rule run the first time in the group? | |
| 4 | Was the rule still on the PC after it left the group? | |
| 4 | Did the rule run again when the PC came back? | |
| 4 | When was the group last evaluated, the next day? | |

## Clean up
🛑 This deletes things in BMC and can't be undone. Delete only what this page names. Other rules on your server may start with
`[Test]` too. If you did the tests in [Publishing.md](Publishing.md), start with the clean-up there.

1. Remove `[Test] Install Test.Sample` from the group `[Test] Older than list`, and then delete the group and its query.
2. Delete the throwaway queries.
3. Delete the rules `[Test] Install Test.Sample`, `[Test] Publish Test.Sample`, `[Test] Read list` and `[Test] Read report`.
4. Delete the package `Test.Sample.cst`, on the master and in the Package Factory.
5. Delete the objects `PackagingTestList` and `PackagingTestReport`.
6. Delete the folder `C:\Program Files\PackagingTest` on both devices.
