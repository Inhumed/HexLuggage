# 0020. The list of installed apps comes from a report file

- **Date:** 2027-01-01
- **Status:** Accepted

## Context
App discovery needs to know what is installed. BMC and Intune both have that, in tables with names of PCs and people. Each system, and each
company's report, has other columns. What somebody decides about an app has to count for all packagers.

## Decision
- The plugin reads a CSV or XML file that a person exported. It connects to nothing.
- The person says which column holds the name, publisher, version and number of PCs, and sees the most common apps before anything is kept.
  Every other column is passed over.
- An app on few PCs is kept without its number. The limit is a setting for everybody.
- Choices go to a file in the Packages folder, through the tool. The apps go to the person's own Windows profile, like all
  [numbers for other plugins](0012-plugins-supply-numbers.md).
- A package is suggested only when the name and the maker are the same. Nothing is linked without a person.

## Alternatives considered
- **Ask BMC or Intune directly:** always fresh, but it needs a sign-in and rights that a packager may not have. Those are plugins of their
  own, and can supply the same format later.
- **Look at the network or the PCs:** no report needed, but it needs rights on every PC.
- **Fixed column names for each system:** one page less, but it breaks with each report that somebody changed.

## Consequences
- The list is as old as the report, and the page says so.
- A wrong column could bring in names of PCs. That is why the apps are shown first. The plugin can't recognize such names by itself.
- Two packagers see the same choices, but each needs to read the report.
