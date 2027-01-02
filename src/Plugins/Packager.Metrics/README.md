# Metrics

Shows on one page which packages are behind, missing or failing in Intune and BMC, which have known security holes, and what waits in
the wizard. It can also save the totals of each day, show them as trends, write a monthly report and publish a web page for people without
the tool.

## What it does
It compares your live packages with the last numbers from other plugins, and puts the most urgent ones first.

## What it needs
- The packaging tool 0.4.0 or newer. No sign-in, no internet and no administrator rights.
- Other plugins that supply the numbers. Without them, those numbers say "Not known".

## How to use it
1. Start the plugins that supply numbers, to get new ones. Nothing refreshes by itself.
2. Choose **Plugins > Metrics**. Under the large numbers is the age of each source.
3. Choose a large number to see only its packages, search or sort the table, and select a row to read more.
4. With the plugin Log collector you also see how many installs, uninstalls and repairs failed on the PCs, and a chart for each day.
5. **Save for Excel** writes the rows that you see to a file.

## See the trends
**Plugins > Trends** shows the last 12 months: packages with known security holes, packages with a newer version out, and how many versions you
published. The table below says how many packages there were, because 5 of 20 is worse than 5 of 90.

A month without a saved count says "Not known". Published versions are known from your first package on, because your own records have them.

## Write the monthly report
**Plugins > Monthly report** asks for the month and a folder, and writes one web page for a manager or an audit. Print it in the browser to save
it as a PDF. It has the numbers compared with the month before, the charts, the open security holes, and what you published.

It lists at most ten apps with security holes. For a past month, the list is only there when the last lookup is from that month or from the
week after it, because the saved totals have no names of apps.

## Publish the dashboard
This puts the page `packages.html` in a folder, for people who don't have the tool.

1. Make a folder on a share, outside the Packages folder.
2. ⚠ Set its rights first. The page names the apps with open security holes and their CVE numbers, and everybody who can open the folder can read
   them. Readers only need to read. Only the person who publishes needs to write.
3. Choose **Plugins > Publish the dashboard**, and the folder.
4. To renew it each day, enter the same folder in **Save the totals every day**.

The page says when it was made. When no new one came for three days, it shows a warning. Nobody needs to sign in or install anything to read
it, and it loads nothing from anywhere. SharePoint Online doesn't show such a page, it only downloads it.

## Save the totals of each day
A day that nobody counted can't be added later, so start early. One person in the team is enough.

1. Start the plugins that supply numbers.
2. Choose **Plugins > Save today's totals**, within a day. It shows each total first.
3. To have it done for you, choose **Plugins > Save the totals every day**. You get a small script that makes a scheduled task. Read it, and run
   it without administrator rights. It works while you are signed in. After a day on which the PC was off, it runs when you are back.

Everybody sees the same history only when all use the same Packages folder on a network share. With a Packages folder on your own PC, the
history is yours alone.

- **Kept:** each day for 13 months, and after that the last count of each month for 5 years.
- **Numbers older than a day** are not saved, because they would say something about a day on which nobody looked.
- **Twice on one day:** the newer count replaces the older one.

## What it reads, changes and sends
- **Reads:** your packages with their versions and status, and the last numbers that other plugins supplied on this PC.
- **Changes:** the totals in the folder `Plugin choices` of your Packages folder, after you press the button. They are counts only, such as
  "3 of 86". Everybody who can open that folder can read them, also people who can't open Intune.
- **Writes:** the monthly report, the dashboard and the script for the scheduled task, when you ask for them, in the folder that you choose. It
  replaces only a dashboard that it made itself.
- **Sends:** nothing. It connects to nothing. No name of a PC or a person is in the numbers, the report or the dashboard. The report and the
  dashboard do name apps with open security holes.

## Messages
| Message | What to do |
|---|---|
| Not known | Nobody supplied this number, or it can't be compared. It doesn't mean 0 or good |
| Too old to save | Start the plugin that the line names, and then save again |
| It has a packages.html that this tool did not make | Choose another folder, or move that file away |
| There is nothing to save | No plugin supplied numbers on this PC yet. Start one of them first |
| The metrics could not be counted | Start the plugins that supply the numbers again, and then this page. If it stays, send the tool's log to the team |
| The dashboard was not published | On a share you need the right Change there. Somebody can also have the page open in a program that locks it |

## Known limits
- When you hide Intune or BMC in the tool, the pages and the monthly report leave it out. The report says so at the end when there are counts
  for it. The saved totals still hold it, because others share them, so it comes back with its past months.
- You only see numbers that were supplied in your own Windows profile. A colleague can see others.
- Versions that aren't numbers with dots can't be compared, and count as not known.
- "None found" for security holes means that no list names this version. That is no promise that it is safe.

## Who helps
The team that gave you the packaging tool.
