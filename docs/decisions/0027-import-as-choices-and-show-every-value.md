# 0027. An import only fills in choices, and shows every value of the older package

- **Date:** 2027-01-01
- **Status:** Accepted

## Context
Many packages exist in an older tool, and entering each one again takes long. Its files hold more than our packages have, and some values only
look the same. A package that is a little wrong can go to many PCs.

## Decision
- The plugin writes the same file as **Export choices**. The tool then asks for the installer, compares, and shows each step, as it did already
  for such a file. So no second way into a package exists, and a plugin still can't build or publish.
- For that, a plugin's last answer can name such a file (`newPackage`). `NewPackageChoices` writes it, so other plugins can do the same.
- Every value that holds something gets a line: taken over, look at it, not taken over, or not needed. The reader remembers which values were
  asked for, and lists all others as unknown. A test changes each value of the samples and expects the list to change.
- When a value could mean more here than it did there, it is not taken over, or the line says so. A firewall rule for one address never becomes one
  for all.
- Assignments are never taken over, because they decide which PCs get the app, and the older app may still be assigned.
- Scripts are shown and never run. The choices only name them, so the packager has to add each file.
- An unknown form of the export is refused. An unknown form of the package only gives a warning, because the older tool never checked that one.

## Alternatives considered
- **Make finished packages, many at once:** faster, but nobody would have looked at them, and neither file has the installer.
- **Show only what could not be taken over:** shorter, but a value that means something else would go unseen.
- **Take assignments over and ask:** one click less, but a wrong click reaches all PCs.

## Consequences
- The packager chooses each installer, and does assignments, scripts and files with secrets by hand. The notes of the package keep that list.
- The choices wait in the packager's Windows profile. They hold no secret that the plugin could recognize.
- The mapping is written from a description. It counts as proven after five real packages were imported and looked over.
