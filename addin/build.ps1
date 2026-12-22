# Build the exporter on a computer with SolidWorks. It uses the C# compiler that is part of Windows; no SDK is needed.
#   powershell -ExecutionPolicy Bypass -File build.ps1 [-SolidWorksPath <folder of SLDWORKS.exe>] [-Out .\out] [-Test]
# Without -SolidWorksPath, SolidWorks must be running, and the build uses that one.
param([string]$Out = (Join-Path $PSScriptRoot 'out'), [string]$SolidWorksPath, [switch]$Test)
$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw 'csc.exe (.NET Framework 4) not found' }
New-Item -ItemType Directory -Force $Out | Out-Null
$core = @(Get-ChildItem (Join-Path $PSScriptRoot 'core') -Filter *.cs | % { $_.FullName })
if ($Test) {
  $exe = Join-Path $Out 'core-tests.exe'
  & $csc /nologo /langversion:5 /target:exe /out:$exe /warn:4 /warnaserror+ $core (Join-Path $PSScriptRoot 'tests\Program.cs')
  if ($LASTEXITCODE -ne 0) { throw 'tests did not compile' }
  & $exe
  if ($LASTEXITCODE -ne 0) { throw 'unit tests failed' }
  return
}
if (-not $SolidWorksPath) {
  $running = Get-Process SLDWORKS -ErrorAction SilentlyContinue | Where-Object { $_.Path } | Select-Object -First 1
  if (-not $running) { throw 'SolidWorks is not running; start it, or pass -SolidWorksPath with the folder that holds SLDWORKS.exe' }
  $SolidWorksPath = Split-Path $running.Path
}
$links = foreach ($name in 'SolidWorks.Interop.sldworks.dll', 'SolidWorks.Interop.swconst.dll', 'SolidWorks.Interop.swpublished.dll') {
  $dll = Join-Path $SolidWorksPath "api\redist\$name"
  if (-not (Test-Path $dll)) { throw "$name was not found in $SolidWorksPath\api\redist" }
  Write-Host "using $name $((Get-Item $dll).VersionInfo.FileVersion)"
  # /link copies only the types we use into our program, so no SolidWorks file ends up beside it.
  "/link:$dll"
}
$reader = @(Get-ChildItem (Join-Path $PSScriptRoot 'solidworks') -Filter *.cs | % { $_.FullName })
$button = @(Get-ChildItem (Join-Path $PSScriptRoot 'button') -Filter *.cs | % { $_.FullName })
$exe = Join-Path $Out 'dutchman-export-solidworks-batch.exe'
& $csc /nologo /langversion:5 /target:exe /platform:x64 /out:$exe /warn:4 /r:Microsoft.CSharp.dll $links $core $reader (Join-Path $PSScriptRoot 'batch\Program.cs')
if ($LASTEXITCODE -ne 0) { throw 'the exporter did not compile' }
Write-Output "built $exe"
$dll = Join-Path $Out 'dutchman-export-solidworks.dll'
& $csc /nologo /langversion:5 /target:library /platform:x64 /out:$dll /warn:4 /r:Microsoft.CSharp.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll $links $core $reader $button
if ($LASTEXITCODE -ne 0) { throw 'the add-in did not compile' }
Write-Output "built $dll"
