# 0013. Each script plugin gets its own copy of one shared module

- **Date:** 2027-01-01
- **Status:** Accepted

## Context
Three scripts read the question, wrote answers and described errors with nearly the same code. A fault had to be fixed in each. But an
administrator approves the exact files of a plugin, and a plugin may only use files of its own
([decision 0009](0009-plugins-run-beside-the-tool.md)).

## Decision
The shared code is in `src/PluginModule/Packager.Plugin.psm1`. The build copies it into the folder of each plugin that is a script. So it is
part of what gets approved.

## Alternatives considered
- **One copy beside the tool, used by all plugins:** smaller, but a new version of the tool would change approved plugins without anybody
  approving that.
- **Keep it in each script:** no build step, but every fix has to be made in each plugin.

## Consequences
- A change in the module makes a new version of each plugin that gets it.
- A plugin can't be started from the source folder. Use the build's folder with `plugin try`.
- C# plugins don't use the module.
