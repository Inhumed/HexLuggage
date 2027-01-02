# Prepare an installer

Does the steps that some downloads need before they can be packaged, such as unpacking them and adding the newest update. What to do for
each product is in a rule.

## What it does
It copies the download to a folder of its own, follows the rule, checks the result and offers it for `Intake`. Your files stay as they are.

There are rules for Adobe Acrobat Reader (also together with Acrobat), SQL Server Management Studio 22, Microsoft 365
Apps and Microsoft Teams.

## What it needs
- The packaging tool 0.4.0 or newer. No administrator rights.
- 7-Zip for most downloads from Adobe.
- Windows Sandbox for SQL Server Management Studio and Microsoft 365 Apps, because their own program downloads the rest in it. That takes a few GB.

## How to use it
1. Choose **Plugins > Prepare an installer**, and then the download or a folder with an unpacked one.
2. Read the steps, choose the update if the page asks for one, and press **Prepare**.
3. **Add to Intake** opens with the finished folder.

**Settings:** a folder with your own rules, for everybody who uses the same Packages folder. How to write one is in the tool's guide
"Prepare installers by rules".

## What it reads, changes and sends
- **Reads:** the download, the update and the rules.
- **Changes:** writes a copy in your Windows profile, which is deleted after you added it to `Intake`, or after a day.
- **Sends:** nothing by itself. For the two products that need Windows Sandbox, Microsoft's signed program runs there and downloads from `aka.ms`,
  `download.visualstudio.microsoft.com` and `officecdn.microsoft.com`. The page shows its arguments first. ⚠ The tool can't keep that
  program from using other addresses of Microsoft.

## Messages
| Message | What to do |
|---|---|
| This file was signed by ... | It isn't from the maker. Download it again from the maker's own site |
| ... is missing | Install 7-Zip, or download the file again. The maker may also have changed the download, and then the rule needs a change |
| The rule was changed in the meantime | Start again, and read the steps once more |
| The installer was not prepared | The text says why. Nothing was added to `Intake`. The tool's log has the details |

## Known limits
- ⚠ The rules for Microsoft's products were not tried with the real downloads yet.
- A package for Teams leaves Teams' own updates on.
- A `.zip` or a folder has no signature. Only the MSI and the updates in it are checked.
- It accepts no license for your organization, unless your own configuration says so.

## Who helps
The team that gave you the packaging tool.
