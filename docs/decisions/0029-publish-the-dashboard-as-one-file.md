# 0029. The dashboard is one file in a folder, and the folder's rights protect it

- **Date:** 2027-01-01
- **Status:** Accepted

## Context
People without the tool want to see the numbers, and which apps have open security holes. They may know them, but they have no rights in Intune
or in the Packages folder. The page should be renewed about once a day.

## Decision
- The plugin Metrics writes one web page, `packages.html`, in a folder that the person chooses. It needs no server and loads nothing.
- The page names the apps with open security holes and their CVE numbers. Who can read that is decided by the rights of the folder, and the tool
  says so before it publishes. It refuses a folder inside the Packages folder.
- The scheduled task that saves the totals also publishes the page, on one person's PC while that person is signed in.
- The page knows when it was made, and warns in the browser when it is three days old. The PC that publishes it can't tell anybody that it is off.
- The new page is complete before it replaces the old one, and only a page that the plugin made is ever replaced.

## Alternatives considered
- **SharePoint Online:** it downloads a web page instead of showing it, and blocks .aspx files on most sites. A PDF on a SharePoint page could
  work and can come later.
- **Counts only, without names of apps:** safe to show to everybody, but the readers need to know which apps.
- **A web server with a sign-in:** it could check each reader, but somebody would have to run it.

## Consequences
- With wrong rights on the folder, more people see the list than should. The tool can't see that.
- A copy of the page that somebody makes stays readable, and it keeps the day on which it was made.
