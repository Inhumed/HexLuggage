# 0002. Sign nothing

- **Date:** 2026-12-24
- **Status:** Proposed

The choice is made and in use. The status stays Proposed until the packaging team adds the reason to Context.

## Context
Windows can refuse to run scripts that have no signature, depending on the PC's execution policy.

## Decision
The tool signs nothing and needs nothing signed. Packages start the wrapper with `-ExecutionPolicy Bypass`.

## Alternatives considered
- **Sign every package:** needs a certificate, a safe place for its key and a step in every build.
- **Rely on each PC's policy:** the same package would run on one PC and fail on the next.

## Consequences
- No certificate to buy, protect or renew.
- An execution policy set by Group Policy wins over `-ExecutionPolicy Bypass`, so such PCs would refuse the wrapper.
- A signature can't show that a package was changed. The wrapper checks file hashes, which finds damage but doesn't stop
  someone who can also edit `Package.json`.
