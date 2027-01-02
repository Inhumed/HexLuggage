# 0012. Plugins supply numbers, the wizard keeps them, and one plugin shows them

- **Date:** 2027-01-01
- **Status:** Accepted

## Context
People want to see in one place which packages are behind in Intune and BMC, which installs fail and which versions have known security
holes. Each of those needs a connection of its own, and plugins can't talk to each other ([decision 0009](0009-plugins-run-beside-the-tool.md)).

## Decision
- A plugin can supply rows in one of two formats, `deployment` and `vulnerability`. The wizard checks every row and keeps the last answer
  about each place. A plugin that reads that format gets the rows in its question.
- The formats are closed. An unknown entry refuses the whole answer, and there is no entry for the name of a PC or a person.
- What a plugin doesn't know stays out, and shows as "Not known". It never becomes 0.
- The numbers are kept in the person's own Windows profile, not in the Packages folder.
- The plugin Metrics only counts and shows. It connects to nothing. The wizard draws its numbers and its table.

## Alternatives considered
- **One plugin that connects to everything:** less to build, but one program would hold every sign-in, and a fault in one source would
  cost all of them.
- **Each plugin with its own page only:** simple, but nobody sees that a package is behind in Intune and also has a security hole.
- **A file in the Packages folder:** everybody would see the same numbers, but also numbers that they have no right to see in Intune.
- **Open formats:** easier to extend, but then nobody notices a PC name in them.

## Consequences
- Two packagers can see numbers of different ages, so each source shows its age.
- A new kind of number needs a new version of the tool.
- This is an agreement, not a lock: an approved plugin runs with the rights of the person, and could read that file anyway.
