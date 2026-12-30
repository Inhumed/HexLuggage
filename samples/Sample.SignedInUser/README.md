# Signed-in user (sample script package)

## What it does
Writes one small file in the signed-in user's own AppData folder, to test a step that runs as that user while the package
runs as SYSTEM. It installs no app.

## How to run
See `docs/vm-test.md` in the repository.

## Exit codes
0 worked, 70022 nobody is signed in. The others are the same as for the Chrome sample.

## Support
Packaging team
