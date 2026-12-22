# Build the recorder with the C# compiler that is part of Windows. It needs no SolidWorks file to compile.
#   powershell -ExecutionPolicy Bypass -File build.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$out = New-Item -ItemType Directory -Force (Join-Path $root 'addin\out')
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc /nologo /langversion:5 /platform:x64 /warn:4 "/out:$($out.FullName)\record.exe" "$PSScriptRoot\Recorder.cs" "$PSScriptRoot\Program.cs" "$root\addin\core\Json.cs" "$root\addin\solidworks\BusyFilter.cs"
if ($LASTEXITCODE -ne 0) { throw 'the recorder did not compile' }
