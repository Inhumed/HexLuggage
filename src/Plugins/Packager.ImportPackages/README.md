# Import older packages

Reads a package of the older packaging tool, shows what happens to each of its values, and fills in a new package here. You choose the
installer, look at every step and build it. Nothing in the older tool's folders changes.

## What it does
1. It reads a file that the older tool's export made, or the `Application.json` of a package.
2. It shows a list with every value that holds something:

   | In the list | It means |
   |---|---|
   | Not taken over | The new package doesn't have it. The line says what to do by hand |
   | Look at it | The new package has it, but it may not mean the same. The line says why |
   | Taken over | The new package has the same |
   | Not needed | A new package works it out again, or has its own, such as its history |

   A value that the plugin doesn't know is in the list too, under **Not taken over**.
3. It opens a new package with these choices and asks for the installer. From there on it is like any other new package.

[The form of the older packages](../../../docs/older-package-format.md) has a table with every field.

## What it needs
- The packaging tool 0.4.0 or newer.
- A file of the older tool: an export in the form 1.0.0, or an `Application.json` in the form 0.1.0-candidate.
- The installer of the package. Neither file has it.

## How to use it
1. Choose **Plugins > Import a package from the older tool**.
2. Choose the file, and press **Read the file**.
3. Check the four entries on top: the name, the type, whether the installer is an MSI, and whether the package gets our wrapper. When you change
   one of the last three, the list changes too and shows again.
4. Choose a number to see only its values, and a line to read more about it. For a script, that is its text.
5. Press **Open the new package**, choose the installer, and go through every step.
6. Add the scripts again under **Extra steps**. None of them is in the package before you do that.

What was not taken over, and what needs a look, is in the notes of the package after it is built (**Package > Notes**). The values for Intune
are on Intune's page after the first publish.

On the command line, the plugin ends with the `packager import` command that goes on.

## What it reads, changes and sends
- **Reads:** the file that you choose, the scripts that it names with their whole path, and the names of your packages.
- **Changes:** nothing but its own files: one with the choices for each new package, in your Windows profile.
- **Sends:** nothing, and it connects to nothing. When a script is on a share, Windows reads it from there.
- **Runs:** nothing. It only shows the scripts.

## What always needs a person
- **Assignments.** They decide which PCs get the app, and the older app may still be assigned to the same people. The list names each one.
- **Scripts.** One that uses commands of PSADT doesn't work in our wrapper. The list says when it found such commands.
- **Files with secrets.** The older tool could delete the whole folder after the install. Here you name each file with a secret, and only those go.
- **Arguments with a password or a key.** They are not copied, and the list shows them without the secret.
- **Other packages.** A dependency or a replaced package only comes along when a package with that name is here already.

## Messages
| Message | What to do |
|---|---|
| This is no package of the older tool | Choose an export, or the `Application.json` in the folder of a package |
| This export has the form ..., and only 1.0.0 is known | Export it again with a version of the older tool that makes 1.0.0, or ask for a newer plugin |
| The package has the form ..., and only 0.1.0-candidate is known | You can go on, but check each value. Some may mean something else |
| There is a package with this name already | An import only starts a new package. Choose another name |
| The file changed since you looked at it | Somebody saved it in the meantime. Start again |
| This tool made that file itself | Use **Package > Import choices** |

## Known limits
- ⚠ **Not tried with a real package of the older tool yet.** The tests use five made-up ones, from `samples/older-packages`.
- It takes one package at a time, because each one needs its installer.
- The older tool doesn't say what the text to uninstall by means. With a sign such as `^` it is used as a regular expression, with a star as a
  name with any text there, and otherwise as a part of the name.
- It finds passwords and keys by how they look. So look at the arguments and notes yourself.

## Who helps
The team that gave you the packaging tool.
