# Changes

## 1.0.2, 2027-01-01
- Code 1 from an installer no longer shows as an answer of Detect, and a failed extra step of an uninstall no longer as one of an install.
- After a delete that Windows refused, the page says how many results went and how many stayed.
- A package without a version has no gap after its name any more.
- The script for the PCs no longer replaces the word "administrator", which is also the name of an account that Windows makes. **Copy it to the
  PCs again.**

## 1.0.1, 2027-01-01
- A failure no longer shows as new with a version when the results before it have no version. That happens once after packages are rebuilt.

## 1.0.0, 2027-01-01
- First version. Connects to no address. Reads the shared folder that you enter, and deletes old results there only after you said so.
  Supplies numbers of runs to other plugins, without names of PCs. Comes with two scripts: one for the PCs, which sends cleaned results, and
  one that sets the rights on the shared folder.
