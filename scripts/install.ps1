# Installs the SolidWorks add-in. It is compiled on this computer against the SolidWorks that is installed here, so no
# SolidWorks file is ever passed on.
#   powershell -ExecutionPolicy Bypass -File install.ps1 [-SolidWorksPath <folder of SLDWORKS.exe>] [-Destination <folder>]
#   powershell -ExecutionPolicy Bypass -File install.ps1 -Uninstall
# SolidWorks reads its list of add-ins from a part of the registry that only an administrator can change, so start
# PowerShell with "Run as administrator".
param([string]$SolidWorksPath, [string]$Destination, [switch]$Uninstall)
$ErrorActionPreference = 'Stop'
$name = 'dutchman-export-solidworks'
$class = '{3F7B9C52-6E0D-4A7E-9B43-1D5C8E2FA604}'
$dest = if ($Destination) { $Destination } else { Join-Path $env:ProgramFiles 'Dutchman\export-solidworks' }
# SolidWorks' list of add-ins, which of them to load at the start, and how Windows finds the add-in's class.
$keys = @("HKLM:\SOFTWARE\SolidWorks\AddIns\$class", "HKCU:\Software\SolidWorks\AddInsStartup\$class",
    "HKLM:\SOFTWARE\Classes\CLSID\$class", 'HKLM:\SOFTWARE\Classes\Dutchman.ExportSolidWorks')
function Set-Key([string]$Key, [hashtable]$Values) {
    New-Item -Path $Key -Force | Out-Null
    foreach ($entry in $Values.GetEnumerator()) {
        $type = if ($entry.Value -is [int]) { 'DWord' } else { 'String' }
        # An empty name is the key's default value.
        $label = if ($entry.Key) { $entry.Key } else { '(default)' }
        New-ItemProperty -Path $Key -Name $label -Value $entry.Value -PropertyType $type -Force | Out-Null
    }
}
$stage = $null
$old = $null
$changing = $false
try {
    if (Get-Process -Name SLDWORKS -ErrorAction SilentlyContinue) { throw 'SolidWorks is running. Close it, then run this again.' }
    $me = New-Object Security.Principal.WindowsPrincipal ([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'This needs administrator rights. Open PowerShell with "Run as administrator" and run this again.' }
    if ($Uninstall) {
        foreach ($key in $keys) { if (Test-Path $key) { Remove-Item $key -Recurse -Force } }
        if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
        Write-Output 'Removed the Dutchman add-in from SolidWorks.'
        exit 0
    }
    $root = Split-Path $PSScriptRoot -Parent
    # A release has this script at the top of the zip.
    if (Test-Path (Join-Path $PSScriptRoot 'addin')) { $root = $PSScriptRoot }
    if (-not $SolidWorksPath) {
        # Windows notes the program that answers to SldWorks.Application.
        $id = (Get-ItemProperty 'Registry::HKEY_CLASSES_ROOT\SldWorks.Application\CLSID' -ErrorAction SilentlyContinue).'(default)'
        if ($id) { $server = (Get-ItemProperty "Registry::HKEY_CLASSES_ROOT\CLSID\$id\LocalServer32" -ErrorAction SilentlyContinue).'(default)' }
        if ($server -and $server -match '^\s*"?(.+?\.exe)') { $SolidWorksPath = Split-Path $Matches[1] }
    }
    if (-not $SolidWorksPath -or -not (Test-Path (Join-Path $SolidWorksPath 'SLDWORKS.exe'))) { throw 'SolidWorks was not found. Pass -SolidWorksPath with the folder that holds SLDWORKS.exe.' }

    # Everything is made in a folder aside and moved into place only when all of it worked.
    $stage = Join-Path ([IO.Path]::GetTempPath()) ('DutchmanExport-' + [guid]::NewGuid().ToString('N'))
    & (Join-Path $root 'addin\build.ps1') -Out $stage -SolidWorksPath $SolidWorksPath
    foreach ($file in "$name.dll", "$name-batch.exe") { if (-not (Test-Path (Join-Path $stage $file))) { throw "$file was not built." } }
    $program = @((Join-Path $root "$name.exe"), (Join-Path $root "target\release\$name.exe")) | Where-Object { Test-Path $_ } | Select-Object -First 1
    if ($program) { Copy-Item $program $stage }
    else { Write-Warning "$name.exe is not beside this script, so the add-in writes only the model until it is on PATH." }

    $changing = $true
    New-Item -ItemType Directory -Force (Split-Path $dest) | Out-Null
    if (Test-Path $dest) {
        $aside = "$dest-previous-" + [guid]::NewGuid().ToString('N')
        Move-Item $dest $aside
        $old = $aside
    }
    # A copy, and not a move, gets the rights of the folder it is put in.
    New-Item -ItemType Directory -Force $dest | Out-Null
    Copy-Item (Join-Path $stage '*') $dest
    $dll = Join-Path $dest "$name.dll"
    $assembly = [Reflection.AssemblyName]::GetAssemblyName($dll).FullName
    # What Windows needs to load a .NET class by its number.
    Set-Key "HKLM:\SOFTWARE\Classes\CLSID\$class" @{ '' = 'Dutchman.Export.Sw.AddIn' }
    Set-Key "HKLM:\SOFTWARE\Classes\CLSID\$class\InprocServer32" @{ '' = 'mscoree.dll'; ThreadingModel = 'Both'; Class = 'Dutchman.Export.Sw.AddIn'
        Assembly = $assembly; RuntimeVersion = 'v4.0.30319'; CodeBase = ([Uri]$dll).AbsoluteUri }
    Set-Key "HKLM:\SOFTWARE\Classes\CLSID\$class\ProgId" @{ '' = 'Dutchman.ExportSolidWorks' }
    Set-Key 'HKLM:\SOFTWARE\Classes\Dutchman.ExportSolidWorks\CLSID' @{ '' = $class }
    # What SolidWorks needs to list it, and to load it when SolidWorks starts.
    Set-Key "HKLM:\SOFTWARE\SolidWorks\AddIns\$class" @{ '' = 1; Title = 'Export to SolidCraft'; Description = 'Exports the open part as a SolidCraft design (Dutchman)' }
    Set-Key "HKCU:\Software\SolidWorks\AddInsStartup\$class" @{ '' = 1 }
    $changing = $false
    Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
    if ($old) { Remove-Item $old -Recurse -Force -ErrorAction SilentlyContinue; $old = $null; Write-Output "Replaced the earlier add-in in $dest" }
    else { Write-Output "Installed the add-in to $dest" }
    Write-Output 'Start SolidWorks and open a part. The button is on the Dutchman tab and in the Tools menu.'
    Write-Output 'To remove it, run this script again with -Uninstall.'
    exit 0
} catch {
    $problem = $_.Exception.Message
    if ($changing) {
        if (Test-Path $dest) { Remove-Item $dest -Recurse -Force -ErrorAction SilentlyContinue }
        if ($old) {
            # The registry points at this folder before and after, so the earlier add-in works again.
            try { Move-Item $old $dest } catch { $problem += " Your earlier add-in is in $old. Move it back to $dest." }
        }
        else { foreach ($key in $keys) { if (Test-Path $key) { Remove-Item $key -Recurse -Force -ErrorAction SilentlyContinue } } }
    }
    if ($stage -and (Test-Path $stage)) { Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue }
    Write-Host "Not installed: $problem" -ForegroundColor Red
    exit 1
}
