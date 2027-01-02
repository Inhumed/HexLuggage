# Can BMC publish a package when its version is approved?

⚠ **Not tried yet.** Nobody has run these steps in BMC Client Management. Menu names may differ a little in your version.

These are tests 7 and 8 of the plan. They go on where [tests 1 to 4](README.md) end, so do them **before you clean up**, and only when
tests 1 and 3 passed.

| Test | Question |
|---|---|
| 7 | Can a group start the rule that publishes a package, as soon as the list says Validated? |
| 8 | Does a step after the publishing run only when the package is really published? |

Everything happens on the **packager device**. The test PC isn't used. Plan an hour, most of it waiting.

🛑 **This repository is public.** Keep your results somewhere private. Don't put them, or any company, user, server or device name, in
a file, issue or pull request here.

## Prepare
1. Remove `[Test] Install Test.Sample` from the group `[Test] Older than list` and from the test PC. Otherwise that PC would get the larger
   package below. Keep the rule itself, because its first step shows the checksum.
2. If you copied the files before these steps were here, copy the newer ones too:

🟪 **ELEVATED** · PowerShell 5.1 · packager device · makes changes (copies test files) · ✏️ edit first: the folder of the extracted ZIP · untested
```powershell
Copy-Item -Path "<extracted folder>\tests\bmc-updates\files\*" -Destination "C:\Program Files\PackagingTest" -Recurse -Force
```

3. Make the package larger, so that publishing takes a while. This adds one file of 100 MB with random content:

🟪 **ELEVATED** · PowerShell 5.1 · packager device · makes changes (one test file) · untested
```powershell
$bytes = New-Object -TypeName byte[] -ArgumentList 100MB
(New-Object -TypeName System.Random).NextBytes($bytes)
[System.IO.File]::WriteAllBytes("C:\Program Files\PackagingTest\Test.Sample\large.bin", $bytes)
```

4. Add a second step to the rule `[Test] Publish Test.Sample`: Run Program, with the command below.
5. In the first step, **Publish Package to Master**, look for the setting that stops the rule when the step fails. BMC's manual names a tab
   Workflow with the stop conditions. **Note its name and the choices.** Choose the one that ends the rule.

🟫 **PASTE IN APP** · BMC, the Run Program step
```text
cmd.exe /d /c ""C:\Program Files\PackagingTest\Write-Receipt.cmd""
```

## Test 7: does a group start the publishing?
### The query
Make a device query of the free SQL kind, named `[Test] Publish when validated`. Put in the same three numbers as in test 3: `LISTNAME`,
`LISTSTATUS`, and last `LIST`. The same text is in `files/Query-Publish.sql`.

🟫 **PASTE IN APP** · BMC, the query's SQL tab · ✏️ edit first: the three words · untested
```sql
SELECT DISTINCT Devices.DeviceName
FROM Devices
INNER JOIN CustInv_ObjType_LIST Live ON Devices.DeviceID = Live.DeviceID
WHERE Live.ATTR_LISTNAME = N'Test.Sample'
  AND Live.ATTR_LISTSTATUS = N'Validated'
ORDER BY Devices.DeviceName ASC
```

🛑 Look at the **Preview**. It may show the packager device and nothing else. If it shows any other device, stop here.

### A version that is only published
Each time below, the first window changes the list. Then run `[Test] Read list` on the packager device, and check its inventory.

🟪 **ELEVATED** · PowerShell 5.1 · packager device · makes changes (replaces two test files) · untested
```powershell
Set-Location -LiteralPath "C:\Program Files\PackagingTest"
Copy-Item -LiteralPath "List-1.12-Published.txt" -Destination "List.txt"
Set-Content -LiteralPath "Test.Sample\content.txt" -Value "three" -Encoding ASCII
```

1. Make the device group `[Test] Publish`, and assign the query to it under Dynamic Population. Reevaluate it. **It is empty.**
2. Remove the packager device from the rule `[Test] Publish Test.Sample`, so only the group can start it. Then assign the rule to the group,
   to run once and at once.
3. **Note the checksum** in the first step of `[Test] Install Test.Sample`.

### The version is approved
🟪 **ELEVATED** · PowerShell 5.1 · packager device · makes changes (replaces a test file) · untested
```powershell
Set-Location -LiteralPath "C:\Program Files\PackagingTest"
Copy-Item -LiteralPath "List-1.12-Validated.txt" -Destination "List.txt"
```

4. Run `[Test] Read list`, and reevaluate the group. The packager device is the only member.
5. Start nothing by hand. After about 15 minutes, look at the checksum again and at `receipts.txt` with the window below.
   **Note whether the checksum changed, and whether there is a line that ends with `published three`.**

🟦 **NORMAL** · PowerShell 5.1 · packager device · read-only
```powershell
Get-Content -LiteralPath "C:\Program Files\PackagingTest\receipts.txt"
```

### The next version
🟪 **ELEVATED** · PowerShell 5.1 · packager device · makes changes (replaces a test file) · untested
```powershell
Set-Location -LiteralPath "C:\Program Files\PackagingTest"
Copy-Item -LiteralPath "List-1.12-Deployed.txt" -Destination "List.txt"
```

6. Run `[Test] Read list`, and reevaluate the group. It is empty again.

🟪 **ELEVATED** · PowerShell 5.1 · packager device · makes changes (replaces two test files) · untested
```powershell
Set-Location -LiteralPath "C:\Program Files\PackagingTest"
Set-Content -LiteralPath "Test.Sample\content.txt" -Value "four" -Encoding ASCII
Copy-Item -LiteralPath "List-1.13-Validated.txt" -Destination "List.txt"
```

7. Run `[Test] Read list`, and reevaluate the group. The packager device is a member again.
8. Start nothing by hand. After about 15 minutes, **note whether the checksum changed again, and whether there is a line that ends with
   `published four`**. If not, look once more after an hour.

**Passes when** the rule ran both times that the device joined the group, and never while the group was empty.

## Test 8: does the receipt come only after the publishing?
### When publishing works
1. Write `five` into `content.txt`, as above, and **note the checksum**.
2. Open the folder `C:\Program Files\PackagingTest` beside BMC. Run `[Test] Publish Test.Sample` on the packager device by hand.
3. As soon as `receipts.txt` has its new line, open `[Test] Install Test.Sample`. **Note whether the checksum is already the new one.**
   If it is still the old one, **note how many minutes** it takes to change.

### When publishing fails
The package's folder gets another name, so BMC finds no files. The second step works without that folder, so it would still write a line.

🟪 **ELEVATED** · PowerShell 5.1 · packager device · makes changes (renames a test folder) · untested
```powershell
Rename-Item -LiteralPath "C:\Program Files\PackagingTest\Test.Sample" -NewName "Test.Sample.away"
```

4. Run `[Test] Publish Test.Sample` by hand.
5. **Note the status of the first step, and whether `receipts.txt` got a line that ends with `published nothing`.**
6. If BMC reports no error for the first step, **note that** too. Then BMC doesn't notice missing files, and the receipt proves less.

**Passes when** the receipt came after the new checksum, and no receipt came when the publishing failed.

## What to note
🛑 Copy this table to a private place and fill it in there, not in this repository.

| Test | Question | Answer |
|---|---|---|
| 7 | Which choices does the stop condition have, and where is it? | |
| 7 | Did the preview show only the packager device? | |
| 7 | Did the rule run the first time in the group? After how many minutes? | |
| 7 | Did it run again the second time? After how many minutes? | |
| 7 | Did it ever run while the group was empty? | |
| 8 | Was the new checksum there when the receipt came? If not, how much later? | |
| 8 | What was the status of the publishing step when it failed? | |
| 8 | Was there a receipt when it failed? | |

## Clean up
🛑 This deletes things in BMC and can't be undone. Delete only what this page names.

1. Remove `[Test] Publish Test.Sample` from the group `[Test] Publish`, and then delete the group and the query `[Test] Publish when validated`.
2. Do the [clean-up of tests 1 to 4](README.md#clean-up). It deletes the rest, also the folder with the large file.
