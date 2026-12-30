# 0003. Hide values in packages, as an exception

- **Date:** 2026-12-25
- **Status:** Accepted, as an exception. Review by 2027-06-27
- **Owner:** Packaging team

## Context
Some installers need a value that should not be read in passing, such as the password of a service account. The wrapper
runs without a user, so it can't ask for one.

## Decision
`Packaging.Secrets.psm1` can encrypt such a value in the package. It ships only in packages that use it.

🛑 This hides the value and does not protect it, because the key travels in the same package. Anyone who can read the
package can read the value.

## Alternatives considered
- **Plain text in the package:** everyone who opens the file sees the value.
- **Never put a value in a package:** the safe rule, and still the rule for every other package.

## Consequences
- Mark both files under `removeAfterRun`, so the wrapper removes them from the PC after each real run.
- Copies stay behind in the Packages folder and in the caches of BMC and Intune.
- How secrets should reach devices needs a better answer, together with a security team, by the review date.
