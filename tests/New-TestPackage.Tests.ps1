#Requires -Version 5.1
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0'; MaximumVersion = '5.99.99' }
<#
.SYNOPSIS
    Pester 5 tests for New-TestPackage.ps1.
#>

AfterAll {
    Get-Module -Name 'Packaging.*' | Remove-Module
}

BeforeAll {
    . (Join-Path $PSScriptRoot '..\tools\New-TestPackage.ps1') -OutputFolder 'unused'
}

Describe 'New-TestPackage' {
    BeforeEach {
        $root = Join-Path (Get-Item -Path 'TestDrive:\').FullName ([guid]::NewGuid().ToString())
        $null = New-Item -Path $root -ItemType Directory
        $script:Installer = Join-Path $root 'googlechromestandaloneenterprise64.msi'
        Set-Content -LiteralPath $script:Installer -Value 'not a real installer'
        Mock Get-AuthenticodeSignature { [PSCustomObject]@{ SignerCertificate = $null; Status = 'NotSigned' } }
        $script:PackageArguments = @{
            InstallerPath = $script:Installer
            SampleFolder = Join-Path $PSScriptRoot '..\samples\Google.Chrome'
            WrapperFolder = Join-Path $PSScriptRoot '..\src\Package'
            OutputFolder = Join-Path $root 'out'
        }
    }

    It 'lists the right hash for every file except Package.json' {
        $arguments = $script:PackageArguments
        $result = New-TestPackage @arguments
        $settings = Get-Content -LiteralPath (Join-Path $result.PackageFolder 'Package.json') -Raw | ConvertFrom-Json
        $files = Get-ChildItem -LiteralPath $result.PackageFolder -Recurse | Where-Object { -not $_.PSIsContainer }
        $result.FileCount | Should -Be ($files.Count - 1)
        foreach ($entry in $settings.files.PSObject.Properties) {
            $path = Join-Path $result.PackageFolder $entry.Name
            (Get-FileHash -LiteralPath $path).Hash | Should -Be $entry.Value
        }
    }

    It 'ships only the modules that the package needs' {
        $arguments = $script:PackageArguments
        $result = New-TestPackage @arguments
        $names = @(Get-ChildItem -LiteralPath (Join-Path $result.PackageFolder 'Modules') | ForEach-Object { $_.Name })
        $names | Should -Contain 'Packaging.Installer.psm1'
        # These two look for what earlier versions left behind, also when this one adds nothing like it.
        $names | Should -Contain 'Packaging.Firewall.psm1'
        $names | Should -Contain 'Packaging.Leftover.psm1'
        $names | Should -Not -Contain 'Packaging.Shortcut.psm1'
        $names | Should -Not -Contain 'Packaging.Secrets.psm1'
    }

    It 'creates nothing with -WhatIf' {
        $arguments = $script:PackageArguments
        New-TestPackage @arguments -WhatIf
        Test-Path -LiteralPath $script:PackageArguments.OutputFolder | Should -BeFalse
    }

    It 'refuses an installer with another name' {
        $other = Join-Path (Split-Path $script:Installer) 'other.msi'
        Copy-Item -LiteralPath $script:Installer -Destination $other
        $arguments = $script:PackageArguments
        $arguments.InstallerPath = $other
        { New-TestPackage @arguments } | Should -Throw '*expects Files\googlechromestandaloneenterprise64.msi*'
    }

    It 'never overwrites a package' {
        $arguments = $script:PackageArguments
        $null = New-TestPackage @arguments
        { New-TestPackage @arguments } | Should -Throw '*already there*'
    }
}
