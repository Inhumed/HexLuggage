# Starter

A sample to start a new plugin from. Copy this folder, change the names, and replace each section here with yours.

## What it does
Counts your live packages by status and writes the counts to a new CSV file for Excel.

## What it needs
The packaging tool 0.4.0 or newer. No sign-in, no internet and no administrator rights.

## How to use it
1. Choose **Plugins > Count the packages**.
2. Choose the folder for the file, then **Next**.
3. Look at what will be written, then **Write 1 file**.

**Settings:** the folder that is filled in. Without one it is your Documents folder.

## What it reads, changes and sends
- **Reads:** the status of your packages, which the tool gives it.
- **Changes:** writes one new file in the folder that you choose. It never replaces a file.
- **Sends:** nothing. It connects to nothing.

## Messages
| Message | What to do |
|---|---|
| This folder is not there | Choose another folder |
| There is nothing to count | Publish a package first |
| The packages were not counted | Check that you can write in the folder and that the disk is not full. The tool's log has the details |

## Known limits
- Past versions are not counted.
- When you stop it while it writes, a file that ends in `.packager-unfinished` can stay. The next run there removes it after an hour.

## Who helps
The team that gave you the packaging tool.
