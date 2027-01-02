# Status report

Writes a list of your packages to a new CSV or HTML file, with their status and what needs attention.

## What it does
It lists every live package and every build that waits. For past versions too, tick the box.

## What it needs
The packaging tool 0.4.0 or newer. No sign-in, no internet and no administrator rights.

## How to use it
1. Choose **Plugins > Make a status report**. For only some packages, tick them and choose **Package > Plugins > Report on the
   selected packages**.
2. Choose the folder and the kind of file: CSV for Excel, or HTML to read.
3. Press **Make the report**. The button on the next page opens the folder.

**Settings:** the title of the report, for everybody who uses the same Packages folder, and your own folder for reports.

## What it reads, changes and sends
- **Reads:** names, versions, status, notes and who published them, which the tool gives it.
- **Changes:** writes one new file in the folder that you choose. It never replaces a file.
- **Sends:** nothing. It connects to nothing. ⚠ The report holds the names of the people who published, so share it only inside the team.

## Messages
| Message | What to do |
|---|---|
| This folder is not there | Choose another folder |
| There is nothing to report | Make a package first |
| The report was not made | Check that you can write in the folder and that the disk is not full, or choose another folder. The tool's log has the details |

## Known limits
- When you hide Intune or BMC in the tool, its warnings are not in the report. The title of the last column then says so, such as "Attention,
  without BMC".
- Dates are in this PC's time zone.
- When you stop it while it writes, a file that ends in `.packager-unfinished` can stay. The next report in that folder removes it after an
  hour.

## Who helps
The team that gave you the packaging tool.
