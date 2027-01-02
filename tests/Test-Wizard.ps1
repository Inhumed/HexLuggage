#Requires -Version 5.1
<#
.SYNOPSIS
    Clicks through the wizard as a person would, takes pictures, and compares its packages with the command line's.

.DESCRIPTION
    Uses Windows' own interface for screen readers, so it also proves that every control it touches has a name. No
    installer is run. Needs a desktop. Every check is tried; the script ends with 1 when any of them failed.

.PARAMETER ToolFolder
    Folder from tools\New-ToolFolder.ps1.

.PARAMETER InstallerFolder
    Folder with npp.exe (NSIS) and bundle.exe (WiX bundle with one MSI).

.PARAMETER WorkFolder
    New folder for the packages, the settings and the pictures.

.EXAMPLE
    .\Test-Wizard.ps1 -ToolFolder 'D:\Tool' -InstallerFolder 'D:\Installers' -WorkFolder 'D:\test 1'
#>
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseCompatibleTypes', '',
    Justification = 'The rule reports types that need Add-Type, which this script calls.')]
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$ToolFolder,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$InstallerFolder,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$WorkFolder
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms

$script:Failed = 0
$script:Window = $null
$script:Program = Join-Path $ToolFolder 'PackagerWizard.exe'
$script:CommandLine = Join-Path $ToolFolder 'packager.exe'
$script:Pictures = Join-Path $WorkFolder 'pictures'

function Assert-That {
    <#
    .SYNOPSIS
        Prints one check and counts it when it failed.
    .PARAMETER Name
        What should be true.
    .PARAMETER Actual
        What was found.
    .PARAMETER Expected
        What was expected.
    .EXAMPLE
        Assert-That -Name 'The exit code is 0' -Actual $code -Expected 0
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Name, [AllowNull()][object]$Actual, [AllowNull()][object]$Expected = $true)

    if ("$Actual" -eq "$Expected") {
        Write-Output "PASS  $Name"
    } else {
        $script:Failed++
        Write-Output "FAIL  $Name (found '$Actual', expected '$Expected')"
    }
}

function Find-Control {
    <#
    .SYNOPSIS
        Returns a control of the wizard, or nothing when it is not on the page.
    .PARAMETER Id
        The control's name in the XAML.
    .EXAMPLE
        Find-Control -Id 'NextButton'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Id)

    $property = [Windows.Automation.AutomationElement]::AutomationIdProperty
    $condition = New-Object Windows.Automation.PropertyCondition $property, $Id
    $script:Window.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
}

function Wait-Control {
    <#
    .SYNOPSIS
        Waits until a control is on the page and can be used, and returns it.
    .PARAMETER Id
        The control's name in the XAML.
    .PARAMETER Text
        Regular expression that the control's name must match.
    .EXAMPLE
        Wait-Control -Id 'PageTitleText' -Text '^Result$'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Id, [string]$Text = '')

    $last = ''
    $deadline = (Get-Date).AddSeconds(90)
    while ((Get-Date) -lt $deadline) {
        $control = Find-Control -Id $Id
        if ($control -and $control.Current.IsEnabled) {
            $last = $control.Current.Name
            if ($last -match $Text) { return $control }
        }
        Start-Sleep -Milliseconds 200
    }
    Save-Picture -Name 'problem'
    $message = Find-Control -Id 'MessageHeading'
    if ($message) { $last += "', and the message '" + $message.Current.Name }
    throw "The wizard did not show $Id with '$Text'. Last text: '$last'"
}

function Write-Entry {
    <#
    .SYNOPSIS
        Fills a text box.
    .PARAMETER Id
        The text box's name in the XAML.
    .PARAMETER Value
        The text.
    .EXAMPLE
        Write-Entry -Id 'NameBox' -Value 'Sample.App'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Id, [Parameter(Mandatory)][AllowEmptyString()][string]$Value)

    $control = Wait-Control -Id $Id
    $control.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($Value)
}

function Select-Row {
    <#
    .SYNOPSIS
        Selects a row in a list by its text, and returns how many rows there are.
    .PARAMETER Like
        The row's text, with wildcards.
    .PARAMETER Id
        The list's name in the XAML.
    .EXAMPLE
        Select-Row -Like 'Sample.App,*'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Like, [string]$Id = 'SavedList')

    $select = [Windows.Automation.SelectionItemPattern]::Pattern
    $condition = New-Object Windows.Automation.PropertyCondition (
        [Windows.Automation.AutomationElement]::IsSelectionItemPatternAvailableProperty), $true
    $found = @()
    $names = @()
    $deadline = (Get-Date).AddSeconds(30)
    while ((Get-Date) -lt $deadline) {
        # The wizard fills its lists in the background.
        $rows = @((Wait-Control -Id $Id).FindAll([Windows.Automation.TreeScope]::Descendants, $condition))
        $names = @($rows | ForEach-Object { $_.Current.Name })
        $found = @($rows | Where-Object { $_.Current.Name -like $Like })
        if ($found.Count -gt 0) { break }
        Start-Sleep -Milliseconds 200
    }
    if ($found.Count -ne 1) { throw "$($found.Count) rows look like '$Like'. The rows: $($names -join ' | ')" }
    $found[0].GetCurrentPattern($select).Select()
    $rows.Count
}

function Get-Entry {
    <#
    .SYNOPSIS
        Returns the text of a text box.
    .PARAMETER Id
        The text box's name in the XAML.
    .EXAMPLE
        Get-Entry -Id 'NameBox'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Id)

    (Wait-Control -Id $Id).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value
}

function Invoke-Control {
    <#
    .SYNOPSIS
        Presses a button, ticks a box, or chooses a radio button or tab.
    .PARAMETER Id
        The control's name in the XAML.
    .EXAMPLE
        Invoke-Control -Id 'NextButton'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Id)

    $control = Wait-Control -Id $Id
    $pattern = $null
    if ($control.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) {
        $pattern.Invoke()
    } elseif ($control.TryGetCurrentPattern([Windows.Automation.TogglePattern]::Pattern, [ref]$pattern)) {
        $pattern.Toggle()
    } else {
        $control.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    }
}

function Invoke-MenuItem {
    <#
    .SYNOPSIS
        Opens a menu of the menu bar and chooses an item.
    .PARAMETER Menu
        The menu's name.
    .PARAMETER Id
        The item's name in PackageWindow.Menu.cs.
    .EXAMPLE
        Invoke-MenuItem -Menu 'File' -Id 'Import'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Menu, [Parameter(Mandatory)][string]$Id)

    $top = Wait-Control -Id "${Menu}Item"
    $top.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    Invoke-Control -Id "${Id}Item"
}

function Complete-FileDialog {
    <#
    .SYNOPSIS
        Types a path in Windows' own dialog for opening or saving a file, and confirms it.
    .PARAMETER Path
        The full path.
    .EXAMPLE
        Complete-FileDialog -Path 'D:\choices.json'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path)

    # Windows' own numbers: the box for the file name differs between opening (1148) and saving (1001).
    $type = [Windows.Automation.AutomationElement]::ControlTypeProperty
    $isEdit = New-Object Windows.Automation.PropertyCondition $type, ([Windows.Automation.ControlType]::Edit)
    $box = $null
    $deadline = (Get-Date).AddSeconds(30)
    while (-not $box -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 500
        $isDialog = New-Object Windows.Automation.PropertyCondition $type, ([Windows.Automation.ControlType]::Window)
        $dialog = $script:Window.FindFirst([Windows.Automation.TreeScope]::Children, $isDialog)
        if (-not $dialog) { continue }
        $box = $dialog.FindAll([Windows.Automation.TreeScope]::Descendants, $isEdit) | Where-Object {
            $_.Current.AutomationId -in '1148', '1001'
        } | Select-Object -First 1
    }
    if (-not $box) { throw 'The file dialog did not open' }
    # The dialog is still filling itself, and would clear a name that comes too early.
    Start-Sleep -Seconds 2
    # Typed as a person would. The dialog doesn't notice a text that is put in the box, and keeps the old name.
    $box.SetFocus()
    [Windows.Forms.SendKeys]::SendWait('^a')
    [Windows.Forms.SendKeys]::SendWait(($Path -replace '[+^%~(){}\[\]]', '{$0}'))
    Start-Sleep -Milliseconds 500
    $typed = $box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value
    [Windows.Forms.SendKeys]::SendWait('{ENTER}')
    $deadline = (Get-Date).AddSeconds(15)
    while ((Get-Date) -lt $deadline) {
        if (-not $script:Window.FindFirst([Windows.Automation.TreeScope]::Children, $isDialog)) { return }
        Start-Sleep -Milliseconds 300
    }
    Save-Picture -Name 'problem'
    throw "The file dialog '$($dialog.Current.Name)' stayed open with '$typed'"
}

function Save-Picture {
    <#
    .SYNOPSIS
        Saves a picture of the wizard's window.
    .PARAMETER Name
        Name of the picture's file, without extension.
    .EXAMPLE
        Save-Picture -Name 'review'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Name)

    # Gives the window time to draw.
    Start-Sleep -Milliseconds 500
    $area = $script:Window.Current.BoundingRectangle
    $picture = New-Object Drawing.Bitmap ([int]$area.Width), ([int]$area.Height)
    $canvas = [Drawing.Graphics]::FromImage($picture)
    try {
        $canvas.CopyFromScreen([int]$area.X, [int]$area.Y, 0, 0, $picture.Size)
        $picture.Save((Join-Path $script:Pictures "$Name.png"))
    } finally {
        $canvas.Dispose()
        $picture.Dispose()
    }
}

function Start-Wizard {
    <#
    .SYNOPSIS
        Opens the wizard with its own settings folder and returns its process.
    .EXAMPLE
        $process = Start-Wizard
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param()

    if (-not $PSCmdlet.ShouldProcess('PackagerWizard.exe', 'Start')) { return }
    $settingsHome = Join-Path $WorkFolder 'home'
    $process = Start-Process -FilePath $script:Program -PassThru -ArgumentList (
        '--home "{0}"' -f $settingsHome)
    # Without this, Windows PowerShell can't read the exit code later.
    $null = $process.Handle
    $property = [Windows.Automation.AutomationElement]::ProcessIdProperty
    $condition = New-Object Windows.Automation.PropertyCondition $property, $process.Id
    $deadline = (Get-Date).AddSeconds(60)
    do {
        Start-Sleep -Milliseconds 500
        $script:Window = [Windows.Automation.AutomationElement]::RootElement.FindFirst(
            [Windows.Automation.TreeScope]::Children, $condition)
    } until ($script:Window -or $process.HasExited -or (Get-Date) -gt $deadline)
    if (-not $script:Window) { throw 'The wizard did not open' }
    $process
}

function Compare-WithCommandLine {
    <#
    .SYNOPSIS
        Builds the same package with the command line, and checks that both do the same.
    .PARAMETER Name
        The package's name.
    .PARAMETER Arguments
        The arguments for the command line's build, without the Packages folder.
    .EXAMPLE
        Compare-WithCommandLine -Name 'Sample.App' -Arguments 'D:\setup.exe'
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Name, [Parameter(Mandatory)][string[]]$Arguments)

    $other = Join-Path $WorkFolder 'Command line'
    & $script:CommandLine build @Arguments --packages $other | Out-Null
    Assert-That -Name "The command line builds $Name" -Actual $LASTEXITCODE -Expected 0
    $settings = New-Object System.Collections.ArrayList
    foreach ($folder in (Join-Path $WorkFolder 'Packages'), $other) {
        $package = Join-Path $folder "Generated\Applications\$Name\Build\$Name"
        & $script:CommandLine check $package | Out-Null
        Assert-That -Name "$Name in $(Split-Path $folder -Leaf) passes its check" -Actual $LASTEXITCODE -Expected 0
        $content = Get-Content -LiteralPath (Join-Path $package 'Package.json') -Raw | ConvertFrom-Json
        $choices = $content | Select-Object -Property packageId, actions, detection, steps
        $null = $settings.Add((ConvertTo-Json -InputObject $choices -Depth 10))
    }
    Assert-That -Name "The wizard's $Name does the same as the command line's" -Actual $settings[0] -Expected (
        $settings[1])
}

$null = New-Item -Path $WorkFolder, $script:Pictures -ItemType Directory -Force

Write-Output '== First start'
$process = Start-Wizard
$null = Wait-Control -Id 'PageTitleText' -Text '^Settings$'
Assert-That -Name 'The first start asks for the Packages folder' -Actual (
    (Wait-Control -Id 'MessageHeading').Current.Name) -Expected 'Info: Choose where your packages go'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PackagesError' -Text 'Choose a folder'
Write-Entry -Id 'PackagesBox' -Value (Join-Path $WorkFolder 'Packages')
Save-Picture -Name '1 settings'
Invoke-Control -Id 'NextButton'

Write-Output '== Notepad++, with mistakes on the way'
$null = Wait-Control -Id 'PageTitleText' -Text '^Packages$'
$null = Wait-Control -Id 'EmptyText' -Text '^There are no packages yet'
Save-Picture -Name '1 empty list'
Invoke-Control -Id 'NewButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Choose an installer$'
# A second, still empty Packages folder for the command line's packages.
Copy-Item -Path (Join-Path $WorkFolder 'Packages') -Destination (Join-Path $WorkFolder 'Command line') -Recurse
Write-Entry -Id 'SourceBox' -Value (Join-Path $InstallerFolder 'missing.exe')
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'SourceError' -Text '^Error: '
Write-Entry -Id 'SourceBox' -Value (Join-Path $InstallerFolder 'npp.exe')
Save-Picture -Name '2 source'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Check what was found$'
# The file version has all dots, where the product version of some releases leaves one out. It can end with more zeros.
$expected = (Get-Item -LiteralPath (Join-Path $InstallerFolder 'npp.exe')).VersionInfo.FileVersion.Trim()
Assert-That -Name 'It read the version' -Actual ((Get-Entry -Id 'AppVersionBox') -replace '(\.0)+$') -Expected (
    $expected -replace '(\.0)+$')
Write-Entry -Id 'NameBox' -Value 'Notepad Plus Plus'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'NameError' -Text 'Publisher\.Product'
Write-Entry -Id 'NameBox' -Value 'NotepadPlusPlus.Editor'
Save-Picture -Name '3 found'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Install and uninstall$'
Assert-That -Name 'It filled in the silent argument' -Actual (Get-Entry -Id 'InstallBox') -Expected '/S'
Invoke-Control -Id 'ArgumentsButton'
$null = Wait-Control -Id 'ArgumentsText'
Save-Picture -Name '4 method'
Invoke-Control -Id 'NameHelpButton'
Write-Entry -Id 'HelpNameBox' -Value 'Notepad++ (64-bit x64)'
Save-Picture -Name '4 name help'
Invoke-Control -Id 'UsePatternButton'
$pattern = Get-Entry -Id 'UninstallNameBox'
Assert-That -Name 'The help writes a pattern' -Actual ($pattern.StartsWith('^Notepad\+\+('))
Write-Entry -Id 'TestNameBox' -Value 'Notepad++ (32-bit x86)'
$null = Wait-Control -Id 'TestNameHint' -Text '^Yes'
Write-Entry -Id 'TestNameBox' -Value 'Notepad++ Helper'
$null = Wait-Control -Id 'TestNameHint' -Text '^No'
$null = Wait-Control -Id 'MatchHint' -Text '^On this PC it finds'
Invoke-Control -Id 'NextButton'
Invoke-Control -Id 'ShortcutCheck'
Save-Picture -Name '5 shortcut'
Invoke-Control -Id 'EnterProgramRadio'
# The problem is on a tab that is not open.
Invoke-Control -Id 'TimeTab'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'MessageHeading' -Text 'Desktop shortcut'
Write-Entry -Id 'ShortcutBox' -Value '%ProgramFiles%\Notepad++\notepad++.exe'
Assert-That -Name 'The shortcut starts with the app''s name' -Actual (Get-Entry -Id 'ShortcutNameBox') -Expected (
    'Notepad++')
Write-Entry -Id 'ShortcutNameBox' -Value 'Text: editor'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'ShortcutNameError' -Text '^Error: Windows'
Write-Entry -Id 'ShortcutNameBox' -Value 'Text editor'
Invoke-Control -Id 'ShortcutRequestRadio'
Save-Picture -Name '5 options'
Invoke-Control -Id 'DetectionTab'
Invoke-Control -Id 'SkipInstalledCheck'
Save-Picture -Name '5 detection'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Review your choices$'
Save-Picture -Name '6 review'
Assert-That -Name 'Nothing is made before the review' -Actual (
    Test-Path (Join-Path $WorkFolder 'Packages\Generated\Applications')) -Expected $false
Invoke-Control -Id 'NextButton'
$heading = (Wait-Control -Id 'ResultHeading').Current.Name
Assert-That -Name 'The result page' -Actual $heading -Expected 'Success: NotepadPlusPlus.Editor was built'
Save-Picture -Name '7 result'
Compare-WithCommandLine -Name 'NotepadPlusPlus.Editor' -Arguments (Join-Path $InstallerFolder 'npp.exe'), '--name',
'NotepadPlusPlus.Editor', '--desktop-shortcut', '%ProgramFiles%\Notepad++\notepad++.exe', '--shortcut-on-request',
'--shortcut-name', 'Text editor', '--uninstall-name', $pattern, '--skip-if-installed'

Write-Output '== An EXE with an MSI inside, in dark'
Invoke-Control -Id 'ThemeDark'
Invoke-Control -Id 'AgainButton'
Write-Entry -Id 'SourceBox' -Value (Join-Path $InstallerFolder 'bundle.exe')
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'RunMsiRadio'
Assert-That -Name 'It shows the MSI inside' -Actual ((Find-Control -Id 'InnerText').Current.Name -like '*sample.msi')
$name = Get-Entry -Id 'NameBox'
Save-Picture -Name '8 MSI inside'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PropertiesBox'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Choose options$'
Assert-That -Name 'The shortcut of the last package is gone' -Actual ($null -eq (Find-Control -Id 'ShortcutBox'))
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Review your choices$'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'ResultHeading' -Text "^Success: $([regex]::Escape($name))"
Save-Picture -Name '9 result dark'
Compare-WithCommandLine -Name $name -Arguments (Join-Path $InstallerFolder 'bundle.exe')

Write-Output '== Opening an earlier package'
Invoke-Control -Id 'CancelButton'
Assert-That -Name 'Both packages are listed' -Actual (Select-Row -Like 'NotepadPlusPlus.Editor,*') -Expected 2
Save-Picture -Name '10 earlier packages'
Invoke-Control -Id 'OpenSavedButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Check what was found$'
Assert-That -Name 'It has the package name' -Actual (Get-Entry -Id 'NameBox') -Expected 'NotepadPlusPlus.Editor'
Invoke-Control -Id 'NextButton'
Assert-That -Name 'It has the uninstall name' -Actual (Get-Entry -Id 'UninstallNameBox') -Expected $pattern
Invoke-Control -Id 'NextButton'
Assert-That -Name 'It has the shortcut' -Actual (Get-Entry -Id 'ShortcutNameBox') -Expected 'Text editor'
Write-Entry -Id 'ShortcutNameBox' -Value 'Our editor'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Review your choices$'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'ResultHeading' -Text '^Success: NotepadPlusPlus.Editor'
$file = 'Packages\Generated\Applications\NotepadPlusPlus.Editor\Build\NotepadPlusPlus.Editor\Package.json'
$content = Get-Content -LiteralPath (Join-Path $WorkFolder $file) -Raw | ConvertFrom-Json
Assert-That -Name 'Only the shortcut changed' -Expected 'Our editor True' -Actual (
    "$($content.steps[1].name) $($content.steps[0].uninstall.namePattern -eq $pattern)")

Write-Output '== Publishing, and going back to a past version'
$published = Join-Path $WorkFolder 'Packages\Built\Applications\NotepadPlusPlus.Editor'
$live = Join-Path $published 'Current\NotepadPlusPlus.Editor\Package.json'
foreach ($note in 'First', 'Second') {
    Invoke-Control -Id 'CancelButton'
    $null = Select-Row -Like 'NotepadPlusPlus.Editor,*Not published*'
    Invoke-Control -Id 'PublishButton'
    $null = Wait-Control -Id 'PageTitleText' -Text '^Publish this build$'
    Write-Entry -Id 'NoteBox' -Value $note
    Save-Picture -Name "11 publish $note"
    Invoke-Control -Id 'NextButton'
    $null = Wait-Control -Id 'ResultHeading' -Text '^Success: NotepadPlusPlus.Editor .* is live$'
    if ($note -eq 'Second') { break }

    Invoke-Control -Id 'CancelButton'
    Assert-That -Name 'The build moved out of Generated' -Actual (Select-Row -Like '*, Published,*') -Expected 2
    Assert-That -Name 'It shows the note' -Actual (Wait-Control -Id 'VersionNote').Current.Name -Expected 'Note: First'
    Invoke-Control -Id 'OpenSavedButton'
    $null = Wait-Control -Id 'PageTitleText' -Text '^Check what was found$'
    Invoke-Control -Id 'NextButton'
    $null = Wait-Control -Id 'PageTitleText' -Text '^Install and uninstall$'
    Invoke-Control -Id 'NextButton'
    Write-Entry -Id 'ShortcutNameBox' -Value 'Second name'
    Invoke-Control -Id 'NextButton'
    $null = Wait-Control -Id 'PageTitleText' -Text '^Review your choices$'
    Invoke-Control -Id 'NextButton'
    $null = Wait-Control -Id 'ResultHeading' -Text '^Success: NotepadPlusPlus.Editor was built$'
    Assert-That -Name 'Building did not change the live version' -Expected 'Our editor' -Actual (
        Get-Content -LiteralPath $live -Raw | ConvertFrom-Json).steps[1].name
}
Assert-That -Name 'The second version is live' -Expected 'Second name' -Actual (
    Get-Content -LiteralPath $live -Raw | ConvertFrom-Json).steps[1].name
Invoke-Control -Id 'CancelButton'
$null = Select-Row -Like '*, Published,*'
$combo = Wait-Control -Id 'VersionCombo'
$combo.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
Assert-That -Name 'Both versions are listed' -Actual (Select-Row -Id 'VersionCombo' -Like '*-b1, *') -Expected 2
$combo.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse()
Save-Picture -Name '12 past version'
Invoke-Control -Id 'MakeLiveButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Use an earlier version$'
Save-Picture -Name '13 make live'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'ResultHeading' -Text '^Success: NotepadPlusPlus.Editor .*-b1 is live$'
Assert-That -Name 'The first version is live again' -Expected 'Our editor' -Actual (
    Get-Content -LiteralPath $live -Raw | ConvertFrom-Json).steps[1].name

Write-Output '== Updating a package with a newer installer from Intake'
Invoke-Control -Id 'CancelButton'
Invoke-Control -Id 'NewButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Choose an installer$'
Write-Entry -Id 'SourceBox' -Value (Join-Path $InstallerFolder 'sample-1.0.0.msi')
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Check what was found$'
Write-Entry -Id 'NameBox' -Value 'Packaging.Update'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Install and uninstall$'
Write-Entry -Id 'PropertiesBox' -Value 'EXTRA=kept'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Choose options$'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Review your choices$'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'ResultHeading' -Text '^Success: Packaging.Update'
foreach ($version in '1.0.0', '1.0.1') {
    Copy-Item -LiteralPath (Join-Path $InstallerFolder "sample-$version.msi") -Destination (
        Join-Path $WorkFolder 'Packages\Intake')
}
Invoke-Control -Id 'CancelButton'
$null = Select-Row -Like 'Packaging.Update,*'
Invoke-Control -Id 'UpdateButton'
$null = Wait-Control -Id 'NewerList'
Assert-That -Name 'Only the newer one is listed' -Expected 1 -Actual (
    Select-Row -Id 'NewerList' -Like 'Version 1.0.1,*')
Save-Picture -Name '14 update'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Check what was found$'
Assert-That -Name 'It has the new version' -Actual (Get-Entry -Id 'AppVersionBox') -Expected '1.0.1'
$hint = (Find-Control -Id 'AppVersionHint').Current.Name
Assert-That -Name 'It says what it was' -Actual ($hint -like '*It was 1.0.0.')
Assert-That -Name 'It keeps the package name' -Actual (Get-Entry -Id 'NameBox') -Expected 'Packaging.Update'
Save-Picture -Name '15 update found'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Install and uninstall$'
Assert-That -Name 'It keeps the property' -Actual (Get-Entry -Id 'PropertiesBox') -Expected 'EXTRA=kept'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Choose options$'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Review your choices$'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'ResultHeading' -Text '^Success: Packaging.Update'

Write-Output '== Details, and a package that somebody else has open'
Invoke-Control -Id 'CancelButton'
$null = Select-Row -Like 'Packaging.Update,*'
Invoke-MenuItem -Menu 'Package' -Id 'Details'
$null = Wait-Control -Id 'PageTitleText' -Text '^Package details$'
Write-Entry -Id 'AddressBox' -Value 'https://example.com/download'
Write-Entry -Id 'LatestVersionBox' -Value 'new'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'LatestVersionError' -Text '^Error: '
Write-Entry -Id 'LatestVersionBox' -Value '1.2'
Save-Picture -Name '16 details'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'MessageHeading' -Text '^Success: Details saved$'
$lockFile = Join-Path $WorkFolder 'Packages\Generated\Applications\Packaging.Update.lock'
$lock = [IO.File]::Open($lockFile, 'OpenOrCreate', 'ReadWrite', 'Read')
try {
    $null = Select-Row -Like 'Packaging.Update,*1.2 is out*'
    Invoke-Control -Id 'OpenSavedButton'
    $null = Wait-Control -Id 'MessageHeading' -Text 'You can look, but not change this package'
    Save-Picture -Name '17 open elsewhere'
    Invoke-Control -Id 'NextButton'
    $null = Wait-Control -Id 'NameError' -Text 'Packaging.Update right now'
    Invoke-Control -Id 'CancelButton'
} finally {
    $lock.Dispose()
}
$null = Select-Row -Like 'Packaging.Update,*'
Invoke-Control -Id 'OpenSavedButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Check what was found$'
Assert-That -Name 'It is reserved while it is open' -Actual (Test-Path -LiteralPath $lockFile)
Invoke-Control -Id 'CancelButton'
$null = Select-Row -Like 'Packaging.Update,*'
Assert-That -Name 'Cancel ends that' -Actual (Test-Path -LiteralPath $lockFile) -Expected $false

Write-Output '== Exporting the choices, and using them again'
$choices = Join-Path $WorkFolder 'choices.json'
Invoke-MenuItem -Menu 'File' -Id 'Export'
Complete-FileDialog -Path $choices
$null = Wait-Control -Id 'MessageHeading' -Text '^Success: Choices saved$'
Assert-That -Name 'The choices are in the chosen file' -Actual (Test-Path -LiteralPath $choices)
Invoke-MenuItem -Menu 'File' -Id 'Import'
Complete-FileDialog -Path $choices
$null = Wait-Control -Id 'PageTitleText' -Text '^Choose the installer$'
Assert-That -Name 'It says where to get the installer' -Actual (
    (Wait-Control -Id 'UpdateFromText').Current.Name -like '*https://example.com/download*')
Write-Entry -Id 'UpdateBox' -Value (Join-Path $InstallerFolder 'sample-1.0.1.msi')
Save-Picture -Name '18 import'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Check what was found$'
Write-Entry -Id 'NameBox' -Value 'Packaging.Imported'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Install and uninstall$'
Assert-That -Name 'It has the exported property' -Actual (Get-Entry -Id 'PropertiesBox') -Expected 'EXTRA=kept'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Choose options$'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Review your choices$'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'ResultHeading' -Text '^Success: Packaging.Imported'
$details = Join-Path $WorkFolder 'Packages\Generated\Applications\Packaging.Imported\Details.json'
Assert-That -Name 'The details came along' -Expected 'https://example.com/download' -Actual (
    Get-Content -LiteralPath $details -Raw | ConvertFrom-Json).address
Assert-That -Name 'Nothing is reserved any more after the build of another package' -Expected $false -Actual (
    Test-Path -LiteralPath (Join-Path $WorkFolder 'Packages\Generated\Applications\Packaging.Imported.lock'))

Write-Output '== Updating several packages at once'
foreach ($name in 'Packaging.First', 'Packaging.Second') {
    & $script:CommandLine build (Join-Path $InstallerFolder 'sample-1.0.0.msi') --name $name --packages (
        Join-Path $WorkFolder 'Packages') | Out-Null
}
& $script:CommandLine publish Packaging.First --packages (Join-Path $WorkFolder 'Packages') | Out-Null
Assert-That -Name 'The command line publishes too' -Actual $LASTEXITCODE -Expected 0
Invoke-Control -Id 'CancelButton'
Invoke-MenuItem -Menu 'Tools' -Id 'Several'
$null = Wait-Control -Id 'PageTitleText' -Text '^Update several packages$'
$type = [Windows.Automation.AutomationElement]::ControlTypeProperty
$isBox = New-Object Windows.Automation.PropertyCondition $type, ([Windows.Automation.ControlType]::CheckBox)
# In the whole window, because Windows doesn't show screen readers the plain list around them.
$boxes = $script:Window.FindAll([Windows.Automation.TreeScope]::Descendants, $isBox)
$ticks = foreach ($box in $boxes) {
    $state = $box.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
    '{0} {1}' -f ($box.Current.Name -replace ':.*'), $state
}
# The second one still has its build in Generated, and that would be replaced.
Assert-That -Name 'Only the one without a question is ticked' -Actual ($ticks -join ', ') -Expected (
    'Packaging.First On, Packaging.Second Off')
Save-Picture -Name '20 several'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'ResultHeading' -Text '^Success: 1 of 1 package was built$'
$built = Join-Path $WorkFolder 'Packages\Generated\Applications\Packaging.First\Definition.json'
Assert-That -Name 'It has the new version' -Expected '1.0.1' -Actual (
    Get-Content -LiteralPath $built -Raw | ConvertFrom-Json).version

Write-Output '== Scripts without the wrapper'
$scripts = Join-Path $WorkFolder 'Fix printer'
$null = New-Item -Path $scripts -ItemType Directory
Set-Content -LiteralPath (Join-Path $scripts 'Deploy.ps1') -Value 'exit 0'
Set-Content -LiteralPath (Join-Path $scripts 'Package.json') -Value 'not ours'
Invoke-Control -Id 'CancelButton'
Invoke-Control -Id 'NewButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Choose an installer$'
Write-Entry -Id 'SourceBox' -Value $scripts
(Find-Control -Id 'UsePlainRadio').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
Assert-That -Name 'It skips two steps' -Actual (Wait-Control -Id 'StepText').Current.Name -Expected 'Step 1 of 3'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Check what was found$'
Write-Entry -Id 'AppVersionBox' -Value '1.0'
Write-Entry -Id 'NameBox' -Value 'Packaging.Scripts'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Review your choices$'
Save-Picture -Name '19 without the wrapper'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'ResultHeading' -Text '^Success: Packaging.Scripts'
$built = Join-Path $WorkFolder 'Packages\Generated\Applications\Packaging.Scripts\Build\Packaging.Scripts'
Assert-That -Name 'It holds only the two files' -Expected 'Deploy.ps1 Package.json' -Actual (
    "$(Get-ChildItem -LiteralPath $built -Recurse | Sort-Object Name | ForEach-Object Name)")
Invoke-Control -Id 'CancelButton'
$null = Select-Row -Like 'Packaging.Scripts,*'
Invoke-Control -Id 'OpenSavedButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Check what was found$'
Assert-That -Name 'It opens with its version' -Actual (Get-Entry -Id 'AppVersionBox') -Expected '1.0'
Invoke-Control -Id 'CancelButton'

Write-Output '== The status, and the search'
$null = Select-Row -Like 'Packaging.First,*, Published,*'
Invoke-MenuItem -Menu 'Package' -Id 'Status'
$null = Wait-Control -Id 'PageTitleText' -Text '^Change the status$'
Write-Entry -Id 'StatusNoteBox' -Value 'Tested by a script'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'MessageHeading' -Text '^Success: Packaging.First is Validated now$'
Write-Entry -Id 'FindBox' -Value 'packaging.first'
$null = Wait-Control -Id 'CountText' -Text '^2 of '
Assert-That -Name 'The search leaves the build and the live version' -Expected 2 -Actual (
    Select-Row -Like 'Packaging.First,*, Validated,*')
Save-Picture -Name '20 search'
Write-Entry -Id 'FindBox' -Value ''
Invoke-MenuItem -Menu 'Tools' -Id 'Activity'
$null = Wait-Control -Id 'PageTitleText' -Text '^Activity log$'
Save-Picture -Name '20 activity'
Invoke-Control -Id 'CancelButton'

Write-Output '== Building several again'
Invoke-MenuItem -Menu 'Tools' -Id 'RebuildSeveral'
$null = Wait-Control -Id 'PageTitleText' -Text '^Build several packages again$'
Save-Picture -Name '20 rebuild several'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'MessageHeading' -Text '^Error: Choose at least one package$'
Invoke-Control -Id 'CancelButton'

Write-Output '== An existing package on the first step'
Invoke-Control -Id 'NewButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Choose an installer$'
$box = Wait-Control -Id 'ExistingCombo'
$box.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
$null = Select-Row -Id 'ExistingCombo' -Like 'Packaging.Second *'
$box.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse()
$null = Wait-Control -Id 'ExistingText' -Text 'Installer: sample-1\.0\.0\.msi'
$null = Wait-Control -Id 'ExistingNewerButton' -Text '^Use 1\.0\.1 from Intake$'
Save-Picture -Name '20 existing package'
Invoke-Control -Id 'ExistingNewerButton'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Check what was found$'
Assert-That -Name 'The update keeps the name' -Actual (Get-Entry -Id 'NameBox') -Expected 'Packaging.Second'
Assert-That -Name 'It has the new version' -Actual (Get-Entry -Id 'AppVersionBox') -Expected '1.0.1'
Invoke-Control -Id 'CancelButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Packages$'

Write-Output '== The checklist'
Invoke-Control -Id 'ChecklistButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Checklist$'
$null = Select-Row -Id 'Checklist' -Like 'Not ticked: Packaging.First,*'
Write-Entry -Id 'TickFindBox' -Value 'packaging.first'
Invoke-Control -Id 'TickAllCheck'
$null = Wait-Control -Id 'TickCountText' -Text '^1 of \d+ ticked$'
Assert-That -Name 'The build and the live version are one line' -Expected 1 -Actual (
    Select-Row -Id 'Checklist' -Like 'Ticked: Packaging.First,*')
$null = Wait-Control -Id 'TickedPublishButton' -Text '^Publish \(1\)$'
Write-Entry -Id 'TickFindBox' -Value 'packaging.second'
$null = Wait-Control -Id 'TickCountText' -Text '^1 of \d+ ticked, 1 of them hidden by the search$'
Invoke-Control -Id 'TickAllCheck'
$null = Wait-Control -Id 'TickedPublishButton' -Text '^Publish \(2\)$'
Write-Entry -Id 'TickFindBox' -Value ''
Save-Picture -Name '20 checklist'
Invoke-Control -Id 'TickedStatusButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Change the status$'
$null = Wait-Control -Id 'MessageHeading' -Text '^Info: 1 ticked package is left out$'
Invoke-Control -Id 'CancelButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Checklist$'
Assert-That -Name 'The ticks stay' -Expected '2' -Actual (
    (Wait-Control -Id 'TickCountText').Current.Name -replace ' of .*')
Invoke-Control -Id 'ToListButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Packages$'

Write-Output '== The help'
Invoke-MenuItem -Menu 'Help' -Id 'HelpPages'
$null = Wait-Control -Id 'PageTitleText' -Text '^Help$'
Write-Entry -Id 'HelpFindBox' -Value '70010'
$null = Wait-Control -Id 'HelpCount' -Text '^1 page$'
Save-Picture -Name '20 help'
Invoke-Control -Id 'CancelButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Packages$'

Write-Output '== The files for Intune'
$place = '--packages', (Join-Path $WorkFolder 'Packages')
$own = Join-Path $WorkFolder 'Packages\Built\Applications\Packaging.First'
$null = Select-Row -Like 'Packaging.First,*, Validated,*'
Invoke-Control -Id 'IntuneButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Prepare for Intune$'
$null = Wait-Control -Id 'MessageHeading' -Text '^Warning: Microsoft.s packing tool is missing$'
Write-Entry -Id 'IntuneOwnerBox' -Value 'Packaging team'
(Find-Control -Id 'IntuneProgramTab').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
Write-Entry -Id 'IntuneInstallMinutesBox' -Value 'long'
(Find-Control -Id 'IntuneRequirementsTab').GetCurrentPattern(
    [Windows.Automation.SelectionItemPattern]::Pattern).Select()
$null = Wait-Control -Id 'IntuneMinimumWindowsCombo'
Save-Picture -Name '21 Intune requirements'
Invoke-Control -Id 'SaveIntuneButton'
$wrong = Wait-Control -Id 'IntuneInstallMinutesBox'
Assert-That -Name 'It goes to the tab with the mistake and says how to fix it' -Expected (
    'Error: Use a whole number from 1 to 1440.') -Actual $wrong.Current.HelpText
Assert-That -Name 'Nothing was saved yet' -Expected $false -Actual (
    Test-Path -LiteralPath (Join-Path $own 'DeliveryChoices.json'))
Save-Picture -Name '22 Intune mistake'
Write-Entry -Id 'IntuneInstallMinutesBox' -Value '90'
(Find-Control -Id 'IntuneAppsandgroupsTab').GetCurrentPattern(
    [Windows.Automation.SelectionItemPattern]::Pattern).Select()
Invoke-Control -Id 'IntuneAssignRequiredAddButton'
$null = Wait-Control -Id 'IntuneAssignRequired1NameBox'
Write-Entry -Id 'IntuneAssignRequired1NameBox' -Value 'Test PCs'
Invoke-Control -Id 'IntuneAssignRequired1SettingsButton'
$null = Wait-Control -Id 'IntuneAssignRequired1DeadlineBox'
Write-Entry -Id 'IntuneAssignRequired1DeadlineBox' -Value '2099-01-31 18:00'
Save-Picture -Name '22 Intune group'
Invoke-Control -Id 'SaveIntuneButton'
$null = Wait-Control -Id 'MessageHeading' -Text '^Success: Answers for Intune saved$'
$saved = Get-Content -LiteralPath (Join-Path $own 'DeliveryChoices.json') -Raw | ConvertFrom-Json
Assert-That -Name 'Only what was entered is saved' -Actual $saved.choices -Expected (
    '@{assignRequired=Test PCs=deadline:2099-01-31 18:00; installMinutes=90; owner=Packaging team}')
& $script:CommandLine build (Join-Path $InstallerFolder 'IntuneWinAppUtil.exe') --tool --name (
    'Microsoft.Win32ContentPrepTool') @place | Out-Null
& $script:CommandLine publish Microsoft.Win32ContentPrepTool @place | Out-Null
Assert-That -Name 'The packing tool is published' -Actual $LASTEXITCODE -Expected 0
$null = Select-Row -Like 'Packaging.First,*, Validated,*'
Invoke-Control -Id 'IntuneButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Prepare for Intune$'
Assert-That -Name 'It opens with what was saved' -Actual (Get-Entry -Id 'IntuneOwnerBox') -Expected 'Packaging team'
Save-Picture -Name '23 Intune'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'ResultHeading' -Text '^Success: The files for Packaging.First .* are ready$'
Save-Picture -Name '24 Intune files'
$made = Join-Path $own 'Current\Packaging.First_intune'
Assert-That -Name 'It made the package for Intune' -Actual (
    Test-Path -LiteralPath (Join-Path $made 'Packaging.First.intunewin'))
$content = Get-Content -LiteralPath (Join-Path $made 'Intune.json') -Raw -Encoding UTF8 | ConvertFrom-Json
Assert-That -Name 'The settings hold the answer' -Actual $content.program.maxRunTimeInMinutes -Expected 90
Assert-That -Name 'The settings hold the group' -Actual $content.assignments[0].group -Expected 'Test PCs'
Invoke-Control -Id 'CancelButton'

Write-Output '== The rules for BMC'
$null = Select-Row -Like 'Packaging.First,*, Validated,*'
Invoke-Control -Id 'BmcButton'
$null = Wait-Control -Id 'PageTitleText' -Text '^Prepare for BMC$'
$null = Wait-Control -Id 'MessageHeading' -Text '^Warning: The rules can.t be made yet$'
$folders = Find-Control -Id 'BmcFoldersTab'
$folders.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
Write-Entry -Id 'BmcInstallFolderBox' -Value 'Install'
(Find-Control -Id 'BmcProgramTab').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
Write-Entry -Id 'BmcReturnCodesBox' -Value '17=success'
Invoke-Control -Id 'NextButton'
Assert-That -Name 'It goes to the wrong folder and says how to fix it' -Expected (
    'Error: Use a full path on the PC that gets the packages, such as C:\Install.') -Actual (
    Wait-Control -Id 'BmcInstallFolderBox').Current.HelpText
Write-Entry -Id 'BmcInstallFolderBox' -Value 'D:\Install'
Save-Picture -Name '25 BMC folders'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'ResultHeading' -Text '^Warning: The checksum of Packaging.First .* was asked for$'
Save-Picture -Name '26 BMC waits'
Invoke-Control -Id 'CancelButton'
# A zip and one run of the script stand in for BMC.
$null = New-Item -Path (Join-Path $WorkFolder 'BMC packages') -ItemType Directory
Compress-Archive -Path (Join-Path $own 'Current\Packaging.First\*') -DestinationPath (
    Join-Path $WorkFolder 'BMC packages\Packaging.First.zip')
$watcher = '-File', (Join-Path $ToolFolder 'Bmc\Update-BmcChecksum.ps1'), '-BmcFolder', (
    Join-Path $WorkFolder 'BMC packages'), '-ExchangeFolder', (Join-Path $WorkFolder 'Packages\Checksums')
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass @watcher
$null = Select-Row -Like 'Packaging.First,*, Validated,*'
Invoke-Control -Id 'BmcButton'
$null = Wait-Control -Id 'BmcChecksum' -Text '^The checksum belongs to the live package'
Save-Picture -Name '27 BMC'
Invoke-Control -Id 'NextButton'
$null = Wait-Control -Id 'ResultHeading' -Text '^Success: The rules for Packaging.First .* are ready$'
Save-Picture -Name '28 BMC rules'
$rule = Get-Content -LiteralPath (Join-Path $own (
        'Current\Packaging.First_bmc\BMC-OpRule-Install-Packaging.First.xml')) -Raw
Assert-That -Name 'The rule holds the folder' -Actual (
    $rule -match 'D:\\Install\\Applications\\Packaging\.First\\Invoke-Package\.ps1')
Assert-That -Name 'The rule holds the extra code' -Actual ($rule -match '0, 17, 1641, 1707, 3010')
Invoke-Control -Id 'CancelButton'

Write-Output '== Closing and opening again'
$null = Wait-Control -Id 'PageTitleText' -Text '^Packages$'
Invoke-MenuItem -Menu 'File' -Id 'Exit'
Assert-That -Name 'It closes' -Actual $process.WaitForExit(20000)
Assert-That -Name 'The exit code is 0' -Actual $process.ExitCode -Expected 0
$process = Start-Wizard
$null = Wait-Control -Id 'PageTitleText' -Text '^Packages$'
$saved = Get-Content -LiteralPath (Join-Path $WorkFolder 'home\Settings.json') -Raw | ConvertFrom-Json
Assert-That -Name 'It remembers the folder and opens with the list' -Actual $saved.packagesFolder -Expected (
    Join-Path $WorkFolder 'Packages')
Assert-That -Name 'It remembers the theme' -Actual $saved.theme -Expected 'Dark'
Invoke-MenuItem -Menu 'File' -Id 'Exit'
$null = $process.WaitForExit(20000)
Get-ChildItem (Join-Path $WorkFolder 'home\Logs') | Get-Content

Write-Output "$script:Failed check(s) failed"
if ($script:Failed) { exit 1 }
