# App discovery

Shows which apps are installed on your PCs without a package, and which versions of your own apps are in use. It reads a report that you
exported, such as one from BMC or Intune.

## What it does
It counts the apps in the report, and keeps only four facts about each one: name, publisher, version and number of PCs. Then you say once
for each app whether it has a package, is worth one, or can be ignored.

## What it needs
- The packaging tool 0.4.0 or newer. No sign-in, no internet and no administrator rights.
- A report of the installed software as CSV or XML. An Excel file has to be saved as CSV first. An HTML or PDF file doesn't work.

## How to use it
1. Export the report. One row for each app with a number of PCs is best. One row for each PC and app works too.
2. **Plugins > Read a report of installed apps.** Choose the file, and then which column holds what. The next time it knows your columns.
3. Look at the list of the most common apps. ⚠ **If you see names of PCs or people there, close the window:** the wrong column is chosen,
   and nothing was kept yet.
4. **Plugins > Sort the installed apps.** It shows up to 40 apps that nobody sorted yet, the most common ones first. Your choices count for
   everybody who uses the same Packages folder, and also for the next report.
5. **Plugins > Installed apps** shows the result. Choose a large number to see only those apps.

To change a choice later, sort again and choose **All, to change something**.

## What it reads, changes and sends
- **Reads:** the report, and the names and versions of your packages.
- **Changes:** your choices, in the folder `Plugin choices` of the Packages folder, and the counted apps in your own Windows profile. Each
  packager reads a report of their own. The report itself stays as it is.
- **Sends:** nothing.
- **Names of PCs and people:** it passes over every column that you didn't choose. An app on fewer than 5 PCs shows no number, because a rare
  app can point to one person. That limit is a setting for everybody, under **Plugins > Manage plugins**.

## Messages
| Message | What to do |
|---|---|
| The report could not be read | The text says why. Nothing was saved. Check the file, or export it again |
| This is an Excel file | Open it in Excel, and save it as CSV |
| The column … is in the file twice | Rename one of them in the report, or export it with other columns |
| No row has an app with these columns | The chosen column for the name or for the number is not the right one |
| The report was changed in the meantime | Somebody saved the file again while you looked at it. Start again |
| The rarest ones didn't fit | The report has more than 8,000 versions of apps. The most common ones are kept |

## Known limits
- **Nothing refreshes by itself.** The page says how old the report is. Its time is the one of the file, so a copied file can look newer
  or older.
- It only knows the PCs in the report.
- **PCs are counted by rows.** A PC that is in the report twice with the same app counts twice, also when it has two versions of it.
- A package is suggested only when the name and the maker are the same. Your package has to be named `Maker.Name` for that.
- A version such as "2020 spring" can't be compared, so Older, Same and Newer stay empty.

## Who helps
The team that gave you the packaging tool.
