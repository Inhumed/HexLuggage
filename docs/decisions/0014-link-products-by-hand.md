# 0014. A person links each package to its names on the CVE list

- **Date:** 2027-01-01
- **Status:** Accepted

## Context
The public lists of security holes have no number for a product that an installer also has. They have names, and often several for one
product: 7-Zip has four. Other products have similar names. We tried real answers for Notepad++, VLC and 7-Zip on 2027-01-01. NVD's own
product data was missing for many new holes, and only the maker's data named the versions: 12 of 17 holes for Notepad++ 8.9.1.

## Decision
- The plugin searches for words that a person approved. That person then ticks the names that mean the product. The tool keeps the link with
  the package, and the next versions use it too.
- It compares our version with both NVD's data and the maker's. Affected means that one of them clearly names our version. When neither can
  be read for certain, the result is "Check by hand".
- It works without a key and with fewer than one question each six seconds. It sends words only, and compares on the PC.

## Alternatives considered
- **Guess the product from the name:** no work for anybody, but a wrong guess shows a clean result for a product with holes.
- **Only NVD's data:** simpler, but most of the newest holes would be missing.
- **Copy the whole list to the PC:** nobody outside sees our products, but it is very large and needs updates every day.
- **Send name and version to a paid service:** less to build, but it tells somebody outside which old versions we have.

## Consequences
- Somebody has to link each product once. Until then the page says "Not linked".
- The list can see which products somebody searches for, and the company's internet address.
- A name that the list adds later isn't in the link. Link the package again when the numbers look too low.
