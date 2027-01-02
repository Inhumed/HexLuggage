#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0' }

BeforeAll {
    Import-Module -Name (Join-Path $PSScriptRoot 'Plugin.Helpers.psm1') -Force
    $program = New-PluginCopy -Plugin 'src\Plugins\Packager.VersionCheck' -Destination $TestDrive
    $script:Plugin = Join-Path (Split-Path -Path $program) 'Find-WingetApp.ps1'
    # A stand-in for Microsoft's module, which only works where winget is.
    $folder = Join-Path (Split-Path -Path $program) 'Microsoft.WinGet.Client'
    $null = New-Item -Path $folder -ItemType Directory
    $script:Module = Join-Path $folder 'Microsoft.WinGet.Client.psd1'
    $manifest = "@{ ModuleVersion = '1.0'; RootModule = 'Stand-In.psm1'; FunctionsToExport = '*' }"
    Set-Content -LiteralPath $script:Module -Encoding UTF8 -Value $manifest
    Set-Content -LiteralPath (Join-Path $folder 'Stand-In.psm1') -Encoding UTF8 -Value @'
# Windows keeps winget's list as a package of the user.
function Get-AppxPackage {
    [CmdletBinding()]
    param([string]$Name)
    if ($Name -ne 'Microsoft.Winget.Source') { throw 'It must only ask for the list of winget' }
    foreach ($version in $env:SAMPLE_LISTS -split ' ' -ne '') { [PSCustomObject]@{ Version = $version } }
}
function Find-WinGetPackage {
    [CmdletBinding()]
    param([string]$Id, [string]$Name, [string]$MatchOption, [string]$Source, [int]$Count)
    if ($Source -ne 'winget') { throw 'It must only ask the list of winget' }
    if ($Id -eq 'Sample.Broken') { Write-Error -Message 'The list is not there' -ErrorAction Stop }
    if ($Id -eq 'Sample.Old') {
        throw [InvalidCastException]"Unable to cast to type 'Microsoft.Management.Deployment.IConnectResult2'."
    }
    if ($Id -eq 'Sample.NoList') {
        throw [Runtime.InteropServices.COMException]::new('Exception from HRESULT: 0x8A15000F', 0x8A15000F)
    }
    if ($Id -eq 'Sample.App' -and $MatchOption -eq 'EqualsCaseInsensitive') {
        [PSCustomObject]@{ Id = 'Sample.App'; Name = "S$([char]0xE4)mple"; Version = '1.2'; Source = 'winget' }
    }
    if ($Name -eq 'sample' -and $MatchOption -eq 'ContainsCaseInsensitive' -and $Count -eq 50) {
        [PSCustomObject]@{ Id = 'Sample.More'; Name = 'Sample More'; Version = '3'; Source = 'winget' }
    }
}
'@
}

Describe 'Find-WingetApp' {
    It 'answers each question on a line of its own, in the same order' {
        $done = Invoke-PluginScript -Path $script:Plugin -Question @{
            questions = @(@{ id = 'Sample.Gone' }, @{ id = 'Sample.App' }, @{ id = 'Sample.App'; words = 'sample' })
        }
        $done.ExitCode | Should -Be 0
        # And one line about the list.
        $done.Answers | Should -HaveCount 4
        # An empty list, and not nothing.
        $done.Answers[0].apps -is [array] | Should -BeTrue
        $done.Answers[0].apps | Should -HaveCount 0
        $done.Answers[1].apps[0].version | Should -Be '1.2'
        $done.Answers[2].apps.id -join ' ' | Should -Be 'Sample.App Sample.More'
    }

    It 'goes on after a question that fails' {
        $done = Invoke-PluginScript -Path $script:Plugin -Question @{
            questions = @(@{ id = 'Sample.Broken' }, @{ id = 'Sample.App' })
        }
        $done.ExitCode | Should -Be 0
        $done.Answers[0].problem | Should -BeLike 'The list is not there*'
        $done.Answers[1].problem | Should -BeNullOrEmpty
    }

    It 'writes only plain letters, and loses none' {
        . $script:Plugin
        $output = New-Object -TypeName IO.StringWriter
        $before = [Console]::Out
        try {
            [Console]::SetOut($output)
            $code = Invoke-WingetQuestion -Text '{ "questions": [ { "id": "Sample.App" } ] }' -Module $script:Module
        } finally {
            [Console]::SetOut($before)
            Remove-Module -Name 'Microsoft.WinGet.Client'
        }
        $code | Should -Be 0
        $output.ToString().Trim() | Should -Match '^[\x20-\x7e\r\n]+$'
        ($output.ToString().Trim() -split '\r?\n')[0] | ConvertFrom-Json | ForEach-Object { $_.apps[0].name } | Should -Be "S$([char]0xE4)mple"
    }

    It 'says when the list <Lists> was made' -ForEach @(
        @{ Lists = '2020.102.304.5'; Time = '2020-01-02T03:04:00Z' }
        @{ Lists = '2020.1102.1304.5 2020.930.2359.50'; Time = '2020-11-02T13:04:00Z' }
        @{ Lists = ''; Time = '' }
        @{ Lists = '1.2.3.4'; Time = '' }
    ) {
        $env:SAMPLE_LISTS = $Lists
        try {
            $done = Invoke-PluginScript -Path $script:Plugin -Question @{ questions = @(@{ id = 'Sample.App' }) }
        } finally {
            Remove-Item -Path Env:SAMPLE_LISTS -ErrorAction SilentlyContinue
        }
        $done.ExitCode | Should -Be 0
        $found = $done.Answers[1].listTime
        # PowerShell 7 reads it as a time.
        if ($found -is [datetime]) { $found = $found.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'") }
        $found | Should -Be $Time
    }

    It 'says in plain words when an older winget has no list' {
        $done = Invoke-PluginScript -Path $script:Plugin -Question @{ questions = @(@{ id = 'Sample.Old' }) }
        $done.Answers[0].problem | Should -BeLike 'winget could not get its list.*'
        $done.Log | Should -BeLike '*IConnectResult2*'
    }

    It 'says in plain words that a new user without internet has no list' {
        $done = Invoke-PluginScript -Path $script:Plugin -Question @{ questions = @(@{ id = 'Sample.NoList' }) }
        $done.ExitCode | Should -Be 0
        $done.Answers[0].problem |
            Should -Be "winget could not get its list. winget's code for this is 0x8A15000F."
    }

    It 'returns 2 when it can not read the questions' {
        $done = Invoke-PluginScript -Path $script:Plugin -Question 'nothing'
        $done.ExitCode | Should -Be 2
        $done.Answers | Should -BeNullOrEmpty
        $done.Log | Should -BeLike "*Error: winget can't be used*"
    }

    It 'returns 2 without the module of Microsoft' {
        Remove-Item -LiteralPath $script:Module
        $done = Invoke-PluginScript -Path $script:Plugin -Question @{ questions = @(@{ id = 'Sample.App' }) }
        $done.ExitCode | Should -Be 2
        $done.Answers | Should -BeNullOrEmpty
    }
}
