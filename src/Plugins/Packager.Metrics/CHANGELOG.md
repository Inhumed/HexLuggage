# Changes

## 1.2.1, 2027-01-02
- **Trends** opens when a month has no saved count, as with everybody who starts. **Monthly report** opens. Version 1.2.0 ended with an error at
  both on Windows PowerShell 5.1.
- **Publish the dashboard** works again on a share where you have the right Change. Only the first page of 1.2.0 got there.

## 1.2.0, 2027-01-01
- Gets one more kind of numbers from other plugins: the newest version of each app.
- Saves something for the first time. **Save today's totals** puts the counts of a day in the Packages folder, where everybody who can open it
  can read them. They hold no name of an app, a PC or a person.
- **Trends** is a new page with the last 12 months, from those totals and your own records.
- **Monthly report** and **Publish the dashboard** write a web page in a folder that you choose. Both name the apps with open security holes, so
  the rights of that folder decide who can read them. They hold no name of a person or a PC.
- **Save the totals every day** writes a script for a scheduled task. It can publish the dashboard too. The script also starts the plugins that
  you choose, and those go online.
- Leaves out Intune or BMC when you hide that system in the tool. The saved totals still count it, because others share them.

## 1.1.0, 2027-01-01
- Gets one more kind of numbers from other plugins: how often packages failed on the PCs, for each day. They hold no name of a PC.
- Shows them as a number, a column and a chart.

## 1.0.1, 2027-01-01
- An error shows what to do next, and its details are in the log.

## 1.0.0, 2027-01-01
- First version. Gets from other plugins: numbers about deployments and about security holes. It connects to nothing.
