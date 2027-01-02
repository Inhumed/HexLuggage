# Made-up numbers

A sample that supplies numbers for the page Metrics, to try that page and to write a plugin that supplies real ones.

## What it does
Makes up numbers about Intune and about security holes for your live packages. Nothing in them is true.

## What it needs
The packaging tool 0.4.0 or newer, and the plugin Metrics to see the numbers.

Use the copy in `SamplePlugins` of the tool's folder. The one in the source code can't run, because the build adds `Packager.Plugin.psm1`.

## How to use it
1. Choose **Plugins > Made-up numbers for Intune**, and then **Made-up security holes**.
2. Open **Plugins > Metrics**.

Use a Packages folder for tests. The numbers stay until a plugin with the same id supplies others. To remove them, delete the folder
`%LOCALAPPDATA%\Packager\PluginData\Sample.Numbers`.

## What it reads, changes and sends
- **Reads:** the names and versions of your packages.
- **Changes:** gives its numbers to the tool, which keeps them in your Windows profile.
- **Sends:** nothing. It connects to nothing.

## Messages
| Message | What to do |
|---|---|
| The made-up numbers are ready | Open Metrics |
| No numbers were made up | Look in the tool's log |

## Known limits
The numbers follow a fixed pattern, so they don't change from day to day.

## Who helps
The team that gave you the packaging tool.
