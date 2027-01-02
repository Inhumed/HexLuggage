namespace Packaging.Cli
{
    internal static class Help
    {
        public const string Text = @"packager: turns an installer into a package for BMC and Intune

  packager folder <path> [--create]     choose your Packages folder; --create makes a new one
  packager inspect <file or folder>     show what an installer is, and any MSI inside it
  packager arguments <file>             list the arguments an installer accepts
  packager build <file or folder>       build a package in Generated
  packager updates                      list the newer installers in Intake
  packager updates --build [package names]
                                        build all of them, or only these. It skips one that needs a look first
  packager intake add <file or folder> --name <folder name>
                                        copy an installer to a new folder in Intake
  packager intake find <folder> [package names] [--yes]
                                        look for newer installers there, such as in your downloads. With --yes it
                                        copies them to Intake and moves the older ones to Intake Replaced
  packager intake back [name]           list what can be put back; with a name, put it back
  packager update <package name> <file or folder>
                                        build a package again with a newer installer, and keep your choices
  packager rebuild <package name>       build it again with the installer it has, for example after a new wrapper
  packager details <package name>       show where its installer comes from, and your notes; with options, change them
  packager export <package name> <new file>
                                        save your choices for a package, without the installer
  packager import <file> <installer or folder>
                                        build a package with choices that were exported
  packager check <package folder>       check that a package is complete and unchanged
  packager publish <package name>       make the tested build in Generated the live version
  packager list [package name]          list every package, or every published version of one
  packager rollback <package name> --to <version>
                                        make an earlier version live again, or repair the live one
  packager status <package name> --to <status>
                                        Published, Validated, Deployed or Legacy
  packager intune-settings <package name> [--set <name=value>] [--clear <name>]
                                        show what goes into Intune for the live version; with options, change it
  packager intune-defaults [--set <name=value>] [--clear <name>]
                                        show what packages use without a value of their own, such as the owner; with
                                        options, change it for everybody
  packager intune <package name>        make the .intunewin file and the settings for Intune
  packager bmc-setup [--install-folder <path>] [--closed-folder <path>] [--checksum-folder <path>]
                                        show what all BMC rules use; with options, change it for everybody
  packager bmc-settings <package name> [--set <name=value>] [--clear <name>]
                                        the same as intune-settings, for what BMC rules use
  packager bmc <package name>           make the rules for BMC, or ask for the checksum that they need
  packager template list                list the templates for new packages, and what is in them
  packager template save <package name> --name <name> [--leave-out <line>] [--replace]
                                        make a template of what fits other apps too. --leave-out can be repeated
  packager template standard <name>     choose the template that new packages in the wizard start with
  packager plugin list                  list the plugins on this PC, and their actions
  packager plugin show <folder>         show what a plugin does, before anybody approves it
  packager plugin approve <folder> --fingerprint <text from show>
                                        copy it to this PC and allow it. Only for an administrator
  packager plugin remove <plugin>       remove it from this PC. Only for an administrator
  packager plugin settings <plugin> [--set <name=value>] [--clear <name>]
                                        show its settings; with options, change them
  packager plugin run <plugin> <action> [package names] [--answer <name=value>] [--yes] [--timeout <minutes>]
                                        start one of its actions. Without --yes it stops at the first page. It is
                                        ended after 60 minutes, or the ones you give
  packager plugin try <folder> <action> [package names] --packages <path>
                                        run a plugin that you are writing, with a Packages folder for tests

The installer is never run by any of these.

Options for inspect and build
  --main <file>                file in the folder that starts the install
  --run-exe                    run the EXE, also when it holds only one MSI
  --run-msi                    run the MSI that setup.ini in the EXE names, also when the EXE holds more
  --unpacker <7z.exe or none>  7-Zip that helps to look inside an EXE. Without this: the wizard's setting,
                               or else an installed 7-Zip

Options for build
  --template <name>            start with the choices of this template. Each option that you add counts more
  --name <Publisher.Product>   name of the package, when the installer gives no good one
  --app-name <name>            the app's name, when the installer has a wrong one
  --app-version <version>      the app's version, when the installer has a wrong one
  --type <type>                Applications (default), Dependencies, Tools, Configurations, Fixes or Provisioning
  --packages <path>            use this Packages folder for one run
  --install-arguments <text>   silent arguments of an EXE of an unknown kind. Use --install-arguments="""" for none
  --property <NAME=value>      MSI property, in capital letters. Can be repeated
  --transform <file or none>   transform (.mst) in the MSI's folder. Can be repeated. Without this: what
                               setup.ini names
  --remove-after-run <file>    file with a secret in the chosen folder. The package removes it from the PC after
                               each real run. Can be repeated
  --install-as-user            for an app that belongs to one person: the package still runs as SYSTEM, but starts the
                               installer as the signed-in user. Nobody signed in: returns 70022, to try again later
  --uninstall-name <pattern>   regular expression for the app's name in Windows' list of installed apps
  --uninstall-arguments <text> silent arguments of an uninstaller of an unknown kind, or for a WiX bundle instead of
                               /uninstall /quiet /norestart
  --detect-file <path>         detect the app by a file. Windows variables such as %ProgramFiles% are allowed
  --minimum-version <version>  older versions count as not installed
  --also-detect <rule>         a file or registry key that must be there too. Can be repeated. For example
                               ""%ProgramFiles%\Sample\part.dll >= 1.2"" or ""HKLM\SOFTWARE\Sample | Version >= 1.2""
  --skip-if-installed          Install changes nothing when this version or a newer one is there already
  --allow-repair               the package can also repair the app. Only for an MSI
  --refuse-when-open <names>   change nothing while one of these programs runs, such as ""chrome;sample"". The package
                               returns 70027, so Intune tries again later
  --refuse-when-app-open       the same while a signed-in user runs any program from the app's own folder
  --refuse-when-busy <check>   change nothing during a presentation, while the microphone is in use, or with a low
                               battery: presentation, microphone or battery. Can be repeated. Returns 70029
  --wait <minutes>             look again every minute for so long, before it gives up (default 0)
  --install-after-wait         install anyway after the wait. The installer may close the app
  --try-again-hours <hours>    for BMC's schedule: hours between two tries (default 4). 0 for one try
  --try-again-days <days>      for BMC's schedule: days until it stops trying (default 7)
  --free-space <MB>            with less free space, change nothing and return 70030 (default: three times the files).
                               0 for no check
  --stop-for-restart           change nothing and return 70031 while Windows waits for a restart. Otherwise the
                               package only writes a warning in its log
  --updater <answer>           what to do about the app's own updates: off after each install, none when the app has no
                               updater, policy when Group Policy turns it off, or on with --updater-reason. Without it,
                               the package turns them off when the tool knows how (default)
  --updater-reason <text>      why the app keeps updating itself
  --remove-older <pattern>     first remove older versions: installed apps whose name matches, with a version below the
                               package's. Use auto for the same name as for the uninstall
  --script <when and file>     run a PowerShell script of your own too. Can be repeated. For example
                               ""before install <folder>\Stop-Sample.ps1"" or ""after uninstall <folder>\Clean.ps1""
  --firewall <rule>            add a Windows firewall rule, and remove it with the uninstall. Can be repeated. For
                               example ""Allow in TCP 8080"" or ""Allow in %ProgramFiles%\Sample\sample.exe""
  --firewall-before-install    add those rules before the install and not after it. If the install fails, the package
                               takes the new ones away again
  --replace-firewall-rules     remove the rules that Windows or others made for the same programs. If the install
                               fails, the package puts them back
  --copy-to <folder>           for a program without an installer: copy it to this folder in %ProgramFiles%, and list it
                               in Windows. Use auto for a folder with the app's name. No installer runs
  --add-to-path                put that folder in the PATH, so its commands work in every window
  --accept-license             accept the license for every user. Only for the Sysinternals tools, which otherwise ask
                               each user once. Your organization has to agree with the license
  --timeout <minutes>          time limit of the install (default 60)
  --desktop-shortcut <path>    also create a desktop shortcut to this program. Use auto to find it after the install
  --shortcut-for-everyone      one on the public desktop, instead of one on each user's own desktop
  --keep-installer-shortcut    leave the one that the installer itself puts on the public desktop
  --shortcut-name <name>       the shortcut's name (default: the app's name)
  --shortcut-on-request        only create it when Install is started with -DesktopShortcut
  --without-wrapper            for scripts and files that do everything themselves: they go into the package exactly as
                               they are. Works with --name, --app-name, --app-version, --type and --replace
  --tool                       the same, for a program that packagers use themselves. It goes under the type Tools
  --replace                    replace the build that is already in Generated

Options for publish, list, rollback and status
  --note <text>                why, kept with the version. Not for list
  --type <type>                only needed when two types hold a package of this name
  --packages <path>            use this Packages folder for one run

Options for intune, bmc and their settings
  --set <name=value>           change one setting, such as --set owner=""IT"". Can be repeated
  --clear <name>               go back to what the package says. Can be repeated
  --packing-tool <package>     the package with IntuneWinAppUtil.exe, when there is more than one
  --type, --packages

Options for plugin
  --fingerprint <text>         the fingerprint of the files that you looked at with show
  --answer <name=value>        what to enter on the plugin's pages. Can be repeated
  --yes                        press the button on each page. Without this, a page is only shown
  --set, --clear, --packages

Options for details
  --download-address <text>    the web page or file where the installer comes from
  --instructions <text>        for example, which of the downloads to take
  --latest-version <version>   the newest version you know of. The list then says that it is out
  --note <text>                anything else to remember. Use --note="""" to clear it. The same works for the others

Options for update, updates --build, rebuild and import
  --allow-changes              not rebuild: build it although something important is different
  --replace                    replace the build that is already in Generated
  --script <when and file>     only update and import: add this script, or use it instead of the one with the same file
                               name. The same as for build
  --app-version, --minimum-version, --main, --unpacker
                               only update and import: the same as for build. updates --build takes --unpacker

Never put a password in an option. It would end up readable in the package.

Exit codes: 0 done, 1 done with problems, 2 could not run";
    }
}
