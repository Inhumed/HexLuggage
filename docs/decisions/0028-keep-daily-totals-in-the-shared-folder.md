# 0028. The totals of each day are kept in the shared folder, without names

- **Date:** 2027-01-01
- **Status:** Accepted

## Context
People want to see whether fewer apps are outdated or vulnerable than some months ago. The tool keeps only the last answer about each source,
and only in one person's Windows profile ([decision 0012](0012-plugins-supply-numbers.md)). A day that nobody counted can't be added later.

## Decision
- The plugin Metrics saves one entry for each day and source: how many packages were counted, affected and not known. It names no app, PC or
  person.
- The entries are shared choices of the plugin, in the folder `Plugin choices` of the Packages folder. So no package file changes, and the tool
  didn't have to change either.
- An entry belongs to the day on which the source was read, and a count older than a day is not saved. So an old number never looks new.
- Each day stays for 13 months, and after that the last counted day of each month for 5 years.

## Alternatives considered
- **All numbers in the Packages folder:** it would allow more reports later, but it would show everybody which apps are behind in Intune.
  Decision 0012 refused that, and still does.
- **A history in each person's profile:** nobody else would see it, and it would be lost with the PC.
- **A count at every start of the page Metrics:** nothing to remember, but opening a page would then change something without asking.

## Consequences
- Everybody who can open the Packages folder can see how many apps are behind or vulnerable, but not which ones.
- People share a history only when they use the same Packages folder.
- A question about one app in the past, such as how long a hole was open, can't be answered from it.
